using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>
/// HUs #14852 (plantilla con variables y vista previa), #14853 (un aviso por umbral y ciclo) y #14854 (envío por outbox con
/// reintento en segundo plano que no bloquea la consulta), contra Postgres real.
/// </summary>
public sealed class AvisosTests : BaseEfimera
{
    private readonly RelojDePrueba _reloj = new(Semilla.T0);

    private sealed class EmisorFalso : IEmisorAvisos
    {
        public bool Falla { get; set; }

        public List<CorreoAviso> Enviados { get; } = [];

        public void Enviar(CorreoAviso correo)
        {
            if (Falla)
                throw new InvalidOperationException("core-notificaciones no responde (prueba).");
            Enviados.Add(correo);
        }
    }

    private AvisosHandler Handler(IrucDb db, IEmisorAvisos emisor) =>
        new(new AvisosRepositorio(db), emisor, _reloj, Semilla.Log<AvisosHandler>());

    private static GuardarPlantillaSolicitud Plantilla(string? asunto = "Aviso de {{servicio}}", string? cuerpo = "<p>{{cliente}} usó {{consumido}} de {{cupo}}.</p>", params string[] destinatarios) => new()
    {
        Asunto = asunto, Cuerpo = cuerpo, Destinatarios = destinatarios.Length == 0 ? ["operaciones@flit.test"] : destinatarios,
    };

    /// <summary>Una habilitación con un aviso pendiente al umbral dado.</summary>
    private async Task<(Guid Habilitacion, Guid Aviso)> AvisoPendienteAsync(int umbral = 80, string? correoCliente = "contacto@cliente.test", string nombreCliente = "Cliente Uno SAS")
    {
        await using var db = NuevoContexto();
        var (servicioId, _) = await Semilla.ServicioAsync(db);
        var h = Habilitacion.Crear(Semilla.ClienteA, nombreCliente, servicioId, 900m, 100, new DateOnly(2026, 12, 1), null, correoCliente, "admin-1", Semilla.T0);
        db.Habilitaciones.Add(h);
        var aviso = AvisoCupo.Crear(h, umbral, umbral, Semilla.T0);
        db.AvisosCupo.Add(aviso);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return (h.Id, aviso.Id);
    }

    [Fact]
    public async Task PlantillaConVariableDesconocida_NoSeGuarda_YSeIndicaLaVariable()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await using var db = NuevoContexto();

        var r = await Handler(db, new EmisorFalso()).GuardarAsync(80, Plantilla(cuerpo: "<p>Hola {{cliente}}, su {{telefono}}</p>"), "admin-1", ct);

