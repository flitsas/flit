using System.Net;
using System.Net.Http.Json;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.Ejecucion;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;
using M = Flit.Impuestos.Tests.Liquidaciones.EntornoMasiva;
using R = Flit.Impuestos.Tests.Resultados.EntornoResultados;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 (B1, B2; plan C.0) — la ejecución como registro completo: <c>liquidacion_item_intentos</c> guarda un intento abierto por
/// ítem desde que nace, el resultado se escribe también en él, relanzar lo cierra sin borrar vigencias ni recibos, y un intento
/// cerrado ya no se puede modificar (trigger). El backfill de M2 abre el intento de los ítems que existían.
/// </summary>
/// <example>
/// <code>
/// var (api, empresa, lote, item) = ...; // relanzar y aplicar el resultado del intento 2
/// var intentos = await SqlFlota.FilasAsync(api, "SELECT numero, abierto FROM impuestos.liquidacion_item_intentos WHERE item_id = @i", ct, ("i", item));
/// </code>
/// </example>
public sealed class EjecucionesCompletasTests
{
    private static readonly string[] Gestor = [Permisos.LiquidacionesVer, Permisos.LiquidacionesCrear];

    private const string SqlIntentos =
        "SELECT numero, abierto, disparo, estado, resultado_status, total_a_pagar, attempt_api, parcial, warnings::text AS warnings, terminado_en " +
        "FROM impuestos.liquidacion_item_intentos WHERE item_id = @i ORDER BY numero";

    // ------------------------------------------------------------------ B1

