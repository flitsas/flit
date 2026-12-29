using System.Net.Http.Json;
using System.Text;
using Flit.Comparendos.Api;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Buzon;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>
/// DP 2.0: si se volvió a la versión anterior y luego se avanzó otra vez, al arrancar se completa lo que esa versión escribió sin saber de
/// cartas, y no se toca nada de lo que movió la nueva.
/// </summary>
public sealed class DatosAnterioresTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>
{
    private static readonly DateOnly Radicada = new(2026, 10, 7), Limite = new(2026, 10, 29);

    // ── Lo que escribió la versión anterior ──

    [Theory]
    [InlineData(EstadoCartaDp.EnvioFallido, EstadoDp.Enviado, EstadoCartaDp.Enviada)]
    [InlineData(EstadoCartaDp.Enviando, EstadoDp.Respondido, EstadoCartaDp.Enviada)]
    [InlineData(EstadoCartaDp.EnvioFallido, EstadoDp.Enviando, EstadoCartaDp.Enviando)]
    [InlineData(EstadoCartaDp.Enviada, EstadoDp.EnvioFallido, EstadoCartaDp.EnvioFallido)]
    public async Task UnaCartaAtrasada_QuedaComoSuDerechoDePeticion(EstadoCartaDp estaba, EstadoDp paso, EstadoCartaDp queda)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, _, _, empresa) = await AnteriorAsync($"AT{(int)estaba}{(int)paso}");
        await Api.EnDbAsync(db => db.CartasDp.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.Estado, estaba).SetProperty(c => c.TomadaEn, Api.Reloj.Ahora), Ct));
        var correos = await EscribeLaAnteriorAsync(id, paso);
        var recibido = Guid.CreateVersion7();
        await Api.EnDbAsync(async db =>
        {
            db.CorreosEntrantes.Add(new CorreoEntrante { Id = recibido, MessageId = $"<{recibido}@movilidad.test>", Remitente = "ot@movilidad.test", RecibidoEn = Api.Reloj.Ahora, TenantId = empresa, DerechoPeticionId = id, CreadoEn = Api.Reloj.Ahora });
            await db.SaveChangesAsync(Ct);
        });

        await Program.MigrateAsync(Api.App);

        var (carta, dps, _) = await LeerAsync(id);
        var dp = dps.Single();
        carta.Should().BeEquivalentTo(new
        {
            Estado = queda, MotivoFallo = (string?)null, TomadaEn = (DateTimeOffset?)null, FechaRadicacion = Radicada, FechaLimiteRespuestaOt = Limite, RadicadoOrganismo = "ORG-77", CorreosDestino = new[] { "nuevo@movilidad.test" },
            dp.DocumentoArchivoId,
        });
        carta.EnviadaEn.Should().Be(queda == EstadoCartaDp.Enviada ? Api.Reloj.Ahora.AddHours(-3) : null, "cuenta desde el primer correo que salió");
        dp.Estado.Should().Be(paso, "el derecho de petición es el que manda: no cambia");
        (await Api.EnDbAsync(db => db.Comunicaciones.Where(m => correos.Contains(m.Id)).Select(m => m.CartaId).ToListAsync(Ct))).Should().Equal(id, id);
        (await Api.EnDbAsync(db => db.CorreosEntrantes.Where(m => m.Id == recibido).Select(m => m.CartaId).SingleAsync(Ct))).Should().Be(id);

        await NadaCambiaAsync(id);
    }

    [Fact]
    public async Task UnaCartaQueLaAnteriorVolvioAEnviar_TomaLasFechasNuevas_ConservandoCuandoSalio()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, _, _, _) = await AnteriorAsync("REENVIO");
        var salio = Api.Reloj.Ahora.AddDays(-20);
        await Api.EnDbAsync(db => db.CartasDp.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.Estado, EstadoCartaDp.Enviada).SetProperty(c => c.FechaRadicacion, new DateOnly(2026, 9, 1)).SetProperty(c => c.EnviadaEn, salio), Ct));
        await EscribeLaAnteriorAsync(id, EstadoDp.Enviado, conCorreos: false);

        await Program.MigrateAsync(Api.App);

        (await LeerAsync(id)).Carta.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, FechaRadicacion = Radicada, FechaLimiteRespuestaOt = Limite, RadicadoOrganismo = "ORG-77", EnviadaEn = salio });
        await NadaCambiaAsync(id);
    }

    [Theory]
    [InlineData("NIT", "9001234568", "900123456")] // el último dígito es el de verificación
    [InlineData("NIT", "1020304051", "1020304051")] // la cédula de una persona
    [InlineData(null, null, "900123456")]
    public async Task UnDerechoDePeticionSinCarta_QuedaConLaSuya(string? tipo, string? documento, string propietario)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, _, comparendo, empresa) = await AnteriorAsync($"SIN{documento}");
        await Api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == comparendo).ExecuteUpdateAsync(u => u.SetProperty(c => c.TipoDocumentoInfractor, tipo == null ? null : TipoDocumento.NIT)
            .SetProperty(c => c.NumeroDocumentoInfractor, documento).SetProperty(c => c.NitConsultado, "900123456"), Ct));
        var correos = await EscribeLaAnteriorAsync(id, EstadoDp.Enviado);
        await SoltarAsync(id);

        await Program.MigrateAsync(Api.App);

        var (carta, dps, _) = await LeerAsync(id);
        var dp = dps.Single();
        carta.Should().BeEquivalentTo(new
        {
            Id = id, TenantId = empresa, dp.Radicado, PropietarioDocumento = propietario, dp.OrganismoTransitoId, dp.TipologiaId, Canal = CanalRadicacionDp.Correo, Estado = EstadoCartaDp.Enviada, Total = 1, ParteSolicitud = (short)1,
            CorreosDestino = new[] { "nuevo@movilidad.test" }, dp.DocumentoArchivoId, EnviadaEn = Api.Reloj.Ahora.AddHours(-3), FechaRadicacion = Radicada, FechaLimiteRespuestaOt = Limite, RadicadoOrganismo = "ORG-77", dp.CreadoEn,
        });
        (dp.Id, dp.Orden).Should().Be((id, 1));
        (await Api.EnDbAsync(db => db.Comunicaciones.Where(m => correos.Contains(m.Id)).Select(m => m.CartaId).ToListAsync(Ct))).Should().Equal(id, id);
        await NadaCambiaAsync(id);
    }

    [Fact]
    public async Task SinOrganismoEnElCatalogo_SeQuedaSinCarta_YNoImpideLasDemas()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, _, _, _) = await AnteriorAsync("SINORG");
        var (otra, _, _, _) = await AnteriorAsync("CONORG");
        await SoltarAsync(id);
        await SoltarAsync(otra);
        var organismo = await Api.EnDbAsync(db => db.DerechosPeticion.Where(d => d.Id == id).Select(d => d.OrganismoTransitoId).SingleAsync(Ct));
        Task PonerOrganismoAsync(Guid nuevo) => Api.EnDbAsync(db => db.DerechosPeticion.Where(d => d.Id == id).ExecuteUpdateAsync(u => u.SetProperty(d => d.OrganismoTransitoId, nuevo), Ct));
        await PonerOrganismoAsync(Guid.NewGuid());

        await Program.MigrateAsync(Api.App);

        (await Api.EnDbAsync(db => db.DerechosPeticion.Where(d => d.Id == id).Select(d => d.CartaId).SingleAsync(Ct))).Should().BeNull();
        (await LeerAsync(otra)).Dps.Should().ContainSingle();
        var avisos = new Avisos();
        await CompletarAsync(avisos);
        avisos.Niveles.Should().Equal([LogLevel.Warning], "nadie lo ve en la lista de cartas: queda dicho en cada arranque");

        await PonerOrganismoAsync(organismo);
        (await CompletarAsync(avisos)).Should().Be(DatosCompletados.Nada with { SinCarta = 1 }, "cuando el organismo entra al catálogo, toma su carta");
    }

    [Fact]
    public async Task UnEnvioMasivoEnCurso_SeCierra_YDiceQueHacerConLoPendiente()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, _, _, empresa) = await AnteriorAsync("LOTE");
        var (abierto, conFallos, cerrado) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await Api.EnDbAsync(async db =>
        {
            var dp = await db.DerechosPeticion.AsNoTracking().SingleAsync(d => d.Id == id, Ct);
            LoteDp Lote(Guid lote, EstadoLoteDp estado, int fallidos) => new()
            {
                Id = lote, TenantId = empresa, TipologiaId = dp.TipologiaId!.Value, OrganismoTransitoId = dp.OrganismoTransitoId, Estado = estado, Total = 2, Fallidos = fallidos, CreadoPor = Guid.NewGuid(), CreadoEn = Api.Reloj.Ahora,
                TerminadoEn = estado == EstadoLoteDp.EnCurso ? null : Api.Reloj.Ahora,
            };
            LoteDpItem Fila(Guid lote, EstadoItemLote estado) => new() { Id = Guid.CreateVersion7(), LoteId = lote, ComparendoId = Guid.NewGuid(), Estado = estado };
            db.LotesDp.AddRange(Lote(abierto, EstadoLoteDp.EnCurso, 0), Lote(conFallos, EstadoLoteDp.EnCurso, 1), Lote(cerrado, EstadoLoteDp.Completado, 0));
            await db.SaveChangesAsync(Ct);
            db.LoteDpItems.AddRange(Fila(abierto, EstadoItemLote.Enviado), Fila(abierto, EstadoItemLote.Pendiente), Fila(conFallos, EstadoItemLote.Fallido), Fila(conFallos, EstadoItemLote.Pendiente), Fila(cerrado, EstadoItemLote.Enviado));
            await db.SaveChangesAsync(Ct);
        });

        await Program.MigrateAsync(Api.App);

        var lotes = await Api.EnDbAsync(db => db.LotesDp.AsNoTracking().Where(l => l.TenantId == empresa).ToDictionaryAsync(l => l.Id, Ct));
        lotes.Values.Should().OnlyContain(l => l.TerminadoEn != null);
        (lotes[abierto].Estado, lotes[abierto].Omitidos).Should().Be((EstadoLoteDp.Completado, 1));
        (lotes[conFallos].Estado, lotes[conFallos].Omitidos).Should().Be((EstadoLoteDp.CompletadoConErrores, 1));
        lotes[cerrado].Should().BeEquivalentTo(new { Estado = EstadoLoteDp.Completado, Omitidos = 0, TerminadoEn = Api.Reloj.Ahora });
        var filas = await Api.EnDbAsync(db => db.LoteDpItems.AsNoTracking().Where(i => i.LoteId == abierto || i.LoteId == conFallos).ToListAsync(Ct));
        filas.Where(i => i.Motivo is not null).Should().HaveCount(2).And.OnlyContain(i => i.Estado == EstadoItemLote.Omitido && i.Motivo!.EndsWith("Arma una carta con este comparendo."));
        await NadaCambiaAsync(id);
    }

    // ── Lo que movió la versión nueva ──

    [Theory]
    [InlineData("reintentada", EstadoCartaDp.Enviada)]
    [InlineData("insistida", EstadoCartaDp.Enviada)]
    [InlineData("descartada", EstadoCartaDp.Descartada)]
    [InlineData("por radicar", EstadoCartaDp.PorRadicar)]
    [InlineData("radicada", EstadoCartaDp.Enviada)]
    [InlineData("radicación anulada", EstadoCartaDp.PorRadicar)]
    [InlineData("en preparación", EstadoCartaDp.EnPreparacion)]
    public async Task UnaCartaDeAntesQueYaMovioLaVersionNueva_NoSeToca(string caso, EstadoCartaDp queda)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _, _) = await AnteriorAsync($"NUEVA{caso.Length}");
        async Task PedirAsync(string ruta, HttpContent? cuerpo = null) => (await cliente.PostAsync($"{Raiz}/cartas-dp/{id}/{ruta}", cuerpo, Ct)).EnsureSuccessStatusCode();
        if (caso is "por radicar" or "radicada" or "radicación anulada")
            await CanalAsync(CanalRadicacionDp.Portal);
        if (caso == "descartada")
            await PedirAsync("descartar", JsonContent.Create(new { motivo = "Ya no va" }));
        else if (caso == "en preparación")
            await Api.EnDbAsync(async db =>
            {
                await db.CartasDp.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.Estado, EstadoCartaDp.EnPreparacion), Ct);
                await db.DerechosPeticion.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.Estado, EstadoDp.Enviando), Ct);
            });
        else
            await PedirAsync("reintentar");
        await Api.App.Services.GetRequiredService<DespachadorCorreos>().DespacharPendientesAsync(Ct);
        if (caso is "radicada" or "radicación anulada")
        {
            using var form = new MultipartFormDataContent { { new StringContent("2026-10-09"), "fecha" }, { new StringContent("77"), "radicadoOrganismo" }, { new StringContent("Portal"), "medio" } };
            form.Add(new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.4 constancia")), "soporte", "constancia.pdf");
            await PedirAsync("radicar", form);
        }

        if (caso == "radicación anulada")
            await PedirAsync("radicacion/anular", JsonContent.Create(new { motivo = "Era de otra carta" }));
        if (caso == "insistida")
            await InsistenciaDePrueba.EnviadaAsync(Api, id, Buzon);
        (await LeerAsync(id)).Carta.Estado.Should().Be(queda);

        await NadaCambiaAsync(id);
    }

    // ── Al arrancar ──

    [Fact]
    public async Task DosServidoresALaVez_VanDeAUno()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, _, _, _) = await AnteriorAsync("DOS");
        await SoltarAsync(id);
        Task<DatosCompletados?>[] servidores = [];
        await Api.EnDbAsync(db => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended('comparendos.datos_anteriores', 0))", Ct);
            servidores = [CompletarAsync(), CompletarAsync()];
            for (var i = 0; await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_locks WHERE locktype = 'advisory' AND NOT granted AND database = (SELECT oid FROM pg_database WHERE datname = current_database())").SingleAsync(Ct) < 2; i++)
            {
                i.Should().BeLessThan(100, "los dos deberían esperar su turno");
                await Task.Delay(50, Ct);
            }

            await tx.CommitAsync(Ct);
        }));

        (await Task.WhenAll(servidores)).Should().BeEquivalentTo([DatosCompletados.Nada with { SinCarta = 1 }, DatosCompletados.Nada], "el segundo ya no encuentra nada que hacer, y no falla");
    }

    [Fact]
    public async Task SiFalla_ArrancaIgual_NoDejaNadaAMedias_YLoRepiteElSiguienteArranque()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, _, _, _) = await AnteriorAsync("FALLA");
        await SoltarAsync(id);
        Task<Guid?> CartaAsync() => Api.EnDbAsync(db => db.DerechosPeticion.Where(d => d.Id == id).Select(d => d.CartaId).SingleAsync(Ct));
        var avisos = new Avisos();
        // Lo último que toca: lo anterior ya estaría hecho.
        await Api.EnDbAsync(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE comparendos.lote_dp RENAME TO lote_dp_x", Ct));
        try
        {
            await Program.MigrateAsync(Api.App);
            (await CompletarAsync(avisos)).Should().BeNull();
            (await CartaAsync()).Should().BeNull("o todo o nada");
            avisos.Niveles.Should().Equal(LogLevel.Error);
        }
        finally
        {
            await Api.EnDbAsync(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE comparendos.lote_dp_x RENAME TO lote_dp", Ct));
        }

        (await CompletarAsync(avisos)).Should().Be(DatosCompletados.Nada with { SinCarta = 1 });
        (await CartaAsync()).Should().Be(id);
        (await CompletarAsync(avisos)).Should().Be(DatosCompletados.Nada);
        avisos.Niveles.Should().Equal([LogLevel.Error, LogLevel.Information], "sin nada que completar no dice nada");
    }

    // ── Atajos ──

    /// <summary>Un derecho de petición de antes, con la carta que le puso la migración.</summary>
    private async Task<(Guid Id, HttpClient Cliente, Guid Comparendo, Guid Empresa)> AnteriorAsync(string prefijo)
    {
        var (empresa, cliente, ids) = await ListaAsync(prefijo, 1, viejos: true);
        return (await AnteriorFallidaAsync(empresa, cliente, ids[0]), cliente, ids[0], empresa);
    }

    /// <summary>La versión anterior solo cambia el derecho de petición, y sus correos no dicen de qué carta son.</summary>
    private async Task<Guid[]> EscribeLaAnteriorAsync(Guid id, EstadoDp estado, bool conCorreos = true)
    {
        Guid[] correos = conCorreos ? [Guid.CreateVersion7(), Guid.CreateVersion7()] : [];
        var documento = Guid.NewGuid();
        await Api.EnDbAsync(async db =>
        {
            var dp = await db.DerechosPeticion.SingleAsync(d => d.Id == id, Ct);
            db.Comunicaciones.AddRange(correos.Select((m, i) => new ComunicacionSaliente
            {
                Id = m, TenantId = dp.TenantId, ComparendoId = dp.ComparendoId, Tipo = TipoComunicacion.DpOt, PlantillaClave = "comparendos.dp_ot", CuerpoHtmlArchivoId = Guid.NewGuid(), Estado = EstadoComunicacion.Enviado,
                CreadoEn = Api.Reloj.Ahora.AddHours(-4), EnviadoEn = Api.Reloj.Ahora.AddHours(i - 3),
            }));
            (dp.Estado, dp.FechaRadicacion, dp.FechaLimiteRespuestaOt, dp.RadicadoOrganismo, dp.DocumentoArchivoId) = (estado, Radicada, Limite, "ORG-77", documento);
            (dp.CorreosDestino, dp.ComunicacionIds) = (["nuevo@movilidad.test"], [.. correos]);
            await db.SaveChangesAsync(Ct);
        });
        return correos;
    }

    /// <summary>Como nace uno en la versión anterior: sin carta.</summary>
    private Task SoltarAsync(Guid id) => Api.EnDbAsync(async db =>
    {
        await db.DerechosPeticion.Where(d => d.Id == id).ExecuteUpdateAsync(u => u.SetProperty(d => d.CartaId, (Guid?)null), Ct);
        await db.CartasDp.Where(c => c.Id == id).ExecuteDeleteAsync(Ct);
    });

    /// <summary>Con todo al día, volver a arrancar no cambia nada.</summary>
    private async Task NadaCambiaAsync(Guid id)
    {
        var antes = await LeerAsync(id);
        (await CompletarAsync()).Should().Be(DatosCompletados.Nada);
        (await LeerAsync(id)).Should().BeEquivalentTo(antes);
    }

    private Task<DatosCompletados?> CompletarAsync(ILogger? avisos = null) => Api.EnDbAsync(db => DatosAnteriores.CompletarAsync(db, avisos ?? NullLogger.Instance, Ct));

    private sealed class Avisos : ILogger
    {
        public List<LogLevel> Niveles { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Niveles.Add(logLevel);
    }
}
