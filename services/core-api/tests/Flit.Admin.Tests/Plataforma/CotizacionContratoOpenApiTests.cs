using System.Text.RegularExpressions;
using Flit.Tramites.Application.UseCases.Cotizacion;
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

    [Fact]
    public void HU15316_Importacion_DeclaraDetalleYCodigosNuevos()
    {
        var preview = Path(Tarifas + "/imports/preview");
        foreach (var codigo in new[] { "hoja_organismo_incompleta", "tipo_flit_duplicado", "cobro_duplicado", "limite_cobros" })
            preview.Should().Contain(codigo);
        preview.Should().Contain("#/components/schemas/OtTariffImportDetail");
        Path(Tarifas + "/imports/{importId}").Should().Contain("importacion_no_encontrada")
            .And.Contain("#/components/schemas/OtTariffImportDetail").And.Contain("\"403\"");
        var detalle = Schema("OtTariffImportDetail");
        foreach (var campo in new[]
                 {
                     "taxFlag:", "controlCounts:", "unrecognizedTypes:", "unrecognizedTypesTruncated:", "manualChanges:",
                     "manualChangesTruncated:", "additionalCharges:", "warnings:",
                 })
            detalle.Should().Contain(campo);
        Schema("OtTariffImport").Should().Contain("sourceFormat:").And.Contain("additionalChargeCount:");
        Schema("OtTariffRow").Should().Contain("REVISAR");
    }

    [Fact]
    public void HU15316_CobrosAdicionales_DeclaranRutasYCodigos()
    {
        var lista = Path(Tarifas + "/additional-charges");
        var uno = Path(Tarifas + "/additional-charges/{chargeId}");
        foreach (var codigo in new[]
                 {
                     "anio_invalido", "concepto_obligatorio", "concepto_reservado", "aplica_invalido", "tipo_valor_invalido",
                     "valor_invalido", "clase_desconocida", "texto_demasiado_largo", "cobro_duplicado", "actor_requerido",
                 })
        {
            lista.Should().Contain(codigo);
            uno.Should().Contain(codigo);
        }

        lista.Should().Contain("limite_cobros").And.Contain("\"201\"").And.Contain("organismo_no_encontrado | anio_no_encontrado");
        uno.Should().Contain("cobro_no_encontrado").And.Contain("conflicto_concurrencia").And.Contain("\"204\"")
            .And.Contain("row_version_obligatorio");
        Schema("OtAdditionalCharge").Should().Contain("isNotice:").And.Contain("rowVersion:");
    }

    [Fact]
    public void HU15317_Filas_DeclaranRutasYCodigos()
    {
        var alta = Path(Tarifas + "/rows");
        var una = Path(Tarifas + "/rows/{rowId}");
        foreach (var codigo in new[]
                 {
                     "anio_invalido", "codigo_tramite_obligatorio", "codigo_tramite_desconocido", "clase_obligatoria", "clase_desconocida",
                     "tipo_flit_obligatorio", "tipo_flit_invalido", "texto_demasiado_largo", "concepto_invalido", "total_invalido",
                     "grano_duplicado", "tipo_flit_duplicado", "conflicto_concurrencia", "actor_requerido",
                 })
        {
            alta.Should().Contain(codigo);
            una.Should().Contain(codigo);
        }

        alta.Should().Contain("limite_filas").And.Contain("\"201\"").And.Contain("Location:").And.Contain("organismo_no_encontrado | anio_no_encontrado");
        una.Should().Contain("    put:").And.Contain("    patch:").And.Contain("    delete:").And.Contain("\"204\"")
            .And.Contain("fila_no_encontrada").And.Contain("row_version_obligatorio");
        Schema("UpdateOtTariffRowRequest").Should().Contain("rowVersion").And.Contain("CreateOtTariffRowRequest");
        Schema("CreateOtTariffRowRequest").Should().Contain("maximum: 999999999999").And.Contain("maxLength: 120");
        Schema("OtTariffRow").Should().Contain("origin:").And.Contain("isQuotable:").And.Contain("flitTypeRecognized:").And.Contain("updatedAt:");
        Schema("OtTariffYearRows").Should().Contain("transitOfficeName:").And.Contain("transitOfficeCode:");
    }

    [Fact]
    public void HU15317_OpcionesYLoteObsoleto_Declarados()
    {
        Path(Plataforma + "/ot-tariff-options").Should().Contain("#/components/schemas/OtTariffOptions").And.Contain("\"403\"");
        Schema("OtTariffOptions").Should().Contain("procedureCodes:").And.Contain("vehicleClasses:").And.Contain("flitTypes:")
            .And.Contain("SIN TIPO ACTIVO").And.Contain("VARIANTE");
        Path(Tarifas + "/imports/{importId}/confirm").Should().Contain("lote_obsoleto").And.Contain("importacion_reemplazada");
        Schema("OtTariffImport").Should().Contain("isStale:");
    }

    [Fact]
    public void HU15297_ServicioFlit_DeclaraCodigosYTopes()
    {
        var ruta = Path("/api/v1/admin/companies/{tenantId}/flit-service-tariffs/{year}");
        ruta.Should().Contain("\"404\": { description: compania_no_encontrada | anio_no_encontrado. }")
            .And.Contain("anio_invalido | compania_no_aplica").And.Contain("actor_requerido")
            .And.Contain("conflicto_concurrencia").And.Contain("#/components/schemas/MontosAnualesError");
        foreach (var codigo in new[]
                 {
                     "sin_cambios", "limite_elementos", "tipo_no_encontrado", "tipo_inactivo", "tipo_duplicado", "monto_invalido",
                 })
            ruta.Should().Contain(codigo);
        Schema("UpdateFlitServiceTariffsRequest").Should().Contain("maxItems: 200")
            .And.Contain("minimum: 0, maximum: 999999999999").And.Contain("required: [procedureTypeId, amountCop]");
        Schema("FlitServiceTariffYear").Should().Contain("companyName:").And.Contain("procedureTypeId:").And.Contain("rowVersion:")
            .And.Contain("updatedAt: { type: string, format: date-time, nullable: true");
        Schema("MontosAnualesError").Should().Contain("itemIndex:").And.Contain("required: [error]");
    }

    [Fact]
    public void HU15298_TramosYTarifasSoat_DeclaranCodigosYTopes()
    {
        var alta = Path(Plataforma + "/soat-displacement-bands");
        alta.Should().Contain("\"409\": { description: tramo_duplicado. }").And.Contain("actor_requerido");
        foreach (var codigo in new[] { "codigo_invalido", "nombre_obligatorio", "nombre_invalido", "rango_invalido", "tramo_traslapado" })
            alta.Should().Contain(codigo);
        var edicion = Path(Plataforma + "/soat-displacement-bands/{id}");
        foreach (var codigo in new[]
                 {
                     "tramo_no_encontrado", "conflicto_concurrencia", "nombre_obligatorio", "nombre_invalido", "rango_invalido",
                     "estado_obligatorio", "tramo_traslapado", "tramo_con_tarifas", "actor_requerido",
                 })
            edicion.Should().Contain(codigo);
        var tarifas = Path(Plataforma + "/soat-renewal-tariffs/{year}");
        foreach (var codigo in new[]
                 {
                     "anio_no_encontrado", "anio_invalido", "conflicto_concurrencia", "sin_cambios", "limite_elementos",
                     "clase_no_encontrada", "clase_inactiva", "tramo_no_encontrado", "tramo_inactivo", "celda_duplicada",
                     "monto_invalido", "actor_requerido",
                 })
            tarifas.Should().Contain(codigo);
        Schema("UpdateSoatTariffsRequest").Should().Contain("maxItems: 500").And.Contain("minimum: 1, maximum: 999999999999");
        Schema("CreateSoatBandRequest").Should().Contain("required: [code, name, minCc, maxCc]");
        Schema("UpdateSoatBandRequest").Should().Contain("required: [name, minCc, maxCc, isActive, rowVersion]");
        Schema("SoatBand").Should().Contain("hasTariffs:").And.Contain(FechaObligatoria);
        Schema("SoatTariffYear").Should().Contain("classes:").And.Contain("bands:").And.Contain("items:").And.Contain(FechaObligatoria);
    }

    [Fact]
    public void HU15304_15305_15306_CotizacionDelTramite_DeclaraCodigosYLaListaCerradaDeCampos()
    {
        var ruta = Path("/api/v1/tramites/instances/{id}/quote");
        foreach (var codigo in new[]
                 {
                     "tenant_requerido", "actor_requerido", "network_write_forbidden", "tramite_no_encontrado", "cotizacion_no_encontrada",
                     "cotizacion_solo_borrador", "conflicto_concurrencia", "cotizacion_en_curso", "cotizacion_no_aplica",
                     "vehiculo_no_consultable", "vehiculo_no_encontrado", "total_fuera_de_rango", "limite_cotizaciones",
                     "runt_no_disponible", "cotizacion_no_habilitada", "Retry-After", "no-store",
                 })
            ruta.Should().Contain(codigo);
        // ProblemDetails de «Ver por familia», en GET y en POST; cotizar admite no enviar cuerpo.
        Regex.Matches(ruta, "\"403\":").Should().HaveCount(2);
        Regex.Matches(ruta, "family_permission_denied").Should().HaveCount(2);
        Regex.Matches(ruta, "application/problem\\+json: \\{ schema: \\{ \\$ref: \"#/components/schemas/FamilyPermissionProblem\"").Should().HaveCount(2);
        Schema("FamilyPermissionProblem").Should().Contain("code: { type: string, enum: [family_permission_denied] }");
        ruta.Should().Contain("requestBody:\n        required: false").And.Contain("currentQuoteId que no es un uuid");
        Regex.Matches(ruta, "X-Tenant-Id que no es un uuid").Should().HaveCount(2);
        Schema("QuoteLimitError").Should().Contain("retryAfterSeconds:").And.Contain("required: [error, retryAfterSeconds]");

        Campos(typeof(QuoteDto), "Quote");
        Campos(typeof(QuoteClassDto), "QuoteClass");
        Campos(typeof(QuoteLineDto), "QuoteLine");
        Campos(typeof(QuoteMatrixDto), "QuoteMatrix");
        Campos(typeof(QuoteAdditionalChargeDto), "QuoteAdditionalCharge");
        Campos(typeof(QuoteFinesSourceDto), "QuoteFinesSource");
        Campos(typeof(QuoteFineDto), "QuoteFine");
        Campos(typeof(QuoteReconciliationDto), "QuoteReconciliation");

        static void Campos(Type dto, string esquema) =>
            Regex.Matches(Schema(esquema), "^        (\\w+):", RegexOptions.Multiline).Select(m => m.Groups[1].Value).Should()
                .BeEquivalentTo(dto.GetProperties().Select(p => System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(p.Name)), esquema);
    }

    [Fact]
    public void HU15310_Simulador_DeclaraCodigosYLaListaCerradaDeCampos()
    {
        var ruta = Path(Plataforma + "/quote-simulations");
        foreach (var codigo in new[]
                 {
                     "actor_requerido", "\"403\"", "simulacion_requiere_placa", "placa_invalida", "tipo_no_encontrado", "tipo_inactivo",
                     "compania_no_encontrada", "compania_no_aplica", "documento_invalido", "vendedor_no_aplica", "vendedor_inconsistente",
                     "monto_invalido", "cotizacion_en_curso", "limite_cotizaciones", "documento_propietario_requerido", "vehiculo_no_encontrado",
                     "total_fuera_de_rango", "runt_no_disponible", "cotizacion_no_habilitada", "Retry-After", "no-store",
                     "#/components/schemas/QuoteSimulationError", "#/components/schemas/QuoteLimitError",
                 })
            ruta.Should().Contain(codigo);
        Regex.Match(ruta, "\"400\":[^\\n]*(\\n {10,}[^\\n]*)*").Value.Should()
            .Contain("un número que no se puede representar").And.Contain("no un código").And.Contain("#/components/schemas/QuoteError");
        Schema("QuoteSimulationError").Should().Contain("field: { type: string, enum: [buyerDocument, sellerDocument]");
        Schema("SimulateQuoteRequest").Should().Contain("required: [plate, procedureTypeId, companyTenantId]").And.Contain("maximum: 999999999999");
        Schema("QuoteFinesSource").Should().Contain("enum: [answered, failed, not_applicable, not_requested]");

        CamposDe("QuoteSimulation").Should().BeEquivalentTo(Propiedades(typeof(QuoteSimulationDto)));
        CamposDe("QuoteSimulationRef").Should().BeEquivalentTo(Propiedades(typeof(QuoteSimulationRefDto)));
        CamposDe("SimulateQuoteRequest").Should().BeEquivalentTo(Propiedades(typeof(SimularCotizacionRequest)).Where(p => p != "vin"), "el VIN no se ofrece");
        CamposDe("SimulateQuoteDocument").Should().BeEquivalentTo(Propiedades(typeof(SimulacionDocumentoRequest)));

        static IEnumerable<string> CamposDe(string esquema) =>
            Regex.Matches(Schema(esquema), "^        (\\w+):", RegexOptions.Multiline).Select(m => m.Groups[1].Value);

        static IEnumerable<string> Propiedades(Type dto) =>
            dto.GetProperties().Select(p => System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(p.Name));
    }

    private const string FechaObligatoria = "updatedAt: { type: string, format: date-time, description:";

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
