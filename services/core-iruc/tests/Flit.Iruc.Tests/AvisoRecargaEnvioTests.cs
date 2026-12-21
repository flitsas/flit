using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Flit.Iruc.Api;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>HU #15185: recargar exige destinatarios y envía el aviso de recarga por la outbox, contra Postgres real.</summary>
public sealed class AvisoRecargaEnvioTests : BaseEfimera
{
    private readonly RelojDePrueba _reloj = new(Semilla.T0);
    private readonly ContadorEnMemoria _contador = new();

    private static readonly string[] UnDestinatario = ["uno@cliente.test"];

    private sealed class EmisorFalso : IEmisorAvisos
    {
        public bool Falla { get; set; }

        public List<CorreoAviso> Enviados { get; } = [];

        public void Enviar(CorreoAviso correo)
        {
            if (Falla)
                throw new InvalidOperationException($"No se pudo entregar a {correo.Email} (prueba).");
            Enviados.Add(correo);
        }
    }

    private HabilitacionesHandler Recargas(IrucDb db) =>
        new(new CatalogoRepositorio(db), new HabilitacionesRepositorio(db), new PreciosPactadosRepositorio(db), _contador, Semilla.AlmacenSinUso(), _reloj, Semilla.Log<HabilitacionesHandler>());

    private AvisosRecargaHandler Envio(IrucDb db, IEmisorAvisos emisor, RegistroCapturado? log = null) =>
        new(new AvisosRecargaRepositorio(db), emisor, _reloj,
            new Logger<AvisosRecargaHandler>((log ?? new RegistroCapturado()).ComoFabrica()));

    private async Task<Guid> HabilitacionAsync()
    {
        await using var db = NuevoContexto();
        var (servicioId, _) = await Semilla.ServicioAsync(db);
        var h = Habilitacion.Crear(Semilla.ClienteA, "Cliente Uno SAS", servicioId, 900m, 10, new DateOnly(2026, 12, 1), null, null, "admin-1", Semilla.T0);
        db.Habilitaciones.Add(h);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return h.Id;
    }

    private async Task<ResultadoOperacion<RecargaVista>> RecargarAsync(Guid id, params string?[] destinatarios)
    {
        await using var db = NuevoContexto();
        return await Recargas(db).RecargarAsync(
            id, new RecargarSolicitud { Valor = 9_000m, Destinatarios = destinatarios }, "admin-1", TestContext.Current.CancellationToken);
    }

    private async Task SinRecargaNiAvisosAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = NuevoContexto();
        (await db.Recargas.CountAsync(ct)).Should().Be(0);
        (await db.AvisosRecarga.CountAsync(ct)).Should().Be(0);
        (await db.Habilitaciones.SingleAsync(ct)).CupoTotal.Should().Be(10);
    }

    [Fact]
    public async Task ConDestinatario_LaRecargaSeHace_SaleElAviso_YLaRespuestaTraeElCliente()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var id = await HabilitacionAsync();

        var r = await RecargarAsync(id, " Uno@Cliente.test ", "uno@cliente.test", "dos@cliente.test");

        r.Estado.Should().Be(EstadoOperacion.Ok);
        r.Valor!.Cliente.Should().Be("Cliente Uno SAS");
        r.Valor.Mensaje.Should().Be("Se avisó la recarga de Cliente Uno SAS.");
        var emisor = new EmisorFalso();
        await using (var db = NuevoContexto())
            (await Envio(db, emisor).DespacharPendientesAsync(10, ct)).Should().Be(new ResultadoDespacho(2, 0));
        await using (var db = NuevoContexto())
            (await Envio(db, emisor).DespacharPendientesAsync(10, ct)).Should().Be(new ResultadoDespacho(0, 0));

        emisor.Enviados.Select(c => c.Email).Should().BeEquivalentTo("uno@cliente.test", "dos@cliente.test");
        emisor.Enviados.Should().OnlyContain(c => c.Plantilla == "iruc.aviso-recarga" && c.TenantId == Semilla.ClienteA);
        var correo = emisor.Enviados[0];
        correo.Asunto.Should().StartWith("Recarga de cupo: ");
        correo.Html.Should().Contain("Cliente Uno SAS").And.Contain("Consultas agregadas");
        correo.Html.Should().NotContain("9000").And.NotContain("9.000", "el correo no lleva lo pagado");
    }

    [Fact]
    public async Task SinDestinatario_Responde400ConElMensaje_YNoHayRecargaNiCorreo()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var id = await HabilitacionAsync();

        foreach (var r in new[] { await RecargarAsync(id), await RecargarAsync(id, "  ", null) })
        {
            r.Estado.Should().Be(EstadoOperacion.Invalido);
            r.Errores["destinatarios"].Should().Equal("Elija al menos un destinatario.");
        }

        await SinRecargaNiAvisosAsync();
    }

    [Theory]
    [InlineData("no-es-correo")]
    [InlineData("Nombre <a@cliente.test>")]
    [InlineData("a@cliente.test,b@otro.test")]
    public async Task CorreoInvalido_Responde400SinRepetirElTexto_YNoHayRecarga(string malo)
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var id = await HabilitacionAsync();

        var r = await RecargarAsync(id, "bien@cliente.test", malo);

        r.Estado.Should().Be(EstadoOperacion.Invalido);
        r.Errores["destinatarios"].Single().Should().Be("El destinatario 2 no es un correo válido.");
        await SinRecargaNiAvisosAsync();
    }

    [Fact]
    public async Task MasDeDiezDestinatarios_SeRechaza_YNoHayRecarga()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var id = await HabilitacionAsync();

        var r = await RecargarAsync(id, [.. Enumerable.Range(1, 11).Select(i => $"p{i}@cliente.test")]);

        r.Errores["destinatarios"].Should().Equal("Máximo 10 destinatarios.");
        await SinRecargaNiAvisosAsync();
    }

    [Fact]
    public async Task FallaLaEntrega_SeReintentaSinDuplicar_YLaRecargaNoSeToca()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var id = await HabilitacionAsync();
        await RecargarAsync(id, "uno@cliente.test");
        var emisor = new EmisorFalso { Falla = true };
        var log = new RegistroCapturado();

        await using (var db = NuevoContexto())
            (await Envio(db, emisor, log).DespacharPendientesAsync(10, ct)).Should().Be(new ResultadoDespacho(0, 1));

        await using (var db = NuevoContexto())
        {
            var aviso = await db.AvisosRecarga.SingleAsync(ct);
            aviso.Estado.Should().Be(EstadoAviso.Pendiente);
            aviso.Intentos.Should().Be(1);
            aviso.UltimoError.Should().Be(nameof(InvalidOperationException));
            (await db.Recargas.CountAsync(ct)).Should().Be(1);
            (await db.Habilitaciones.SingleAsync(ct)).CupoTotal.Should().Be(20);
        }

        log.Todo.Should().NotBeEmpty().And.NotContain("uno@cliente.test");
        emisor.Falla = false;
        _reloj.Avanzar(TimeSpan.FromMinutes(2));
        await using (var db = NuevoContexto())
            (await Envio(db, emisor).DespacharPendientesAsync(10, ct)).Enviados.Should().Be(1);
        emisor.Enviados.Should().ContainSingle();
    }

    [Fact]
    public async Task RecargarNoGeneraNiAlteraAvisosDeCupo()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var id = await HabilitacionAsync();

        await RecargarAsync(id, "uno@cliente.test");

        await using var db = NuevoContexto();
        (await db.AvisosCupo.CountAsync(ct)).Should().Be(0);
    }

    [Fact]
    public async Task PorHttp_SinDestinatario_400_YConDestinatario_201_ConElEnvioEnLaOutbox()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var id = await HabilitacionAsync();
        await using var app = await AnfitrionDeRecargas.IniciarAsync(ConexionBase, ct);
        var cliente = app.Cliente(superAdmin: true);
        var ruta = $"/api/v1/iruc/habilitaciones/{id}/recargas";

        var sin = await cliente.PostAsJsonAsync(ruta, new { valor = 9000 }, ct);
        sin.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await sin.Content.ReadAsStringAsync(ct)).Should().Contain("Elija al menos un destinatario.");
        var con = await cliente.PostAsJsonAsync(ruta, new { valor = 9000, destinatarios = UnDestinatario }, ct);
        con.StatusCode.Should().Be(HttpStatusCode.Created);
        (await con.Content.ReadAsStringAsync(ct)).Should().Contain("\"cliente\":\"Cliente Uno SAS\"");

        await app.DespacharAsync(ct);
        await using var db = NuevoContexto();
        var salida = await db.Set<Flit.Platform.Sdk.Messaging.OutboxMessage>().ToListAsync(ct);
        salida.Should().ContainSingle();
        salida[0].RoutingKey.Should().Be("notificaciones.email.send");
        salida[0].Payload.Should().Contain("iruc.aviso-recarga").And.Contain("uno@cliente.test");
    }
}
