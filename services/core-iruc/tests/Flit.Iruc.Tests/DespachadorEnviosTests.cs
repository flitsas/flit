using System.Collections.Concurrent;
using Flit.Iruc.Api;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Tests.Apoyo;
using Flit.Platform.Sdk.Messaging;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>HU #15173 — despachador de envíos programados contra Postgres real y con un emisor falso: no sale correo de verdad.</summary>
public sealed class DespachadorEnviosTests : BaseEnvios
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>La programación semanal de la semilla: lunes 7 de diciembre de 2026 a las 08:00 de Colombia.</summary>
    private static readonly DateTimeOffset Lunes = new(2026, 12, 7, 13, 0, 0, TimeSpan.Zero);

    private sealed class EmisorFalso : IEmisorConsultas
    {
        public bool Falla { get; set; }

        public ConcurrentQueue<CorreoConsulta> Enviados { get; } = new();

        public void Enviar(CorreoConsulta correo)
        {
            if (Falla)
                throw new InvalidOperationException("Entrega caída (prueba) para gerencia@cliente.test.");
            Enviados.Enqueue(correo);
        }
    }

    private readonly EmisorFalso _emisor = new();

    private async Task<ResultadoEnvios> DespacharAsync(RegistroCapturado? registro = null)
    {
        await using var db = NuevoContexto();
        using var logs = registro?.ComoFabrica();
        var log = logs is null ? Semilla.Log<DespachadorEnviosHandler>() : Microsoft.Extensions.Logging.LoggerFactoryExtensions.CreateLogger<DespachadorEnviosHandler>(logs);
        return await new DespachadorEnviosHandler(new ColaEnvios(db), Armador(db), _emisor, Reloj, log).DespacharAsync(20, Ct);
    }

    private void IrA(DateTimeOffset instante) => Reloj.Avanzar(instante - Reloj.GetUtcNow());

    private async Task<Guid> ProgramarAsync(Alcance quien, string nombre = "Mis placas", FiltrosConsulta? filtros = null, SolicitudProgramacion? solicitud = null)
    {
        var id = await GuardarConsultaAsync(quien, nombre, filtros);
        var r = await ProgramandoAsync(h => h.GuardarAsync(quien, id.ToString(), solicitud ?? Semanal(), Ct));
        r.Errores.Should().BeEmpty();
        return id;
    }

    private Task<long> ContarEnviosAsync(EstadoEnvioConsulta estado) =>
        ApoyoMigraciones.EscalarAsync<long>(ConexionBase, $"SELECT count(*) FROM iruc.envios_consulta WHERE estado = {(int)estado}", Ct);

    private async Task SembrarOmitiendoAsync()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarConsumosAsync();
    }

    [Fact]
    public async Task EnHora_SaleUnCorreo_ConLosCamposMarcados_YAvanzaLaProxima()
    {
        await SembrarOmitiendoAsync();
        await ProgramarAsync(Ana, solicitud: Semanal() with { Cc = ["conta@cliente.test"] });

        IrA(Lunes.AddMinutes(-1));
        var antes = await DespacharAsync();
        IrA(Lunes);
        var r = await DespacharAsync();
        var otraVuelta = await DespacharAsync();

        antes.Enviados.Should().Be(0);
        r.Enviados.Should().Be(1);
        otraVuelta.Enviados.Should().Be(0);
        var correo = _emisor.Enviados.Should().ContainSingle().Subject;
        correo.Para.Should().Equal("gerencia@cliente.test");
        correo.Cc.Should().Equal("conta@cliente.test");
        correo.Asunto.Should().Be("Reporte Mis placas");
        correo.Html.Should().Contain("Placa</th>").And.NotContain("Compa&#241;&#237;a</th>").And.NotContain("Servicio</th>").And.Contain(PlacaA);
        var p = (await ProgramacionesAsync()).Single();
        p.ProximaEjecucion.Should().Be(Lunes.AddDays(7));
        p.UltimoEnvio.Should().Be(Lunes);
        (await ContarEnviosAsync(EstadoEnvioConsulta.Enviado)).Should().Be(1);
    }

    [Fact]
    public async Task Aislamiento_ElCorreoDeUnCliente_NuncaLlevaOtraCompania()
    {
        await SembrarOmitiendoAsync();
        var id = await ProgramarAsync(Ana);
        // Alguien altera la consulta guardada para pedir otra compañía o ninguna: el alcance de la programación manda.
        await ApoyoMigraciones.EjecutarAsync(ConexionBase,
            $$"""UPDATE iruc.consultas_guardadas SET filtros = '{"tenantId":"{{Semilla.ClienteB}}","periodo":"todo"}' WHERE id = '{{id}}'""", Ct);

        IrA(Lunes);
        await DespacharAsync();

        var html = _emisor.Enviados.Should().ContainSingle().Subject.Html;
        html.Should().Contain(PlacaA).And.NotContain(PlacaB).And.NotContain("Cliente Dos");
    }

    [Fact]
    public async Task SuperAdmin_SinCompania_LlevaTodas_YConCompaniaSoloEsa()
    {
        await SembrarOmitiendoAsync();
        await ProgramarAsync(SuperAdmin(), "Todas");
        await ProgramarAsync(SuperAdmin(), "Solo Dos", new FiltrosConsulta { TenantId = Semilla.ClienteB, Periodo = "todo" });

        IrA(Lunes);
        await DespacharAsync();

        var correos = _emisor.Enviados.ToDictionary(c => c.Asunto, c => c.Html);
        correos["Reporte Todas"].Should().Contain(PlacaA).And.Contain(PlacaB);
        correos["Reporte Solo Dos"].Should().Contain(PlacaB).And.NotContain(PlacaA);
    }

    [Fact]
    public async Task ValoresDeLaTabla_VanCodificados()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarConsumosAsync("<a href=\"https://malo.test\">Dos</a>");
        await ProgramarAsync(SuperAdmin());

        IrA(Lunes);
        await DespacharAsync();

        _emisor.Enviados.Single().Html.Should().NotContain("<a href=\"https://malo.test\">").And.Contain("&lt;a href=&quot;https://malo.test&quot;&gt;Dos&lt;/a&gt;");
    }

    [Fact]
    public async Task SinFilas_NoSaleCorreo_QuedaLaConstancia_YAvanza()
    {
        await SembrarOmitiendoAsync();
        await ProgramarAsync(Ana, filtros: new FiltrosConsulta { Placas = "ZZZ999" });

        IrA(Lunes);
        var r = await DespacharAsync();

        r.Should().Be(new ResultadoEnvios(0, 1, 0));
        _emisor.Enviados.Should().BeEmpty();
        (await ContarEnviosAsync(EstadoEnvioConsulta.Omitido)).Should().Be(1);
        (await ProgramacionesAsync()).Single().ProximaEjecucion.Should().Be(Lunes.AddDays(7));
    }

    [Fact]
    public async Task FallaDeEntrega_SeReintentaConEsperaCreciente_YElBuenoNoSeRepite()
    {
        await SembrarOmitiendoAsync();
        await ProgramarAsync(Ana);
        var registro = new RegistroCapturado();
        _emisor.Falla = true;

        IrA(Lunes);
        (await DespacharAsync(registro)).Fallidos.Should().Be(1);
        IrA(Lunes.AddSeconds(30));
        (await DespacharAsync(registro)).Fallidos.Should().Be(0, "todavía no toca reintentar");
        IrA(Lunes.AddMinutes(1));
        (await DespacharAsync(registro)).Fallidos.Should().Be(1);
        IrA(Lunes.AddMinutes(3));
        (await DespacharAsync(registro)).Fallidos.Should().Be(0, "la segunda espera es mayor");
        _emisor.Falla = false;
        IrA(Lunes.AddMinutes(6));
        (await DespacharAsync(registro)).Enviados.Should().Be(1);
        IrA(Lunes.AddHours(5));
        (await DespacharAsync(registro)).Enviados.Should().Be(0);

        _emisor.Enviados.Should().ContainSingle();
        (await ContarEnviosAsync(EstadoEnvioConsulta.Enviado)).Should().Be(1);
        registro.Todo.Should().Contain("InvalidOperationException").And.NotContain("@").And.NotContain(PlacaA);
    }

    private Task<ResultadoOperacion<ProgramacionVista>> PausarAsync(Alcance quien, Guid id) =>
        ProgramandoAsync(h => h.PausarAsync(quien, id.ToString(), Ct));

    private Task<ResultadoOperacion<ProgramacionVista>> ReanudarAsync(Alcance quien, Guid id) =>
        ProgramandoAsync(h => h.ReanudarAsync(quien, id.ToString(), Ct));

    [Fact]
    public async Task Pausada_NoSale_YAlReanudarNoEnviaLoAtrasado()
    {
        await SembrarOmitiendoAsync();
        var id = await ProgramarAsync(Ana);

        var pausa = await PausarAsync(Ana, id);
        var otraPausa = await PausarAsync(Ana, id);
        IrA(Lunes.AddDays(8));
        var enPausa = await DespacharAsync();
        var reanudada = await ReanudarAsync(Ana, id);
        var otraVez = await ReanudarAsync(Ana, id);
        var trasReanudar = await DespacharAsync();

        pausa.Valor!.Activa.Should().BeFalse();
        pausa.Valor.ProximaEjecucion.Should().BeNull();
        otraPausa.Estado.Should().Be(EstadoOperacion.Ok);
        enPausa.Should().Be(new ResultadoEnvios(0, 0, 0));
        reanudada.Valor!.Activa.Should().BeTrue();
        reanudada.Valor.ProximaEjecucion.Should().Be(Lunes.AddDays(14));
        otraVez.Valor.Should().BeEquivalentTo(reanudada.Valor);
        trasReanudar.Should().Be(new ResultadoEnvios(0, 0, 0));
        _emisor.Enviados.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pausar_AnulaElReintentoPendiente_AunqueSeReanude(bool reanudar)
    {
        await SembrarOmitiendoAsync();
        var id = await ProgramarAsync(Ana);
        _emisor.Falla = true;
        IrA(Lunes);
        (await DespacharAsync()).Fallidos.Should().Be(1);
        _emisor.Falla = false;

        await PausarAsync(Ana, id);
        if (reanudar)
            await ReanudarAsync(Ana, id);
        IrA(Lunes.AddHours(2));

        (await DespacharAsync()).Should().Be(new ResultadoEnvios(0, 0, 0));
        _emisor.Enviados.Should().BeEmpty();
        (await ContarEnviosAsync(EstadoEnvioConsulta.Omitido)).Should().Be(1);
    }

    [Fact]
    public async Task PausarYReanudar_SinProgramacionOAjena_Es404()
    {
        await SembrarOmitiendoAsync();
        var sinProgramar = await GuardarConsultaAsync(Ana, "Sin envío");
        var id = await ProgramarAsync(Ana);
        var beto = Cliente(Semilla.ClienteA, "beto");

        (await PausarAsync(Ana, sinProgramar)).Estado.Should().Be(EstadoOperacion.NoEncontrado);
        (await ReanudarAsync(Ana, sinProgramar)).Estado.Should().Be(EstadoOperacion.NoEncontrado);
        (await PausarAsync(beto, id)).Estado.Should().Be(EstadoOperacion.NoEncontrado);
        (await ReanudarAsync(beto, id)).Estado.Should().Be(EstadoOperacion.NoEncontrado);
        (await ProgramacionesAsync()).Single().Activa.Should().BeTrue();
    }

    [Fact]
    public async Task TrasCincoIntentos_QuedaFallido_YNoSeInsiste()
    {
        await SembrarOmitiendoAsync();
        await ProgramarAsync(Ana);
        _emisor.Falla = true;

        for (var i = 0; i < EnvioConsulta.IntentosMaximos; i++)
        {
            IrA(Lunes.AddHours(2 * i));
            (await DespacharAsync()).Fallidos.Should().Be(1);
        }

        IrA(Lunes.AddHours(20));
        (await DespacharAsync()).Should().Be(new ResultadoEnvios(0, 0, 0));
        (await ContarEnviosAsync(EstadoEnvioConsulta.Fallido)).Should().Be(1);
    }

    [Fact]
    public async Task DosReplicasALaVez_CadaProgramacionSaleUnaSolaVez()
    {
        await SembrarOmitiendoAsync();
        for (var i = 0; i < 8; i++)
            await ProgramarAsync(Ana, $"Consulta {i}");

        IrA(Lunes);
        var vueltas = await Task.WhenAll(DespacharAsync(), DespacharAsync());

        vueltas.Sum(v => v.Enviados).Should().Be(8);
        _emisor.Enviados.Select(c => c.Asunto).Should().HaveCount(8).And.OnlyHaveUniqueItems();
        (await ContarEnviosAsync(EstadoEnvioConsulta.Enviado)).Should().Be(8);
    }

    [Fact]
    public async Task FilaBloqueadaPorOtraReplica_SeSalta_SinEsperar()
    {
        await SembrarOmitiendoAsync();
        await ProgramarAsync(Ana);
        IrA(Lunes);
        await using var cn = new NpgsqlConnection(ConexionBase);
        await cn.OpenAsync(Ct);
        await using var tx = await cn.BeginTransactionAsync(Ct);
        await using (var cmd = new NpgsqlCommand("SELECT id FROM iruc.programaciones_consulta FOR UPDATE", cn, tx))
            await cmd.ExecuteNonQueryAsync(Ct);

        var bloqueada = await DespacharAsync().WaitAsync(TimeSpan.FromSeconds(15), Ct);
        await tx.RollbackAsync(Ct);
        var libre = await DespacharAsync();

        bloqueada.Enviados.Should().Be(0);
        libre.Enviados.Should().Be(1);
    }

    [Fact]
    public async Task ServicioApagadoVariasSemanas_SaleUnSoloCorreo()
    {
        await SembrarOmitiendoAsync();
        await ProgramarAsync(Ana);

        IrA(Lunes.AddDays(22));
        var r = await DespacharAsync();

        r.Enviados.Should().Be(1);
        (await ProgramacionesAsync()).Single().ProximaEjecucion.Should().Be(Lunes.AddDays(28));
    }

    [Fact]
    public async Task ConElAnfitrion_ElCorreoQuedaEnLaOutbox_ConLaMarcaDeEnviado()
    {
        await SembrarOmitiendoAsync();
        await ProgramarAsync(Ana, solicitud: Semanal("uno@cliente.test", "dos@cliente.test") with { Cc = ["conta@cliente.test"] });
        await using var app = Program.Build([], b =>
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
                ["Servicio:GrpcPort"] = "5998",
            });
        });
        // El anfitrión usa el reloj real: la programación se deja vencida.
        await ApoyoMigraciones.EjecutarAsync(ConexionBase, "UPDATE iruc.programaciones_consulta SET proxima_ejecucion = now() - interval '1 minute'", Ct);

        await using (var scope = app.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<DespachadorEnviosHandler>().DespacharAsync(20, Ct)).Enviados.Should().Be(1);

        await using var db = NuevoContexto();
        var salida = (await db.Set<OutboxMessage>().ToListAsync(Ct)).Should().ContainSingle().Subject;
        salida.RoutingKey.Should().Be("notificaciones.email.send");
        salida.Payload.Should().Contain("\"destinatariosAdicionales\":[\"dos@cliente.test\",\"conta@cliente.test\"]")
            .And.Contain("uno@cliente.test").And.Contain("\"remitenteNombre\":\"FLIT\"");
        (await ContarEnviosAsync(EstadoEnvioConsulta.Enviado)).Should().Be(1);
    }

    [Theory]
    // Mensual día 15 a las 08:00 de Colombia = 13:00 UTC.
    [InlineData("2026-12-02T10:00:00Z", "2026-12-15T13:00:00Z")]
    [InlineData("2026-12-15T12:59:00Z", "2026-12-15T13:00:00Z")]
    [InlineData("2026-12-15T13:00:00Z", "2027-01-15T13:00:00Z")]
    public void Proxima_Mensual_EnHoraDeColombia(string desde, string esperada) =>
        CalculoProximaEjecucion.Siguiente(Periodicidad.Mensual, [], 15, new TimeOnly(8, 0), DateTimeOffset.Parse(desde, System.Globalization.CultureInfo.InvariantCulture))
            .Should().Be(DateTimeOffset.Parse(esperada, System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public void Proxima_Semanal_UsaElDiaDeColombia_NoElDeUtc()
    {
        // Lunes 7 a las 23:00 de Colombia ya es martes 8 en UTC.
        var domingoNoche = new DateTimeOffset(2026, 12, 7, 2, 0, 0, TimeSpan.Zero);

        CalculoProximaEjecucion.Siguiente(Periodicidad.Semanal, [1, 4], null, new TimeOnly(23, 0), domingoNoche)
            .Should().Be(new DateTimeOffset(2026, 12, 8, 4, 0, 0, TimeSpan.Zero));
    }
}
