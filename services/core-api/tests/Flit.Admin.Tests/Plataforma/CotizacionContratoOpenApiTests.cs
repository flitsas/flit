using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// Épica #15203 — <c>contracts/openapi/core-api.v1.yaml</c> declara los códigos que devuelven las
/// rutas del tarifario de compañía (CR-12 de la revisión y contrato de clases y mapeos).
/// </summary>
public sealed class CotizacionContratoOpenApiTests
{
    private const string Plataforma = "/api/v1/admin/plataforma";
    private const string Tarifas = "/api/v1/admin/transit-offices/{id}/tariffs/{year}";

    [Theory]
    [InlineData(Plataforma + "/runt-vehicle-class-maps", "clase_no_encontrada")]
    [InlineData("/api/v1/admin/transit-offices/{id}/vehicle-class-maps", "organismo_no_encontrado | clase_no_encontrada")]
    public void HU15289_LosMapeos_DeclaranSusCodigos(string ruta, string noEncontrados)
    {
        var bloque = Path(ruta);
        bloque.Should().Contain($"\"404\": {{ description: {noEncontrados} | mapa_no_encontrado. }}");
        bloque.Should().Contain("\"409\": { description: mapa_duplicado. }");
        bloque.Should().Contain("estado_obligatorio").And.Contain("clase_inactiva").And.Contain("actor_requerido")
            .And.Contain("limite_mapeos").And.Contain("maxItems: 500");
    }

    [Fact]
    public void HU15289_IsActiveEnElAlta_YClaseOpcionalEnLosMapeos()
    {
        Schema("CreateVehicleTariffClassRequest").Should().Contain("isActive:").And.Contain("required: [code, name]");
        Schema("RuntVehicleClassMapRequest").Should().Contain("required: [runtClass]");
        Schema("TransitOfficeVehicleClassMapRequest").Should().Contain("required: [otClass]");
        Path(Plataforma + "/vehicle-tariff-classes").Should().Contain("actor_requerido");
        Path(Plataforma + "/vehicle-tariff-classes/{id}").Should().Contain("actor_requerido");
    }

    [Fact]
    public void HU15292_AnioYMarca_DeclaranConflictoYActor()
    {
        Path(Plataforma + "/company-tariff-years").Should().Contain("actor_requerido");
        Path(Tarifas + "/settings").Should().Contain("actor_requerido")
            .And.Contain("\"409\": { description: conflicto_concurrencia");
    }

    [Fact]
    public void HU15293_Importacion_DeclaraTodosSusCodigosYElConteoDeControl()
    {
        var preview = Path(Tarifas + "/imports/preview");
        foreach (var codigo in new[]
                 {
                     "archivo_requerido", "archivo_invalido", "codigo_ot_no_coincide", "anio_no_coincide", "anio_invalido",
                     "codigo_tramite_desconocido", "clase_desconocida", "grano_duplicado", "celda_invalida",
                     "limite_filas", "archivo_sin_filas", "conflicto_concurrencia", "actor_requerido",
                 })
            preview.Should().Contain(codigo);
        preview.Should().Contain("#/components/schemas/OtTariffImportError");

        var confirm = Path(Tarifas + "/imports/{importId}/confirm");
        confirm.Should().Contain("importacion_no_pendiente | archivo_sin_filas | anio_invalido")
            .And.Contain("actor_requerido").And.NotContain("archivo_invalido");
        Schema("OtTariffImport").Should().Contain("controlNoOkCount:");
        Schema("OtTariffImportError").Should().Contain("maxItems: 50").And.Contain("formula_sin_valor");
    }

    [Fact]
    public void HU15294_Patch_DeclaraMaximoYActor()
    {
        Path(Tarifas + "/rows/{rowId}").Should().Contain("actor_requerido");
        Schema("PatchOtTariffRowTotalRequest").Should().Contain("maximum: 999999999999");
    }

    [Fact]
    public void HU15289_TextosInvalidos_TienenCodigoPropio()
    {
        Path(Plataforma + "/vehicle-tariff-classes").Should().Contain("nombre_invalido");
        Path(Plataforma + "/vehicle-tariff-classes/{id}").Should().Contain("nombre_invalido");
        Path(Plataforma + "/runt-vehicle-class-maps").Should().Contain("clase_runt_invalida");
        Path("/api/v1/admin/transit-offices/{id}/vehicle-class-maps").Should().Contain("clase_ot_invalida");
    }

    private static readonly Lazy<string> Yaml = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(System.IO.Path.Combine(dir.FullName, "contracts", "openapi", "core-api.v1.yaml")))
            dir = dir.Parent;
        return File.ReadAllText(System.IO.Path.Combine(dir!.FullName, "contracts", "openapi", "core-api.v1.yaml"))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
    });

    private static string Path(string ruta) => Bloque("^  " + Regex.Escape(ruta) + ":\\n((?:(?:    .*)?\\n)+)", ruta);

    private static string Schema(string nombre) => Bloque("^    " + nombre + ":\\n((?:(?:      .*)?\\n)+)", nombre);

    private static string Bloque(string patron, string nombre)
    {
        var m = Regex.Match(Yaml.Value, patron, RegexOptions.Multiline);
        m.Success.Should().BeTrue($"{nombre} debe existir en core-api.v1.yaml");
        return m.Groups[1].Value;
    }
}