        r.Estado.Should().Be(EstadoOperacion.Invalido);
        r.Errores["cuerpo"].Single().Should().Contain("{{telefono}}");
        (await db.PlantillasAviso.CountAsync(ct)).Should().Be(0);
    }

    [Fact]
    public async Task PlantillaValida_SePrevisualizaConDatosDeMuestra_ConElHtmlProtegido()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var r = AvisosHandler.Previsualizar(Plantilla(asunto: "Cupo de {{servicio}} al {{porcentaje}} %", cuerpo: "<p>{{cliente}}: {{restante}} restantes</p>"));

        r.Estado.Should().Be(EstadoOperacion.Ok);
        r.Valor!.Asunto.Should().Be("Cupo de Consulta IRUC al 80 %");
        r.Valor.Html.Should().Be("<p>Cliente Ejemplo SAS: 20 restantes</p>");
        AvisosHandler.Previsualizar(Plantilla(asunto: "{{nada}}")).Errores.Should().ContainKey("asunto");
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Guardar_ValidaDestinatarios_YSeLeeDeVuelta()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await using var db = NuevoContexto();
        var h = Handler(db, new EmisorFalso());

        (await h.GuardarAsync(80, Plantilla(destinatarios: "no-es-correo"), "admin-1", ct)).Errores.Should().ContainKey("destinatarios");
        (await h.GuardarAsync(80, new GuardarPlantillaSolicitud { Asunto = "a", Cuerpo = "b" }, "admin-1", ct)).Errores.Should().ContainKey("destinatarios");
        (await h.GuardarAsync(50, Plantilla(), "admin-1", ct)).Estado.Should().Be(EstadoOperacion.Invalido);
        (await h.GuardarAsync(80, Plantilla(destinatarios: ["ops@flit.test", "OPS@flit.test", "otro@flit.test"]), "admin-1", ct)).Estado.Should().Be(EstadoOperacion.Ok);
        (await h.GuardarAsync(80, Plantilla(asunto: "Nuevo {{servicio}}", destinatarios: "ops@flit.test"), "admin-1", ct)).Estado.Should().Be(EstadoOperacion.Ok);

        var leida = (await h.ObtenerAsync(80, ct)).Valor!;
        leida.Asunto.Should().Be("Nuevo {{servicio}}");
        leida.Destinatarios.Should().Equal("ops@flit.test");
        leida.EsPredeterminada.Should().BeFalse();
        (await db.PlantillasAviso.CountAsync(ct)).Should().Be(1, "se actualiza, no se duplica");
        (await h.ObtenerAsync(100, ct)).Valor!.EsPredeterminada.Should().BeTrue();
    }

    [Fact]
    public async Task EnvioExitosoAlPrimerIntento_QuedaEnviado_YNoSeReintenta()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (_, avisoId) = await AvisoPendienteAsync();
        var emisor = new EmisorFalso();
        await using (var db = NuevoContexto())
        {
            await Handler(db, emisor).GuardarAsync(80, Plantilla(destinatarios: "operaciones@flit.test"), "admin-1", ct);
            (await Handler(db, emisor).DespacharPendientesAsync(50, ct)).Should().Be(new ResultadoDespacho(1, 0));
        }

        emisor.Enviados.Select(c => c.Email).Should().BeEquivalentTo(["operaciones@flit.test", "contacto@cliente.test"]);
        emisor.Enviados[0].Asunto.Should().Be("Aviso de Consulta IRUC-CONSULTA");
        emisor.Enviados[0].Html.Should().Contain("<p>Cliente Uno SAS usó 80 de 100.</p>", "el texto del aviso va dentro del diseño de FLIT");

        _reloj.Avanzar(TimeSpan.FromHours(1));
        await using var db2 = NuevoContexto();
        (await Handler(db2, emisor).DespacharPendientesAsync(50, ct)).Should().Be(new ResultadoDespacho(0, 0));
        emisor.Enviados.Should().HaveCount(2, "no se reenvía");
        var aviso = await db2.AvisosCupo.SingleAsync(a => a.Id == avisoId, ct);
        aviso.Estado.Should().Be(EstadoAviso.Enviado);
        aviso.Intentos.Should().Be(1);
    }

    [Fact]
    public async Task FalloEnElEnvio_ElAvisoQuedaEnCola_YSeReintentaEnSegundoPlano()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (_, avisoId) = await AvisoPendienteAsync();
        var emisor = new EmisorFalso { Falla = true };
        await using (var db = NuevoContexto())
            (await Handler(db, emisor).DespacharPendientesAsync(50, ct)).Should().Be(new ResultadoDespacho(0, 1), "el fallo no se propaga");

        await using (var lectura = NuevoContexto())
        {
            var aviso = await lectura.AvisosCupo.SingleAsync(a => a.Id == avisoId, ct);
            aviso.Estado.Should().Be(EstadoAviso.Pendiente);
            aviso.Intentos.Should().Be(1);
            aviso.UltimoError.Should().NotBeNullOrEmpty();
            aviso.ProximoIntento.Should().BeAfter(_reloj.GetUtcNow());
        }

        await using (var db = NuevoContexto())
            (await Handler(db, emisor).DespacharPendientesAsync(50, ct)).Should().Be(new ResultadoDespacho(0, 0), "todavía no le toca");

        emisor.Falla = false;
        _reloj.Avanzar(TimeSpan.FromMinutes(5));
        await using (var db = NuevoContexto())
            (await Handler(db, emisor).DespacharPendientesAsync(50, ct)).Should().Be(new ResultadoDespacho(1, 0));

        await using var final = NuevoContexto();
        var enviado = await final.AvisosCupo.SingleAsync(a => a.Id == avisoId, ct);
        enviado.Estado.Should().Be(EstadoAviso.Enviado);
        enviado.Intentos.Should().Be(2);
    }

    [Fact]
    public async Task UnAvisoPorUmbralYCiclo_LaBaseNoAceptaElSegundo()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (habilitacionId, _) = await AvisoPendienteAsync(80);

        await using var db = NuevoContexto();
        var h = await db.Habilitaciones.AsNoTracking().SingleAsync(x => x.Id == habilitacionId, ct);
        db.AvisosCupo.Add(AvisoCupo.Crear(h, 80, 90, Semilla.T0));
        var repetido = () => db.SaveChangesAsync(ct);
        await repetido.Should().ThrowAsync<DbUpdateException>();

        await using var db2 = NuevoContexto();
        db2.AvisosCupo.Add(AvisoCupo.Crear(h, 100, 100, Semilla.T0));
        await db2.SaveChangesAsync(ct);
        (await db2.AvisosCupo.CountAsync(ct)).Should().Be(2, "el de 100 % es otro umbral");
    }

    [Fact]
    public async Task ElNombreDelClienteNoInyectaHtmlEnElCorreo()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await AvisoPendienteAsync(nombreCliente: "<script>alert(1)</script> SAS");
        var emisor = new EmisorFalso();
        await using var db = NuevoContexto();
        await Handler(db, emisor).GuardarAsync(80, Plantilla(cuerpo: "<p>{{cliente}}</p>"), "admin-1", ct);

        await Handler(db, emisor).DespacharPendientesAsync(50, ct);

        emisor.Enviados[0].Html.Should().Contain("<p>&lt;script&gt;alert(1)&lt;/script&gt; SAS</p>").And.NotContain("<script>", "el nombre del cliente se escapa");
    }

    [Fact]
    public async Task ConElAnfitrion_ElEnvioQuedaEnLaOutboxHaciaNotificaciones_YMarcaElAvisoEnLaMismaTransaccion()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (_, avisoId) = await AvisoPendienteAsync(100);
        var app = Program.Build([], b =>
        {
            b.WebHost.UseTestServer();
            b.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Servicio"] = ConexionBase,
                ["Platform:ServiceClient:ClientSecret"] = "secreto-de-prueba",
                ["Platform:ServiceClient:TokenEndpoint"] = "http://core-identity/connect/token",
                ["Platform:Auth:JwksUri"] = "http://core-identity/.well-known/jwks.json",
                ["Platform:Auth:Issuers:0"] = "https://hub.prueba/",
                ["Platform:Messaging:ConnectionString"] = "amqp://flit:x@127.0.0.1:1/",
                ["Iruc:Adjuntos:Proveedor"] = "Disco",
                [ServicioSettings.GrpcPortKey] = "5997",
                [DespachadorAvisosServicio.ClaveIntervalo] = "0",
            });
        });
        await app.StartAsync(ct);
        try
        {
            await using var scope = app.Services.CreateAsyncScope();
            var r = await scope.ServiceProvider.GetRequiredService<AvisosHandler>().DespacharPendientesAsync(10, ct);
            r.Enviados.Should().Be(1);
        }
        finally
        {
            await app.DisposeAsync();
        }

        await using var db = NuevoContexto();
        (await db.AvisosCupo.SingleAsync(a => a.Id == avisoId, ct)).Estado.Should().Be(EstadoAviso.Enviado);
        var salida = await db.Set<Flit.Platform.Sdk.Messaging.OutboxMessage>().ToListAsync(ct);
        salida.Should().HaveCount(1);
        salida[0].Exchange.Should().Be("flit.notificaciones");
        salida[0].RoutingKey.Should().Be("notificaciones.email.send");
        salida[0].Payload.Should().Contain("contacto@cliente.test").And.Contain("Cupo agotado");
        salida[0].Payload.Should().Contain("\"remitenteNombre\":\"FLIT\"");
    }

    [Fact]
    public void ElAvisoSaleConElDisenoDeFlitYEscapaLosDatos()
    {
        var html = AvisosHandler.ArmarHtml(
            100, "Cupo agotado: Consulta", "<p>Texto del aviso</p>", "<b>Cliente</b> S.A.S", "Consulta de ficha", 12, 12, 0,
            "https://assets.test");

        html.Should().Contain("https://assets.test/flit-banner-correo.png");
        html.Should().Contain("Cupo agotado</h1>", "el título va en su texto; las mayúsculas las pone el CSS del layout");
        html.Should().Contain("IRUC · Servicio de consultas", "el correo dice de qué servicio viene");
        html.Should().Contain("Este aviso lo envía IRUC");
        html.Should().Contain("Detalle del cupo");
        html.Should().Contain("12 de 12");
        html.Should().Contain("&lt;b&gt;Cliente&lt;/b&gt; S.A.S", "el nombre del cliente nunca inyecta marcado");
        html.Should().NotContain("<b>Cliente</b>");
    }
}
