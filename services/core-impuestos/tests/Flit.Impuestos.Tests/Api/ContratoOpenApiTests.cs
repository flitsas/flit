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

    [Theory]
    [InlineData("/api/v1/impuestos/gerencial/vigencias:")]
    [InlineData("/api/v1/impuestos/gerencial/resumen:")]
    public void Las_rutas_retiradas_estan_marcadas_deprecated(string ruta)
    {
        var lineas = File.ReadAllLines(RutaContrato());
        var inicio = Array.FindIndex(lineas, l => l == "  " + ruta);
        inicio.Should().BeGreaterThan(0, $"{ruta} sigue en el contrato");
        var fin = Array.FindIndex(lineas, inicio + 1, l => l.StartsWith("  /", StringComparison.Ordinal) || l == "components:");
        lineas[inicio..fin].Should().Contain(l => l.Trim() == "deprecated: true", $"{ruta} está retirada");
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
