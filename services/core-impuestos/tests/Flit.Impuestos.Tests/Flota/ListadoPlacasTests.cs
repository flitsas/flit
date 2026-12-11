using System.Net;
using System.Text.Json;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.Resultados;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using E = Flit.Impuestos.Tests.Flota.EjecucionesPlacaTests;
using R = Flit.Impuestos.Tests.Resultados.EntornoResultados;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 (C1) — <c>GET /liquidaciones/placas</c> en SQL: una fila por placa con su última ejecución (express y lote), origen
/// express, filtros, <c>pageSize</c> hasta 100 (400 PAGINACION_INVALIDA) y aislamiento entre compañías.
/// </summary>
/// <example>
/// <code>
/// var flota = await EntornoFlota.CrearAsync(api, ct, "AAA001", "AAA002");
/// using var json = await PlacasAsync(api, flota.Empresa, ct, "?origen=express");
/// </code>
/// </example>
public sealed class ListadoPlacasTests
{
    private static readonly string[] Lector = [Permisos.LiquidacionesVer];
    private static readonly DateTimeOffset Hoy = new(2026, 12, 10, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task C1_una_fila_por_placa_con_su_ultima_ejecucion()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var lote = Enumerable.Range(1, 18).Select(n => $"LOT{n:000}").ToArray();
        var flota = await EntornoFlota.CrearAsync(api, ct, lote);
        await E.SembrarAsync(api, flota.Empresa, "ABC123", ct, new E.Ejecucion(Hoy.AddDays(-2)), new E.Ejecucion(Hoy.AddDays(-1), Total: 10m));
        await E.SembrarAsync(api, flota.Empresa, "XYZ789", ct, new E.Ejecucion(Hoy.AddDays(-1)));

        using var json = await PlacasAsync(api, flota.Empresa, ct, "?pageSize=100");

        var filas = json.RootElement.GetProperty("items").EnumerateArray().ToList();
        json.RootElement.GetProperty("total").GetInt32().Should().Be(20);
        filas.Should().HaveCount(20);
        filas.Select(f => f.GetProperty("placa").GetString()).Should().OnlyHaveUniqueItems();
        var abc = filas.Single(f => f.GetProperty("placa").GetString() == "ABC123");
        abc.GetProperty("total").GetDecimal().Should().Be(10m, "trae la última ejecución, no la primera");
        abc.GetProperty("ejecuciones").GetInt32().Should().Be(2);
        abc.GetProperty("origenes").EnumerateArray().Select(o => o.GetString()).Should().Equal("EXPRESS");
        abc.GetProperty("ejecucionId").GetGuid().Should().NotBeEmpty();
        abc.GetProperty("itemId").GetGuid().Should().NotBeEmpty();
        abc.GetProperty("marca").GetString().Should().Be("EXITOSA");
        var deLote = filas.Single(f => f.GetProperty("placa").GetString() == "LOT001");
        deLote.GetProperty("origenes").EnumerateArray().Select(o => o.GetString()).Should().Equal("LOTE");
        deLote.GetProperty("liquidacionId").GetGuid().Should().Be(flota.LoteId);
    }

    [Fact]
    public async Task C1_origen_express_deja_solo_las_placas_con_ejecucion_express()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
        await E.SembrarAsync(api, flota.Empresa, "XYZ789", ct, new E.Ejecucion(Hoy.AddDays(-1)));

        using var json = await PlacasAsync(api, flota.Empresa, ct, "?origen=express");

        json.RootElement.GetProperty("items").EnumerateArray().Select(f => f.GetProperty("placa").GetString())
            .Should().Equal("XYZ789");
        json.RootElement.GetProperty("total").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task C1_una_placa_de_lote_y_express_es_una_fila_con_los_dos_origenes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "ABC123");
        await E.SembrarAsync(api, flota.Empresa, "ABC123", ct, new E.Ejecucion(DateTimeOffset.UtcNow.AddDays(30), Estado: EstadoItem.Error, Resultado: null, Total: null));

        using var json = await PlacasAsync(api, flota.Empresa, ct);

        var fila = json.RootElement.GetProperty("items").EnumerateArray().Single();
        fila.GetProperty("origenes").EnumerateArray().Select(o => o.GetString()).Should().BeEquivalentTo(["EXPRESS", "LOTE"]);
        fila.GetProperty("estado").GetString().Should().Be("ERROR", "la última ejecución es la express");
        fila.GetProperty("ejecuciones").GetInt32().Should().Be(3, "el ítem del lote va en su intento 2 y la express en el 1");
    }

    [Fact]
    public async Task C1_filtra_por_estado_y_prefijo_de_placa_y_ordena_por_placa()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await EntornoFlota.CrearAsync(api, ct, "KKK002", "KKK001", "MMM001");
        await E.SembrarAsync(api, flota.Empresa, "KKK003", ct, new E.Ejecucion(Hoy.AddDays(-1), Estado: EstadoItem.Error, Resultado: null));

        using var porPrefijo = await PlacasAsync(api, flota.Empresa, ct, "?placa=kkk&orden=placa");
        using var conError = await PlacasAsync(api, flota.Empresa, ct, "?estado=ERROR");

        porPrefijo.RootElement.GetProperty("items").EnumerateArray().Select(f => f.GetProperty("placa").GetString())
            .Should().Equal("KKK001", "KKK002", "KKK003");
        conError.RootElement.GetProperty("items").EnumerateArray().Select(f => f.GetProperty("placa").GetString())
            .Should().Equal("KKK003");
    }

    [Fact]
    public async Task C1_page_size_mayor_que_100_responde_400()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);

        using var r = await api.Cliente(api.Token(empresa: Guid.NewGuid(), permisos: Lector))
            .GetAsync("/api/v1/impuestos/liquidaciones/placas?pageSize=500", ct);

        r.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await r.Content.ReadAsStringAsync(ct)).Should().Contain("PAGINACION_INVALIDA");
    }

    [Fact]
    public async Task C1_no_trae_placas_de_otra_compania()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var propia = await EntornoFlota.CrearAsync(api, ct, "PRO001");
        var ajena = await EntornoFlota.CrearAsync(api, ct, "AJE001");
        await E.SembrarAsync(api, ajena.Empresa, "AJE002", ct, new E.Ejecucion(Hoy.AddDays(-1)));

        using var json = await PlacasAsync(api, propia.Empresa, ct, "?pageSize=100");

        json.RootElement.GetProperty("items").EnumerateArray().Select(f => f.GetProperty("placa").GetString())
            .Should().Equal("PRO001");
        await using var db = ajena.Contexto();
        (await db.Set<PlacaCompania>().CountAsync(ct)).Should().Be(2, "la ajena sí tiene sus placas");
    }

    internal static async Task<JsonDocument> PlacasAsync(ApiDePrueba api, Guid empresa, CancellationToken ct, string consulta = "")
    {
        using var r = await api.Cliente(api.Token(empresa: empresa, permisos: Lector))
            .GetAsync($"/api/v1/impuestos/liquidaciones/placas{consulta}", ct);
        var texto = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, texto);
        return JsonDocument.Parse(texto);
    }
}
