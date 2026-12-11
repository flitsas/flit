using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.Ejecucion;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using M = Flit.Impuestos.Tests.Liquidaciones.EntornoMasiva;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 (B5, D12, D10.1; y el escenario manual de B4) — «Liquidar ahora» / «Verificar pago»
/// (<c>POST /liquidaciones/placas/{placa}/liquidar</c>, 202) crea una ejecución LIQUIDAR_AHORA sin regla del mismo día y deja
/// intacta la anterior; el reproceso unificado (<c>POST /liquidaciones/reprocesos</c> con <c>{placas}</c>) relanza lo relanzable
/// (REPROCESO) y liquida de nuevo lo demás (LIQUIDAR_AHORA), rechaza lo que está en curso y topa en 5000 placas.
/// </summary>
/// <example>
/// <code>
/// var r = await cliente.PostAsync("/api/v1/impuestos/liquidaciones/placas/ABC123/liquidar", null, ct); // 202
/// </code>
/// </example>
public sealed class LiquidarAhoraTests
{
    private static readonly string[] Gestor = [Permisos.LiquidacionesVer, Permisos.LiquidacionesCrear];
    private const string Placas = "/api/v1/impuestos/liquidaciones/placas";
    private const string Reprocesos = "/api/v1/impuestos/liquidaciones/reprocesos";
    private static readonly string[] Mezcla = ["EXI001", "ERR001", "err-002", "CUR001", "NOE999", "#"];

