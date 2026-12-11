using System.Text.RegularExpressions;
using FluentAssertions;
using Flit.Impuestos.Api;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Impuestos.Tests.Api;

/// <summary>
/// HU #14959 (S2) — el contrato <c>contracts/openapi/impuestos.v1.yaml</c> es la 1.4.0 y documenta toda ruta que la API
/// mapea bajo <see cref="Program.Prefijo"/>. Una ruta mapeada que falta en el yaml hace fallar la prueba con su nombre.
/// </summary>
/// <example>
/// <code>
/// var rutas = ContratoOpenApiTests.RutasDelContrato();
/// rutas.Should().Contain("/api/v1/impuestos/liquidaciones/placas");
/// </code>
/// </example>
public sealed partial class ContratoOpenApiTests
{
    [Fact]
    public void El_contrato_es_la_1_4_0_con_las_rutas_de_flota()
    {
        var texto = File.ReadAllText(RutaContrato());
        texto.Should().Contain("version: \"1.4.0\"");
        var rutas = RutasDelContrato();
        rutas.Should().Contain([
            "/api/v1/impuestos/liquidaciones/placas",
            "/api/v1/impuestos/liquidaciones/placas/{}/ejecuciones",
            "/api/v1/impuestos/liquidaciones/placas/{}/liquidar",
            "/api/v1/impuestos/liquidaciones/reprocesos",
            "/api/v1/impuestos/liquidaciones/masiva/trabajos",
            "/api/v1/impuestos/liquidaciones/masiva/trabajos/{}",
            "/api/v1/impuestos/liquidaciones/{}/items/{}/runt",
        ]);
    }

    [Fact]
    public void El_contrato_publica_el_historial_de_pagos_de_una_obligacion_con_la_marca_de_anulado()
    {
        // HU #14959 (D21): GET /gerencial/obligaciones/{id}/pagos devuelve PagoObligacion[] y cada pago dice si está anulado.
        var lineas = File.ReadAllLines(RutaContrato());
        var ruta = Array.IndexOf(lineas, "  /api/v1/impuestos/gerencial/obligaciones/{obligacionId}/pagos:");
        ruta.Should().BeGreaterThan(0);
        var bloque = lineas.Skip(ruta + 1).TakeWhile(l => !l.StartsWith("  /", StringComparison.Ordinal)).ToList();
        bloque.Should().Contain("    get:").And.Contain(l => l.Contains("operationId: listarPagosObligacion", StringComparison.Ordinal));
        var esquema = Array.IndexOf(lineas, "    PagoObligacion:");
        var propiedades = lineas.Skip(esquema + 1).TakeWhile(l => l.Length == 0 || l.StartsWith("      ", StringComparison.Ordinal)).ToList();
        propiedades.Should().Contain(l => l.Contains("anulado: { type: boolean }", StringComparison.Ordinal));
        propiedades.Should().Contain(l => l.Contains("required:", StringComparison.Ordinal) && l.Contains("anulado", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("/api/v1/impuestos/gerencial/vigencias:")]
    [InlineData("/api/v1/impuestos/gerencial/resumen:")]
    public void Las_rutas_retiradas_en_F4_ya_no_estan_en_el_contrato(string ruta)
    {
        // HU #14959 (F3): /gerencial/kpis y el reporte flota-pagos las reemplazan; el plan las borra en F4.
        File.ReadAllLines(RutaContrato()).Should().NotContain("  " + ruta);
    }

    [Fact]
    public async Task Toda_ruta_mapeada_esta_en_el_contrato()
    {
        await using var api = await ApiDePrueba.SinBaseAsync();
        var mapeadas = api.App.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Select(e => "/" + e.RoutePattern.RawText!.TrimStart('/'))
            .Where(r => r.StartsWith(Program.Prefijo, StringComparison.Ordinal) && !r.Contains("{*", StringComparison.Ordinal))
            .Select(Normalizar)
            .Distinct()
            .ToList();
        var contrato = RutasDelContrato();

        var faltantes = mapeadas.Where(r => !contrato.Contains(r)).ToList();

        mapeadas.Should().NotBeEmpty();
        faltantes.Should().BeEmpty("toda ruta mapeada debe estar en impuestos.v1.yaml; faltan: {0}", string.Join(", ", faltantes));
    }

    /// <summary>Las rutas de <c>paths</c> del yaml, con cada parámetro como <c>{}</c>.</summary>
    public static HashSet<string> RutasDelContrato() =>
        File.ReadAllLines(RutaContrato())
            .Select(l => RutaYaml().Match(l))
            .Where(m => m.Success)
            .Select(m => Normalizar(m.Groups[1].Value))
            .ToHashSet(StringComparer.Ordinal);

    private static string Normalizar(string ruta) => Parametro().Replace(ruta.TrimEnd('/'), "{}");

    private static string RutaContrato()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "contracts", "openapi", "impuestos.v1.yaml")))
            dir = dir.Parent;
        dir.Should().NotBeNull("las pruebas corren dentro del repo");
        return Path.Combine(dir!.FullName, "contracts", "openapi", "impuestos.v1.yaml");
    }

    [GeneratedRegex("^  (/api/v1/impuestos[^:]*):\\s*$")]
    private static partial Regex RutaYaml();

    [GeneratedRegex("\\{[^}]+\\}")]
    private static partial Regex Parametro();
}