    [Fact]
    public async Task B1_backfill_abre_el_intento_de_cada_item_con_su_resultado_y_sus_vigencias()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        var creada = new DateTimeOffset(2026, 12, 1, 14, 0, 0, TimeSpan.Zero);
        var (loteIndividual, individuales) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["IND001"], ct, EstadoItem.Exitoso, creada);
        var (_, masivos) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["MAS001", "MAS002"], ct, EstadoItem.Exitoso, creada);
        await using (var db = api.Contexto(empresa))
        {
            await db.Set<LiquidacionItem>().Where(i => i.Id == individuales[0]).ExecuteUpdateAsync(s => s
                .SetProperty(i => i.ResultadoStatus, "con_deuda").SetProperty(i => i.TotalAPagar, 884_000m), ct);
            await db.Set<LiquidacionItem>().Where(i => i.Id == masivos[0]).ExecuteUpdateAsync(s => s
                .SetProperty(i => i.ResultadoStatus, "con_deuda").SetProperty(i => i.TotalAPagar, 100m).SetProperty(i => i.NumeroIntento, 2), ct);
            db.Add(new LiquidacionPeriodo { ItemId = individuales[0], TenantId = empresa, Periodo = "2025", TotalAPagar = 884_000m });
            db.Add(new LiquidacionPeriodo { ItemId = masivos[0], TenantId = empresa, Periodo = "2024", TotalAPagar = 100m });
            db.Add(new Recibo { ItemId = masivos[0], TenantId = empresa, FileIdApi = "f-1", Tipo = TipoRecibo.Vigencia, Periodos = ["2024"] });
            await db.SaveChangesAsync(ct);
        }

        // El intento 1 del ítem masivo ya estaba cerrado (R3): el backfill no lo toca.
        await SqlFlota.EjecutarAsync(api,
            "INSERT INTO impuestos.liquidacion_item_intentos (id, item_id, tenant_id, numero, estado, registrado_en) VALUES (@id, @i, @t, 1, 'ERROR', now())",
            ct, ("id", Guid.CreateVersion7()), ("i", masivos[0]), ("t", empresa));
        // Simula el estado anterior a M2: ningún intento abierto.
        await SqlFlota.EjecutarAsync(api, "DELETE FROM impuestos.liquidacion_item_intentos WHERE tenant_id = @t AND abierto", ct, ("t", empresa));

        await SqlFlota.EjecutarAsync(api, SqlBackfill(), ct);

        var ind = await SqlFlota.FilasAsync(api, SqlIntentos, ct, ("i", individuales[0]));
        ind.Should().ContainSingle();
        ind[0]["numero"].Should().Be(1);
        ind[0]["abierto"].Should().Be(true);
        ind[0]["disparo"].Should().Be("EXPRESS", "el lote es individual");
        ind[0]["resultado_status"].Should().Be("con_deuda");
        ind[0]["total_a_pagar"].Should().Be(884_000m);

        var mas = await SqlFlota.FilasAsync(api, SqlIntentos, ct, ("i", masivos[0]));
        mas.Select(f => (int)f["numero"]!).Should().Equal(1, 2);
        mas[0]["abierto"].Should().Be(false);
        mas[1]["abierto"].Should().Be(true);
        mas[1]["disparo"].Should().Be("CARGA");
        mas[1]["total_a_pagar"].Should().Be(100m);
        (await SqlFlota.FilasAsync(api, "SELECT intento_numero FROM impuestos.liquidacion_periodos WHERE item_id = @i", ct, ("i", masivos[0])))
            .Single()["intento_numero"].Should().Be(2, "las vigencias quedan en el intento en curso");
        (await SqlFlota.FilasAsync(api, "SELECT intento_numero FROM impuestos.recibos WHERE item_id = @i", ct, ("i", masivos[0])))
            .Single()["intento_numero"].Should().Be(2);
        (await SqlFlota.FilasAsync(api, "SELECT creado_en FROM impuestos.liquidacion_items WHERE id = @i", ct, ("i", individuales[0])))
            .Single()["creado_en"].Should().Be(creada.UtcDateTime, "creado_en sale de liquidaciones.creada_en");

        // Idempotente: una segunda corrida no abre otro intento.
        await SqlFlota.EjecutarAsync(api, SqlBackfill(), ct);
        (await SqlFlota.FilasAsync(api, SqlIntentos, ct, ("i", masivos[1]))).Should().ContainSingle();
        _ = loteIndividual;
    }

    [Fact]
    public async Task B1_un_intento_cerrado_y_sus_vigencias_no_se_pueden_modificar()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, lote, item) = await SembrarConErrorAsync(api, ct);
        (await RelanzarAsync(api, empresa, lote, item, ct)).Should().Be(HttpStatusCode.OK);

        var cambiarIntento = () => SqlFlota.EjecutarAsync(api,
            "UPDATE impuestos.liquidacion_item_intentos SET total_a_pagar = 1 WHERE item_id = @i AND numero = 1", ct, ("i", item));
        (await cambiarIntento.Should().ThrowAsync<PostgresException>()).Which.MessageText.Should().Contain("inmutable");

        var cambiarVigencia = () => SqlFlota.EjecutarAsync(api,
            "UPDATE impuestos.liquidacion_periodos SET total_a_pagar = 1 WHERE item_id = @i AND intento_numero = 1", ct, ("i", item));
        (await cambiarVigencia.Should().ThrowAsync<PostgresException>()).Which.MessageText.Should().Contain("inmutable");

        var borrarVigencia = () => SqlFlota.EjecutarAsync(api,
            "DELETE FROM impuestos.liquidacion_periodos WHERE item_id = @i AND intento_numero = 1", ct, ("i", item));
        (await borrarVigencia.Should().ThrowAsync<PostgresException>()).Which.MessageText.Should().Contain("inmutable");
    }

    [Fact]
    public async Task B1_la_individual_abre_su_intento_express_al_crearse()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);

        var r = await api.Cliente(api.Token(empresa: empresa, permisos: Gestor))
            .PostAsJsonAsync("/api/v1/impuestos/liquidaciones/individual", new { placa = "ABC123" }, ct);
        r.StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.OK);

        var filas = await SqlFlota.FilasAsync(api,
            "SELECT t.numero, t.abierto, t.disparo, t.iniciado_en, i.creado_en FROM impuestos.liquidacion_item_intentos t " +
            "JOIN impuestos.liquidacion_items i ON i.id = t.item_id WHERE t.tenant_id = @t", ct, ("t", empresa));
        filas.Should().ContainSingle();
        filas[0]["numero"].Should().Be(1);
        filas[0]["abierto"].Should().Be(true);
        filas[0]["disparo"].Should().Be("EXPRESS");
        filas[0]["creado_en"].Should().NotBeNull();
    }

    // ------------------------------------------------------------------ B2

    [Fact]
    public async Task B2_un_reproceso_no_borra_la_ejecucion_anterior()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, lote, item) = await SembrarConErrorAsync(api, ct);

        (await RelanzarAsync(api, empresa, lote, item, ct)).Should().Be(HttpStatusCode.OK);
        await EnviarAsync(api, empresa, item, "c-2", ct);
        (await R.AplicarAsync(api, empresa, item, R.Consulta("c-2", resultStatus: "paz_y_salvo", totalToPay: "0"), ct))
            .Should().Be(Flit.Impuestos.Api.Modulos.Resultados.Aplicacion.Aplicado);

        var intentos = await SqlFlota.FilasAsync(api, SqlIntentos, ct, ("i", item));
        intentos.Should().HaveCount(2, "el detalle muestra 2 ejecuciones");
        intentos[0]["abierto"].Should().Be(false);
        intentos[0]["total_a_pagar"].Should().Be(1234.5m, "la anterior conserva su total");
        intentos[0]["disparo"].Should().Be("CARGA");
        intentos[0]["terminado_en"].Should().NotBeNull();
        intentos[1]["abierto"].Should().Be(true);
        intentos[1]["disparo"].Should().Be("REPROCESO");
        intentos[1]["resultado_status"].Should().Be("paz_y_salvo");

        (await SqlFlota.FilasAsync(api, "SELECT periodo FROM impuestos.liquidacion_periodos WHERE item_id = @i AND intento_numero = 1", ct, ("i", item)))
            .Should().HaveCount(2, "la anterior conserva sus 2 vigencias");
        (await SqlFlota.FilasAsync(api, "SELECT id FROM impuestos.recibos WHERE item_id = @i AND intento_numero = 1", ct, ("i", item)))
            .Should().ContainSingle("y sus recibos");
    }

    [Fact]
    public async Task B2_manda_el_mayor_attempt_tambien_en_el_intento()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, item) = await SembrarEnviadoAsync(api, "c-1", ct);

        await R.AplicarAsync(api, empresa, item, R.Consulta("c-1", attempt: 2), ct);
        await R.AplicarAsync(api, empresa, item, R.Consulta("c-1", status: "failed", attempt: 1, errorCode: "timeout", errorMessage: "x"), ct);

        var intento = (await SqlFlota.FilasAsync(api, SqlIntentos, ct, ("i", item))).Should().ContainSingle().Subject;
        intento["attempt_api"].Should().Be(2);
        intento["estado"].Should().Be("EXITOSO");
        intento["resultado_status"].Should().Be("con_deuda");
    }

    [Fact]
    public async Task B2_un_failed_no_cambia_las_vigencias_del_intento()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, item) = await SembrarEnviadoAsync(api, "c-1", ct);

        await R.AplicarAsync(api, empresa, item, R.Consulta("c-1", status: "partial", attempt: 1, warnings: "[\"pdf_download_failed\"]"), ct);
        await R.AplicarAsync(api, empresa, item, R.Consulta("c-1", status: "failed", attempt: 2, errorCode: "timeout", errorMessage: "x"), ct);

        var intento = (await SqlFlota.FilasAsync(api, SqlIntentos, ct, ("i", item))).Should().ContainSingle().Subject;
        intento["estado"].Should().Be("ERROR");
        (await SqlFlota.FilasAsync(api, "SELECT total_a_pagar FROM impuestos.liquidacion_periodos WHERE item_id = @i", ct, ("i", item)))
            .Should().ContainSingle("un failed no toca las vigencias").Which["total_a_pagar"].Should().Be(771_700m);
    }

    [Fact]
    public async Task B2_partial_guarda_los_montos_y_el_aviso_del_pdf()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, item) = await SembrarEnviadoAsync(api, "c-1", ct);

        await R.AplicarAsync(api, empresa, item, R.Consulta("c-1", status: "partial",
            warnings: "[\"pdf_download_failed\",{\"code\":\"period_not_liquidable\",\"field\":null,\"period\":2024,\"message\":\"x\"}]"), ct);

        var intento = (await SqlFlota.FilasAsync(api, SqlIntentos, ct, ("i", item))).Should().ContainSingle().Subject;
        intento["parcial"].Should().Be(true);
        intento["resultado_status"].Should().Be("con_deuda");
        intento["total_a_pagar"].Should().Be(771_700m);
        var warnings = (string)intento["warnings"]!;
        warnings.Should().Contain("pdf_download_failed").And.Contain("period_not_liquidable").And.Contain("2024");
        warnings.Should().NotContain("\"message\"", "el texto del portal no se guarda");
        (await SqlFlota.FilasAsync(api, "SELECT intento_numero FROM impuestos.liquidacion_periodos WHERE item_id = @i", ct, ("i", item)))
            .Should().ContainSingle().Which["intento_numero"].Should().Be(1);
    }

    // ------------------------------------------------------------------ ayudas

    internal static string SqlBackfill()
    {
        var tipo = typeof(ImpuestosDb).Assembly.GetType("Flit.Impuestos.Api.Persistence.EjecucionesCompletas");
        return tipo?.GetField("SqlBackfill")?.GetValue(null) as string
            ?? throw new InvalidOperationException("Falta EjecucionesCompletas.SqlBackfill (M2).");
    }

    internal static async Task<HttpStatusCode> RelanzarAsync(ApiDePrueba api, Guid empresa, Guid lote, Guid item, CancellationToken ct)
    {
        var r = await api.Cliente(api.Token(empresa: empresa, permisos: Gestor))
            .PostAsync($"/api/v1/impuestos/liquidaciones/{lote}/items/{item}/relanzar", null, ct);
        return r.StatusCode;
    }

    /// <summary>Deja el ítem como si M09 lo hubiera enviado con <paramref name="consulta"/>.</summary>
    internal static async Task EnviarAsync(ApiDePrueba api, Guid empresa, Guid item, string consulta, CancellationToken ct)
    {
        await using var db = api.Contexto(empresa);
        await db.Set<LiquidacionItem>().Where(i => i.Id == item).ExecuteUpdateAsync(s => s
            .SetProperty(i => i.Estado, EstadoItem.Enviado).SetProperty(i => i.ConsultaApiId, consulta), ct);
    }

    /// <summary>Compañía lista y un lote MASIVA de un ítem en ERROR reintentable con 2 vigencias, un recibo y su total.</summary>
    internal static async Task<(Guid Empresa, Guid Lote, Guid Item)> SembrarConErrorAsync(ApiDePrueba api, CancellationToken ct)
    {
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        var (lote, items) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["ABC123", "ABC124"], ct, EstadoItem.Exitoso);
        await using var db = api.Contexto(empresa);
        await db.Set<LiquidacionItem>().Where(i => i.Id == items[0]).ExecuteUpdateAsync(s => s
            .SetProperty(i => i.Estado, EstadoItem.Error).SetProperty(i => i.ErrorClase, ClaseError.Reintentable)
            .SetProperty(i => i.ErrorCodigo, "timeout").SetProperty(i => i.TotalAPagar, 1234.5m).SetProperty(i => i.ResultadoStatus, "con_deuda"), ct);
        db.Add(new LiquidacionPeriodo { ItemId = items[0], TenantId = empresa, Periodo = "2024", TotalAPagar = 600m });
        db.Add(new LiquidacionPeriodo { ItemId = items[0], TenantId = empresa, Periodo = "2025", TotalAPagar = 634.5m });
        db.Add(new Recibo { ItemId = items[0], TenantId = empresa, FileIdApi = "f-1", Tipo = TipoRecibo.Consolidado, Periodos = ["2024", "2025"] });
        await db.SaveChangesAsync(ct);
        await db.Set<Liquidacion>().Where(l => l.Id == lote).ExecuteUpdateAsync(s => s.SetProperty(l => l.Estado, EstadoLote.CompletadoConNovedades)
            .SetProperty(l => l.TerminadaEn, DateTimeOffset.UtcNow), ct);
        return (empresa, lote, items[0]);
    }

    /// <summary>Compañía lista y un lote de un ítem ENVIADO con <paramref name="consulta"/>.</summary>
    internal static async Task<(Guid Empresa, Guid Item)> SembrarEnviadoAsync(ApiDePrueba api, string consulta, CancellationToken ct)
    {
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        var (_, items) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["ABC123", "ABC124"], ct, EstadoItem.Enviado);
        await EnviarAsync(api, empresa, items[0], consulta, ct);
        return (empresa, items[0]);
    }
}