    [Fact]
    public async Task Liquidar_ahora_una_placa_exitosa_abre_una_ejecucion_nueva_y_deja_intacta_la_anterior()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, anterior) = await SembrarAsync(api, ct, ("ABC123", EstadoItem.Exitoso, null));

        using var r = await api.Cliente(api.Token(empresa: empresa, permisos: Gestor)).PostAsync($"{Placas}/ABC123/liquidar", null, ct);

        var texto = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.Accepted, texto);
        using var json = JsonDocument.Parse(texto);
        json.RootElement.GetProperty("placa").GetString().Should().Be("ABC123");
        var nuevo = json.RootElement.GetProperty("itemId").GetGuid();
        nuevo.Should().NotBe(anterior["ABC123"]);
        var intentos = await SqlFlota.FilasAsync(api,
            "SELECT t.disparo, t.abierto, i.estado FROM impuestos.liquidacion_item_intentos t JOIN impuestos.liquidacion_items i ON i.id = t.item_id WHERE t.item_id = @i",
            ct, ("i", nuevo));
        intentos.Should().ContainSingle().Which["disparo"].Should().Be("LIQUIDAR_AHORA");
        (await EntornoEjecucion.ItemAsync(api, empresa, anterior["ABC123"], ct)).Estado.Should().Be(EstadoItem.Exitoso, "la anterior sigue intacta");
    }

    [Fact]
    public async Task Liquidar_ahora_no_aplica_la_regla_del_mismo_dia_aunque_haya_una_en_curso()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, _) = await SembrarAsync(api, ct, ("ABC123", EstadoItem.ConsultandoRunt, null));

        using var r = await api.Cliente(api.Token(empresa: empresa, permisos: Gestor)).PostAsync($"{Placas}/ABC123/liquidar", null, ct);

        r.StatusCode.Should().Be(HttpStatusCode.Accepted, await r.Content.ReadAsStringAsync(ct));
        using var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        (await EntornoEjecucion.ItemAsync(api, empresa, json.RootElement.GetProperty("itemId").GetGuid(), ct)).Estado
            .Should().NotBe(EstadoItem.Omitida, "la manual nunca se omite (B4)");
    }

    [Fact]
    public async Task Liquidar_ahora_una_placa_que_no_es_de_la_compania_responde_404()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (_, _) = await SembrarAsync(api, ct, ("ABC123", EstadoItem.Exitoso, null));
        var otra = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, otra, ct);

        using var r = await api.Cliente(api.Token(empresa: otra, permisos: Gestor)).PostAsync($"{Placas}/ABC123/liquidar", null, ct);

        r.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await r.Content.ReadAsStringAsync(ct)).Should().Contain("PLACA_NO_ENCONTRADA");
    }

    [Fact]
    public async Task Reproceso_masivo_con_exitosas_fallidas_en_curso_y_ajenas()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, items) = await SembrarAsync(api, ct,
            ("EXI001", EstadoItem.Exitoso, null),
            ("ERR001", EstadoItem.Error, ClaseError.Reintentable),
            ("ERR002", EstadoItem.Error, ClaseError.Reintentable),
            ("CUR001", EstadoItem.Enviado, null));

        using var r = await api.Cliente(api.Token(empresa: empresa, permisos: Gestor))
            .PostAsJsonAsync(Reprocesos, new { placas = Mezcla }, ct);

        var texto = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, texto);
        using var json = JsonDocument.Parse(texto);
        json.RootElement.GetProperty("aceptadas").GetInt32().Should().Be(3, "1 exitosa y 2 con error");
        var rechazadas = json.RootElement.GetProperty("rechazadas").EnumerateArray()
            .ToDictionary(x => x.GetProperty("placa").GetString()!, x => x.GetProperty("motivo").GetString());
        rechazadas.Should().HaveCount(3);
        rechazadas["CUR001"].Should().Be("EN_CURSO");
        rechazadas["NOE999"].Should().Be("PLACA_NO_ENCONTRADA");
        rechazadas["#"].Should().Be("PLACA_INVALIDA");

        (await EntornoEjecucion.ItemAsync(api, empresa, items["ERR001"], ct)).NumeroIntento.Should().Be(2, "lo relanzable se relanza");
        var disparos = await SqlFlota.FilasAsync(api,
            "SELECT i.placa, t.disparo FROM impuestos.liquidacion_item_intentos t JOIN impuestos.liquidacion_items i ON i.id = t.item_id WHERE t.tenant_id = @t AND t.abierto",
            ct, ("t", empresa));
        disparos.Where(f => (string)f["placa"]! == "ERR002").Select(f => f["disparo"]).Should().Equal("REPROCESO");
        disparos.Where(f => (string)f["placa"]! == "EXI001").Select(f => f["disparo"]).Should().Contain("LIQUIDAR_AHORA");
    }

    [Fact]
    public async Task Reproceso_de_mas_de_5000_placas_responde_400_REPROCESO_TOPE()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await M.ConApiAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        var placas = Enumerable.Range(0, 5001).Select(n => $"P{n:D5}").ToArray();

        using var r = await api.Cliente(api.Token(empresa: empresa, permisos: Gestor)).PostAsJsonAsync(Reprocesos, new { placas }, ct);

        r.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await r.Content.ReadAsStringAsync(ct)).Should().Contain("REPROCESO_TOPE").And.Contain("Puedes reprocesar hasta 5.000 placas por vez.");
    }

    /// <summary>Compañía lista y un lote MASIVA terminado con una placa de la flota por estado pedido.</summary>
    private static async Task<(Guid Empresa, Dictionary<string, Guid> Items)> SembrarAsync(
        ApiDePrueba api, CancellationToken ct, params (string Placa, EstadoItem Estado, ClaseError? Clase)[] placas)
    {
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        var (lote, items) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, [.. placas.Select(p => p.Placa)], ct, EstadoItem.Exitoso);
        await using var db = api.Contexto(empresa);
        var porPlaca = new Dictionary<string, Guid>(StringComparer.Ordinal);
        for (var n = 0; n < placas.Length; n++)
        {
            var (placa, estado, clase) = placas[n];
            var flota = new PlacaCompania { TenantId = empresa, Placa = placa, CreadaEn = DateTimeOffset.UtcNow };
            db.Add(flota);
            await db.SaveChangesAsync(ct);
            var id = items[n];
            await db.Set<LiquidacionItem>().Where(i => i.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(i => i.Estado, estado).SetProperty(i => i.ErrorClase, clase)
                .SetProperty(i => i.ErrorCodigo, clase == null ? null : "timeout").SetProperty(i => i.PlacaCompaniaId, flota.Id), ct);
            porPlaca[placa] = id;
        }

        await db.Set<Liquidacion>().Where(l => l.Id == lote).ExecuteUpdateAsync(s => s.SetProperty(l => l.Estado, EstadoLote.CompletadoConNovedades)
            .SetProperty(l => l.TerminadaEn, DateTimeOffset.UtcNow), ct);
        return (empresa, porPlaca);
    }
}
