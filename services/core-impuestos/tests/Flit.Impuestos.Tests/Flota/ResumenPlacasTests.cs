using System.Net;
using System.Text.Json;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.Resultados;
using FluentAssertions;
using Xunit;
using L = Flit.Impuestos.Tests.Flota.ListadoPlacasTests;
using R = Flit.Impuestos.Tests.Resultados.EntornoResultados;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 (ajustes Kyverum C) — <c>GET /liquidaciones/placas/resumen</c>: indicadores por situación con las mismas definiciones
/// del filtro <c>situacion</c> del listado (conDeuda incluye las coactivo con deuda; sinInformacion agrupa SIN_COBERTURA y
/// EN_CURSO), total y placas sin valor, y placas por departamento sin NO_APLICA. <c>origen</c> afecta a todo; <c>departamento</c>
/// solo a las cifras.
/// </summary>
/// <example>
/// <code>
/// using var json = await ResumenAsync(api, empresa, ct, "?origen=express");
/// json.RootElement.GetProperty("conDeuda").GetProperty("placas").GetInt32();
/// </code>
/// </example>
public sealed class ResumenPlacasTests
{
    private static readonly string[] Lector = [Permisos.LiquidacionesVer];
    private static readonly DateTimeOffset Hoy = new(2026, 12, 10, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Resumen_cuenta_cada_situacion_con_total_sin_valor_y_departamentos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await L.EscenarioSituacionesAsync(api, ct);

        using var json = await ResumenAsync(api, flota.Empresa, ct);

        var r = json.RootElement;
        var conDeuda = r.GetProperty("conDeuda");
        conDeuda.GetProperty("placas").GetInt32().Should().Be(4, "DEU001, DEU002, LOT001 y COA001 (coactivo con deuda)");
        conDeuda.GetProperty("total").GetDecimal().Should().Be(884_600m, "500 + 884.000 + 100; DEU002 no trae valor");
        conDeuda.GetProperty("sinValor").GetInt32().Should().Be(1);
        r.GetProperty("coactivo").GetProperty("placas").GetInt32().Should().Be(1);
        r.GetProperty("alDia").GetProperty("placas").GetInt32().Should().Be(1);
        r.GetProperty("sinObligacion").GetProperty("placas").GetInt32().Should().Be(1);
        r.GetProperty("sinInformacion").GetProperty("placas").GetInt32().Should().Be(3, "SIN_INFORMACION + SIN_COBERTURA + EN_CURSO");
        r.GetProperty("noAplica").GetProperty("placas").GetInt32().Should().Be(1);
        var departamentos = r.GetProperty("departamentos").EnumerateArray().ToList();
        departamentos.Select(d => d.GetProperty("codigo").GetString()).Should().Equal("05", "25");
        departamentos[0].GetProperty("placas").GetInt32().Should().Be(7, "sin NO_APLICA ni placas sin departamento");
        departamentos[0].GetProperty("nombre").GetString().Should().Be("DEPARTAMENTO 05");
        departamentos[1].GetProperty("placas").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Resumen_filtra_por_origen_y_departamento_sin_tocar_la_lista_de_departamentos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await L.EscenarioSituacionesAsync(api, ct);

        using var express = await ResumenAsync(api, flota.Empresa, ct, "?origen=express");
        using var cundinamarca = await ResumenAsync(api, flota.Empresa, ct, "?departamento=25");

        express.RootElement.GetProperty("conDeuda").GetProperty("placas").GetInt32().Should().Be(3, "LOT001 es solo de lote");
        express.RootElement.GetProperty("conDeuda").GetProperty("total").GetDecimal().Should().Be(600m);
        var c = cundinamarca.RootElement;
        c.GetProperty("sinInformacion").GetProperty("placas").GetInt32().Should().Be(1);
        c.GetProperty("conDeuda").GetProperty("placas").GetInt32().Should().Be(0);
        c.GetProperty("conDeuda").GetProperty("total").GetDecimal().Should().Be(0m);
        c.GetProperty("noAplica").GetProperty("placas").GetInt32().Should().Be(0);
        c.GetProperty("departamentos").EnumerateArray().Select(d => d.GetProperty("codigo").GetString()).Should().Equal("05", "25");
    }

    [Fact]
    public async Task Resumen_no_suma_placas_ni_obligaciones_de_otra_compania()
    {
        // Revisión M-6: otra compañía con las mismas placas, deuda y obligaciones coactivas no cambia las cifras propias.
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await L.EscenarioSituacionesAsync(api, ct);
        var ajena = await L.AjenaConCoactivoAsync(api, ct);

        using var json = await ResumenAsync(api, flota.Empresa, ct);
        using var deLaAjena = await ResumenAsync(api, ajena.Empresa, ct);

        var r = json.RootElement;
        r.GetProperty("conDeuda").GetProperty("placas").GetInt32().Should().Be(4);
        r.GetProperty("conDeuda").GetProperty("total").GetDecimal().Should().Be(884_600m);
        r.GetProperty("coactivo").GetProperty("placas").GetInt32().Should().Be(1, "solo COA001 de la propia");
        r.GetProperty("alDia").GetProperty("placas").GetInt32().Should().Be(1);
        r.GetProperty("sinInformacion").GetProperty("placas").GetInt32().Should().Be(3);
        r.GetProperty("noAplica").GetProperty("placas").GetInt32().Should().Be(1);
        var departamentos = r.GetProperty("departamentos").EnumerateArray().ToList();
        departamentos.Select(d => d.GetProperty("placas").GetInt32()).Should().Equal(7, 1);
        deLaAjena.RootElement.GetProperty("coactivo").GetProperty("placas").GetInt32().Should().Be(3, "la ajena sí ve las suyas");
    }

    [Fact]
    public async Task Resumen_cuenta_coactivo_por_procesos_fiscales_y_la_no_liquidable_sin_procesos_como_con_deuda_sin_valor()
    {
        // Contrato del webhook §4.2.1: las mismas definiciones del listado. PNL001 y PNL002 (NO_LIQUIDABLE sin procesos) suman en
        // conDeuda (PNL001 también en sinValor), no en coactivo; PFA001 (ABIERTA con procesos) y PFN001 (NO_LIQUIDABLE con procesos) son coactivo y, con deuda, conDeuda.
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await L.EscenarioProcesosFiscalesAsync(api, ct);

        using var json = await ResumenAsync(api, flota.Empresa, ct);

        var r = json.RootElement;
        r.GetProperty("coactivo").GetProperty("placas").GetInt32().Should().Be(2, "PFA001 y PFN001");
        r.GetProperty("conDeuda").GetProperty("placas").GetInt32().Should().Be(5, "LOT001, PNL001, PNL002, PFA001 y PFN001");
        r.GetProperty("conDeuda").GetProperty("total").GetDecimal().Should().Be(884_350m, "884.000 de LOT001 + 50 de PNL002 + 300 de PFA001");
        r.GetProperty("conDeuda").GetProperty("sinValor").GetInt32().Should().Be(2, "PNL001 y PFN001");
        r.GetProperty("alDia").GetProperty("placas").GetInt32().Should().Be(1, "PFC001: su obligación con procesos ya está cerrada");
    }

    [Theory]
    [InlineData("?departamento=5")]
    [InlineData("?origen=lote")]
    public async Task Resumen_con_filtro_invalido_responde_400(string consulta)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);

        using var r = await api.Cliente(api.Token(empresa: Guid.NewGuid(), permisos: Lector))
            .GetAsync($"/api/v1/impuestos/liquidaciones/placas/resumen{consulta}", ct);

        r.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await r.Content.ReadAsStringAsync(ct)).Should().Contain("FILTRO_INVALIDO");
    }

    internal static async Task<JsonDocument> ResumenAsync(ApiDePrueba api, Guid empresa, CancellationToken ct, string consulta = "")
    {
        using var r = await api.Cliente(api.Token(empresa: empresa, permisos: Lector))
            .GetAsync($"/api/v1/impuestos/liquidaciones/placas/resumen{consulta}", ct);
        var texto = await r.Content.ReadAsStringAsync(ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, texto);
        return JsonDocument.Parse(texto);
    }
}
