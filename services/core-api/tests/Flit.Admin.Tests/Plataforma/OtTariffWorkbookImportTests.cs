using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DocumentFormat.OpenXml.Spreadsheet;
using Flit.Admin.Domain.Plataforma.OtTariff;
using Flit.Admin.Tests.Companies;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Libro = Flit.Admin.Tests.Plataforma.OtTariffXlsxBuilder;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// HU #15316 — previsualizar y confirmar el Excel de varias hojas: cobros adicionales, marca de impuesto,
/// avisos y registros hechos a mano. Año reservado: 2083. Uso de ejemplo: POST <c>/imports/preview</c>
/// devuelve <c>OtTariffImportDetail</c>; GET <c>/imports/{importId}</c>, el mismo cuerpo.
/// </summary>
public sealed class OtTariffWorkbookImportTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const short Anio = 2083;

    private readonly WebApplicationFactory<Program> _factory;

    public OtTariffWorkbookImportTests(WebApplicationFactory<Program> factory) => _factory = factory;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient SuperAdmin(Guid? usuario = null) => CotizacionTestSupport.Cliente(
        _factory,
        usuario is { } id ? TestTokenFactory.CreateSuperAdminToken(id) : TestTokenFactory.CreateToken("SuperAdmin"));

    private Task<OrganismoDePrueba> OrganismoAsync() => OrganismoDePrueba.CrearAsync(_factory, Anio, Ct);

    private static byte[] UnaHoja(OrganismoDePrueba ot, params Cell[][] filas) => Libro.Libro(ot.Titulo, filas);

    private static byte[] VariasHojas(OrganismoDePrueba ot, string marca, Cell[][] filas, params Cell?[][] cobros) =>
        Libro.VariasHojas(Organismo(ot, marca), Libro.HojaTarifas(filas), Libro.HojaCobros(cobros));

    private static Libro.Hoja Organismo(OrganismoDePrueba ot, string marca) =>
        Libro.HojaOrganismo(
            Libro.Texto(ot.Codigo),
            Libro.Numero(ot.Anio.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            Libro.Texto(marca));

    private static Cell[] Traspaso(string total = "179000") =>
        Libro.Fila(("A", Libro.Texto("TRASPASO")), ("F", Libro.Texto("TRASPASO_STANDARD")), ("Q", Libro.Numero(total)));

    private static Cell?[] CobroFijo(string concepto, string valor, string clase = "TODAS") =>
        Libro.Cobro(concepto, "SI", "Traspasos", clase, "FIJO", Libro.Numero(valor));

    private static Dictionary<string, int> Avisos(JsonElement detalle) =>
        detalle.GetProperty("warnings").EnumerateArray()
            .ToDictionary(w => w.GetProperty("code").GetString()!, w => w.GetProperty("count").GetInt32());

    private static string?[] Textos(JsonElement lista) => lista.EnumerateArray().Select(x => x.GetString()).ToArray();

    // ── AC1 ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC1_ElPreviewInformaElFormato_YLasMismasFilasDanElMismoResultado()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();

        var una = await ot.PrevisualizarAsync(client, UnaHoja(ot, Libro.Fila(), Traspaso()), Ct);
        una.GetProperty("sourceFormat").GetString().Should().Be("single_sheet");
        una.GetProperty("additionalChargeCount").ValueKind.Should().Be(JsonValueKind.Null);
        una.GetProperty("additionalCharges").ValueKind.Should().Be(JsonValueKind.Null);
        una.GetProperty("taxFlag").GetProperty("fileValue").ValueKind.Should().Be(JsonValueKind.Null);
        una.GetProperty("taxFlag").GetProperty("willChange").GetBoolean().Should().BeFalse();

        var varias = await ot.PrevisualizarAsync(client, VariasHojas(ot, "SI", [Libro.Fila(), Traspaso()]), Ct);
        varias.GetProperty("sourceFormat").GetString().Should().Be("workbook");
        varias.GetProperty("sourceTitle").GetString().Should().Be(ot.Titulo);
        foreach (var campo in new[] { "rowCount", "insertedCount", "updatedCount", "retiredCount", "controlNoOkCount" })
            varias.GetProperty(campo).GetInt32().Should().Be(una.GetProperty(campo).GetInt32(), campo);

        const string filas =
            "SELECT string_agg((to_jsonb(r) - 'id' - 'import_id' - 'created_at')::text, ';' ORDER BY template_procedure_code) "
            + "FROM admin.transit_office_tariff_rows r WHERE import_id = @p0";
        (await ot.EscalarAsync<string>(filas, Ct, varias.GetProperty("importId").GetGuid()))
            .Should().Be(await ot.EscalarAsync<string>(filas, Ct, una.GetProperty("importId").GetGuid())).And.NotBeNull();
    }

    [Fact]
    public async Task AC1_CodigoOAnioDistintos_YOrganismoIncompleto_SeRechazan_SinTocarLoVigente()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.CargarAsync(client, VariasHojas(ot, "SI", [Libro.Fila()], CobroFijo("Papelería", "1000")), Ct);
        var antes = await ot.VigenteAsync(Ct);

        (Cell? Codigo, Cell? Anio, string Error)[] casos =
        [
            (Libro.Texto("OTRO"), Libro.Numero("2083"), "codigo_ot_no_coincide"),
            (Libro.Texto(ot.Codigo), Libro.Numero("2084"), "anio_no_coincide"),
            (null, Libro.Numero("2083"), "hoja_organismo_incompleta"),
        ];
        foreach (var (codigo, anio, error) in casos)
        {
            var xlsx = Libro.VariasHojas(
                Libro.HojaOrganismo(codigo, anio, Libro.Texto("NO")), Libro.HojaTarifas(Traspaso()), Libro.HojaCobros());
            await CotizacionTestSupport.EsperarErrorAsync(
                await ot.SubirAsync(client, xlsx, Ct), HttpStatusCode.UnprocessableEntity, error, Ct);
        }

        (await ot.VigenteAsync(Ct)).Should().Be(antes);
        (await ot.ContarAsync("transit_office_tariff_imports", "status = 'rejected' AND source_format = 'workbook'", Ct))
            .Should().Be(3);
    }

    // ── AC2 ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC2_ConfirmarGuardaLosCobros_SinRetencionNiOtrosServicios_YElTotalNoCambia()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var xlsx = Libro.VariasHojas(
            Organismo(ot, "SI"),
            Libro.HojaTarifas(Libro.Fila(("J", Libro.Texto("")))),
            Libro.HojaCobros(
                Libro.Cobro("Retención en la fuente", "SI", "Traspaso", "TODAS", "PORCENTAJE DEL AVALÚO", Libro.Numero("0.01")),
                Libro.Cobro("Derechos municipales", "SI", "Sin especificar", "CARRO", "FIJO", Libro.Numero("58600"), "Aparte"),
                Libro.Cobro("Derechos de facturación", "SI", "", "TODAS", "FIJO", null),
                Libro.Cobro("Señalización", "SI", "Traspaso", "TODAS", "PORCENTAJE DEL AVALÚO", Libro.Numero("0.015")),
                Libro.Cobro("Papelería", "NO APLICA", "", "TODAS", "FIJO", Libro.Numero("0"))),
            Libro.HojaOtrosServicios(Libro.Fila(), Libro.Fila()));

        var preview = await ot.PrevisualizarAsync(client, xlsx, Ct);
        preview.GetProperty("additionalChargeCount").GetInt32().Should().Be(4);
        Avisos(preview).Should().BeEquivalentTo(new Dictionary<string, int>
        {
            ["CONCEPTO_VACIO"] = 1,
            ["OTROS_SERVICIOS_OMITIDOS"] = 2,
            ["RETENCION_OMITIDA"] = 1,
            ["COBRO_SIN_VALOR"] = 1,
        });
        var delArchivo = preview.GetProperty("additionalCharges").EnumerateArray().ToList();
        delArchivo.Should().HaveCount(4);
        delArchivo.Should().OnlyContain(c => !c.GetProperty("concept").GetString()!.StartsWith("Retenc"));
        (await ot.CobrosVigentesAsync(client, Ct)).Should().BeEmpty("el preview no publica");

        await ot.ConfirmarAsync(client, preview, Ct);
        var cobros = (await ot.CobrosVigentesAsync(client, Ct)).ToDictionary(c => c.GetProperty("concept").GetString()!);
        cobros.Should().HaveCount(4);
        var municipales = cobros["Derechos municipales"];
        municipales.GetProperty("amountCop").GetInt64().Should().Be(58_600);
        municipales.GetProperty("vehicleClassCode").GetString().Should().Be("CARRO");
        municipales.GetProperty("proceduresText").GetString().Should().Be("Sin especificar");
        municipales.GetProperty("observation").GetString().Should().Be("Aparte");
        municipales.GetProperty("origin").GetString().Should().Be("import");
        municipales.GetProperty("isNotice").GetBoolean().Should().BeTrue();
        cobros["Derechos de facturación"].GetProperty("amountCop").ValueKind.Should().Be(JsonValueKind.Null, "sin valor, no cero");
        cobros["Señalización"].GetProperty("rate").GetDecimal().Should().Be(0.015m);
        cobros["Papelería"].GetProperty("isNotice").GetBoolean().Should().BeFalse();

        (await ot.EscalarAsync<long>(
                "SELECT total_cop FROM admin.transit_office_tariff_rows WHERE transit_office_id = @p0 AND is_current", Ct, ot.Id))
            .Should().Be(179_000);
        (await CotizarAsync(ot, "MATRICULA_NUEVA")).Should().Be(179_000, "los cobros no suman");
    }

    [Fact]
    public async Task CobroDelArchivoConImporteOTasaEnCero_ConservaElCero_YNoCuentaComoSinValor()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var preview = await ot.PrevisualizarAsync(
            client,
            Libro.VariasHojas(
                Organismo(ot, "SI"),
                Libro.HojaTarifas(Libro.Fila()),
                Libro.HojaCobros(
                    Libro.Cobro("Importe", "SI", "", "TODAS", "FIJO", Libro.Numero("0")),
                    Libro.Cobro("Tasa", "SI", "", "TODAS", "PORCENTAJE DEL AVALÚO", Libro.Numero("0")),
                    Libro.Cobro("Vacío", "SI", "", "TODAS", "FIJO", null))),
            Ct);
        Avisos(preview)["COBRO_SIN_VALOR"].Should().Be(1, "solo el que viene vacío");

        await ot.ConfirmarAsync(client, preview, Ct);
        var cobros = (await ot.CobrosVigentesAsync(client, Ct)).ToDictionary(c => c.GetProperty("concept").GetString()!);
        cobros["Importe"].GetProperty("amountCop").GetInt64().Should().Be(0);
        cobros["Tasa"].GetProperty("rate").GetDecimal().Should().Be(0);
        cobros["Vacío"].GetProperty("amountCop").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task HojaDeCobrosSinFilasUtiles_ConservaLosVigentes_YLoAvisa()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.CargarAsync(client, VariasHojas(ot, "SI", [Libro.Fila()], CobroFijo("Papelería", "1000")), Ct);

        var preview = await ot.PrevisualizarAsync(client, VariasHojas(ot, "SI", [Libro.Fila()]), Ct);
        preview.GetProperty("additionalChargeCount").GetInt32().Should().Be(0);
        Avisos(preview).Should().ContainKey("COBROS_SIN_HOJA");
        await ot.ConfirmarAsync(client, preview, Ct);
        (await ot.CobrosVigentesAsync(client, Ct)).Should().ContainSingle();
    }

    // ── AC4 ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC4_LaMarcaCambiaSoloAlConfirmar_YPorConfirmarLaConserva()
    {
        await using var ot = await OrganismoAsync();
        var actor = Guid.NewGuid();
        using var client = SuperAdmin(actor);

        await PasoAsync("SI", esperadaAntes: false, cambia: true, esperadaDespues: true);
        (await ot.EscalarAsync<Guid>(
                "SELECT COALESCE(updated_by, created_by) FROM admin.transit_office_year_settings WHERE transit_office_id = @p0", Ct, ot.Id))
            .Should().Be(actor);
        await PasoAsync("SI", true, false, true);
        Avisos(await PasoAsync("POR CONFIRMAR", true, false, true)).Should().ContainKey("IMPUESTO_POR_CONFIRMAR");
        await PasoAsync("NO", true, true, false);

        await ot.CargarAsync(client, VariasHojas(ot, "SI", [Libro.Fila()]), Ct);
        await ot.CargarAsync(client, UnaHoja(ot, Libro.Fila()), Ct);
        (await MarcaAsync()).Should().BeTrue("AC5: el Excel de una hoja conserva la marca");

        async Task<JsonElement> PasoAsync(string marca, bool esperadaAntes, bool cambia, bool esperadaDespues)
        {
            var preview = await ot.PrevisualizarAsync(client, VariasHojas(ot, marca, [Libro.Fila()]), Ct);
            var flag = preview.GetProperty("taxFlag");
            flag.GetProperty("fileValue").GetString().Should().Be(marca.Replace(' ', '_'));
            flag.GetProperty("currentValue").GetBoolean().Should().Be(esperadaAntes);
            flag.GetProperty("willChange").GetBoolean().Should().Be(cambia);
            (await MarcaAsync()).Should().Be(esperadaAntes, "el preview no la cambia");
            await ot.ConfirmarAsync(client, preview, Ct);
            (await MarcaAsync()).Should().Be(esperadaDespues);
            return preview;
        }

        async Task<bool> MarcaAsync() =>
            (await OrganismoDePrueba.JsonAsync(await client.GetAsync(ot.Base, Ct), HttpStatusCode.OK, Ct))
                .GetProperty("chargesTaxOrSemaforizacion").GetBoolean();
    }

    // ── AC5 ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC5_AvisaLosCobrosHechosAMano_YAlConfirmarMandaElArchivoConHistorial()
    {
        await using var ot = await OrganismoAsync();
        var quienConfirma = Guid.NewGuid();
        using var client = SuperAdmin();
        using var otra = SuperAdmin(quienConfirma);
        await ot.CargarAsync(client, UnaHoja(ot, Libro.Fila()), Ct);
        var cambia = await ot.CrearCobroAsync(client, OrganismoDePrueba.Cobro(), Ct);
        var tasa = await ot.CrearCobroAsync(client, OrganismoDePrueba.Cobro(
            ("concept", "Avalúo"), ("valueType", "PORCENTAJE_AVALUO"), ("amountCop", null), ("rate", 0.01m)), Ct);
        var seRetira = await ot.CrearCobroAsync(client, OrganismoDePrueba.Cobro(("concept", "Papelería")), Ct);
        await ot.CrearCobroAsync(client, OrganismoDePrueba.Cobro(("concept", "Igual"), ("observation", null)), Ct);

        var xlsx = VariasHojas(
            ot, "SI", [Libro.Fila()],
            CobroFijo("DERECHOS  municipales", "60000"),
            Libro.Cobro("Avalúo", "SI", "Traspasos", "TODAS", "PORCENTAJE DEL AVALÚO", Libro.Numero("0.015"), "Se paga aparte"),
            CobroFijo("Igual", "58600"));
        var preview = await ot.PrevisualizarAsync(client, xlsx, Ct);
        preview.GetProperty("manualUpdatedCount").GetInt32().Should().Be(2);
        preview.GetProperty("manualRetiredCount").GetInt32().Should().Be(1);
        preview.GetProperty("manualChangesTruncated").GetBoolean().Should().BeFalse();
        var cambios = preview.GetProperty("manualChanges").EnumerateArray().ToDictionary(c => c.GetProperty("id").GetGuid());
        cambios.Should().HaveCount(3);

        var primero = cambios[cambia.GetProperty("id").GetGuid()];
        primero.GetProperty("kind").GetString().Should().Be("charge");
        primero.GetProperty("action").GetString().Should().Be("update");
        primero.GetProperty("origin").GetString().Should().Be("manual");
        primero.GetProperty("label").GetString().Should().Be("Derechos municipales · Traspasos · Todas");
        Textos(primero.GetProperty("changedFields")).Should().BeEquivalentTo("concept", "amountCop", "observation");
        primero.GetProperty("currentTotalCop").GetInt64().Should().Be(58_600);
        primero.GetProperty("newTotalCop").GetInt64().Should().Be(60_000);
        var segundo = cambios[tasa.GetProperty("id").GetGuid()];
        Textos(segundo.GetProperty("changedFields")).Should().Equal("rate");
        segundo.GetProperty("currentRate").GetDecimal().Should().Be(0.01m);
        segundo.GetProperty("newRate").GetDecimal().Should().Be(0.015m);
        segundo.GetProperty("newTotalCop").ValueKind.Should().Be(JsonValueKind.Null);
        var retiro = cambios[seRetira.GetProperty("id").GetGuid()];
        retiro.GetProperty("action").GetString().Should().Be("retire");
        retiro.GetProperty("changedFields").GetArrayLength().Should().Be(0);
        retiro.GetProperty("newTotalCop").ValueKind.Should().Be(JsonValueKind.Null);
        (await ot.CobrosVigentesAsync(client, Ct)).Should().HaveCount(4, "el preview no toca lo vigente");

        var importId = (await ot.ConfirmarAsync(otra, preview, Ct)).GetProperty("importId").GetGuid();
        var vigentes = await ot.CobrosVigentesAsync(client, Ct);
        vigentes.Should().HaveCount(3).And.OnlyContain(c => c.GetProperty("origin").GetString() == "import");
        (await ot.EscalarAsync<long>(
                """
                SELECT COUNT(*) FROM admin.transit_office_additional_charges
                WHERE transit_office_id = @p0 AND NOT is_current AND retired_at IS NOT NULL
                  AND retired_by = @p1 AND retired_by_import_id = @p2 AND origin = 'manual'
                """,
                Ct, ot.Id, quienConfirma, importId))
            .Should().Be(4, "los reemplazados quedan en historial con quién y cuándo");
        (await ot.EscalarAsync<long>(
                """
                SELECT COUNT(*) FROM admin.transit_office_tariff_rows
                WHERE transit_office_id = @p0 AND NOT is_current AND retired_at IS NOT NULL
                  AND retired_by = @p1 AND retired_by_import_id = @p2
                """,
                Ct, ot.Id, quienConfirma, importId))
            .Should().Be(1, "SP-18: las filas reemplazadas también");
    }

    [Fact]
    public async Task AC5_ElExcelDeUnaHoja_ConservaLosCobros()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.CrearCobroAsync(client, OrganismoDePrueba.Cobro(), Ct);
        var preview = await ot.PrevisualizarAsync(client, UnaHoja(ot, Libro.Fila()), Ct);
        preview.GetProperty("manualChanges").GetArrayLength().Should().Be(0);
        await ot.ConfirmarAsync(client, preview, Ct);
        (await ot.CobrosVigentesAsync(client, Ct)).Should().ContainSingle()
            .Which.GetProperty("origin").GetString().Should().Be("manual");
    }

    [Fact]
    public async Task D5_LasFilasEditadasAMano_SeAvisanSiCambianOSeRetiran()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.CargarAsync(client, UnaHoja(ot, Libro.Fila(), Traspaso()), Ct);
        foreach (var fila in (await FilasAsync(client, ot)).Values)
        {
            await OrganismoDePrueba.JsonAsync(
                await client.PatchAsJsonAsync(
                    $"{ot.Base}/rows/{fila.GetProperty("id").GetGuid()}",
                    new { totalCop = 200_000, rowVersion = fila.GetProperty("rowVersion").GetInt64() }, Ct),
                HttpStatusCode.OK, Ct);
        }

        // El archivo trae el mismo total que la corrección: esa fila no se avisa.
        (await ot.PrevisualizarAsync(client, UnaHoja(ot, Libro.Fila(("Q", Libro.Numero("200000"))), Traspaso("200000")), Ct))
            .GetProperty("manualChanges").GetArrayLength().Should().Be(0);

        var preview = await ot.PrevisualizarAsync(client, UnaHoja(ot, Libro.Fila()), Ct);
        preview.GetProperty("manualUpdatedCount").GetInt32().Should().Be(1);
        preview.GetProperty("manualRetiredCount").GetInt32().Should().Be(1);
        var cambios = preview.GetProperty("manualChanges").EnumerateArray().ToDictionary(c => c.GetProperty("action").GetString()!);
        var cambio = cambios["update"];
        cambio.GetProperty("kind").GetString().Should().Be("row");
        cambio.GetProperty("origin").GetString().Should().Be("import_edited");
        cambio.GetProperty("label").GetString().Should().Be("MATRICULA_INICIAL · Fila base · CARRO");
        Textos(cambio.GetProperty("changedFields")).Should().Equal("totalCop");
        cambio.GetProperty("currentTotalCop").GetInt64().Should().Be(200_000);
        cambio.GetProperty("newTotalCop").GetInt64().Should().Be(179_000);
        cambios["retire"].GetProperty("label").GetString().Should().Be("TRASPASO · Fila base · CARRO");
    }

    [Fact]
    public async Task SP19_201CambiosManuales_ContadorTotalYListaDe200()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.CargarAsync(
            client,
            UnaHoja(ot, Enumerable.Range(1, 202).Select(i => Libro.Fila(("C", Libro.Texto("V" + i)))).ToArray()),
            Ct);
        await ot.SqlAsync(
            "UPDATE admin.transit_office_tariff_rows SET origin = 'manual' WHERE transit_office_id = @p0 AND variant <> 'V202'", Ct, ot.Id);

        var preview = await ot.PrevisualizarAsync(client, UnaHoja(ot, Libro.Fila()), Ct);
        preview.GetProperty("manualRetiredCount").GetInt32().Should().Be(201);
        preview.GetProperty("manualChanges").GetArrayLength().Should().Be(200);
        preview.GetProperty("manualChangesTruncated").GetBoolean().Should().BeTrue();
    }

    // ── AC6 ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC6_TipoNoReconocidoSeCarga_NoCotiza_YRevisarCotizaConSuTotal()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var preview = await ot.PrevisualizarAsync(
            client,
            UnaHoja(
                ot,
                Libro.Fila(("Q", Libro.Numero("500000")), ("R", Libro.Numero("1")), ("S", Libro.Texto("OK"))),
                Libro.Fila(("D", Libro.Texto("MOTO")), ("F", Libro.Texto("TRASPASO_X"))),
                Libro.Fila(("D", Libro.Texto("REMOLQUE")), ("F", Libro.Texto("TRASPASO_X"))),
                Libro.Fila(("A", Libro.Texto("TRASPASO")), ("F", Libro.Texto("SIN TIPO ACTIVO")), ("Q", Libro.Texto("0")))),
            Ct);
        preview.GetProperty("tipoNoReconocidoCount").GetInt32().Should().Be(2);
        var tipo = preview.GetProperty("unrecognizedTypes").EnumerateArray().Single();
        tipo.GetProperty("value").GetString().Should().Be("TRASPASO_X");
        tipo.GetProperty("rowCount").GetInt32().Should().Be(2);
        preview.GetProperty("unrecognizedTypesTruncated").GetBoolean().Should().BeFalse();
        preview.GetProperty("controlCounts").GetRawText().Should().Be(
            """{"ok":2,"sinDesglose":0,"totalEnCero":1,"faltaTotal":0,"revisar":1}""");
        preview.GetProperty("controlNoOkCount").GetInt32().Should().Be(2);
        preview.GetProperty("sinTipoActivoCount").GetInt32().Should().Be(1);

        await ot.ConfirmarAsync(client, preview, Ct);
        (await CotizarAsync(ot, "MATRICULA_NUEVA")).Should().Be(500_000, "D-11: REVISAR cotiza con su TOTAL");
        (await ot.ContarAsync("transit_office_tariff_rows", "is_current AND flit_type_raw = 'TRASPASO_X' AND procedure_type_id IS NULL", Ct))
            .Should().Be(2);
        (await ot.EscalarAsync<string>(
                "SELECT control_status || ' ' || concepts_sum_cop FROM admin.transit_office_tariff_rows WHERE transit_office_id = @p0 AND total_cop = 500000",
                Ct, ot.Id))
            .Should().Be("REVISAR 179000", "SP-7: se guarda el cálculo propio, no el del archivo");
    }

    [Fact]
    public async Task C2_TiposNoReconocidos_Maximo50Valores()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var filas = Enumerable.Range(1, 51)
            .SelectMany(i => new[] { "CARRO", "MOTO" }.Take(i == 51 ? 2 : 1).Select(clase => (Tipo: "TIPO_" + i, Clase: clase)))
            .Select((x, i) => (x.Tipo, x.Clase, Codigo: i))
            .ToList();
        // El grano no admite repetir código y clase: cada fila usa un código de la plantilla distinto por clase.
        string[] codigos = (await ot.EscalarAsync<string[]>(
            "SELECT array_agg(code::text ORDER BY code) FROM catalogs.ot_tariff_procedure_codes WHERE is_active", Ct))!;
        string[] clases = ["CARRO", "MOTO", "MOTOCARRO", "REMOLQUE", "MAQUINARIA"];
        var preview = await ot.PrevisualizarAsync(
            client,
            UnaHoja(ot, filas.Select(f => Libro.Fila(
                ("A", Libro.Texto(codigos[f.Codigo / clases.Length])),
                ("D", Libro.Texto(clases[f.Codigo % clases.Length])),
                ("F", Libro.Texto(f.Tipo)))).ToArray()),
            Ct);
        preview.GetProperty("tipoNoReconocidoCount").GetInt32().Should().Be(52);
        var tipos = preview.GetProperty("unrecognizedTypes").EnumerateArray().ToList();
        tipos.Should().HaveCount(50);
        tipos[0].GetProperty("value").GetString().Should().Be("TIPO_51", "primero el que afecta a más filas");
        preview.GetProperty("unrecognizedTypesTruncated").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task NombreDeTramiteAusente_SeCompletaConElDelCatalogo()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.CargarAsync(client, UnaHoja(ot, Libro.Fila(("B", Libro.Texto("")))), Ct);
        (await FilasAsync(client, ot))["MATRICULA_INICIAL"].GetProperty("procedureName").GetString().Should().Be(
            await ot.EscalarAsync<string>("SELECT name FROM catalogs.ot_tariff_procedure_codes WHERE code = 'MATRICULA_INICIAL'", Ct));
    }

    // ── AC7 ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC7_ArchivosRechazados_DicenElMotivo_YNoCambianNadaVigente()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.CargarAsync(client, VariasHojas(ot, "SI", [Libro.Fila()], CobroFijo("Papelería", "1000")), Ct);
        await ot.CrearCobroAsync(client, OrganismoDePrueba.Cobro(), Ct);
        var antes = await ot.VigenteAsync(Ct);

        (byte[] Xlsx, string Error, string? Detalle)[] casos =
        [
            (VariasHojas(ot, "NO", [], CobroFijo("Otro", "1")), "archivo_sin_filas", null),
            (Libro.VariasHojas(Organismo(ot, "NO"), Libro.HojaCobros()), "archivo_invalido", null),
            (VariasHojas(ot, "NO", [Libro.Fila()], CobroFijo("Señalización", "1"), CobroFijo(" SENALIZACION ", "2")),
                "cobro_duplicado", "Cobros adicionales:6:A:duplicado"),
            (VariasHojas(ot, "NO", [Libro.Fila()], CobroFijo("Otro", "1", "GENERAL")),
                "clase_desconocida", "Cobros adicionales:5:D:desconocido"),
            (VariasHojas(ot, "NO", [Libro.Fila()], CobroFijo("Otro", "1.5")),
                "celda_invalida", "Cobros adicionales:5:F:con_centavos"),
            (VariasHojas(ot, "NO", [Libro.Fila()], Enumerable.Range(1, 201).Select(i => CobroFijo("C" + i, "1")).ToArray()),
                "limite_cobros", null),
        ];
        foreach (var (xlsx, error, detalle) in casos)
        {
            var body = await CotizacionTestSupport.EsperarErrorAsync(
                await ot.SubirAsync(client, xlsx, Ct), HttpStatusCode.UnprocessableEntity, error, Ct);
            if (detalle is not null)
                Detalles(body).Should().Equal(detalle);
        }

        (await ot.VigenteAsync(Ct)).Should().Be(antes);
    }

    [Fact]
    public async Task CR4_MismoTipoFlitYClaseEnDosFilasBase_422TipoFlitDuplicado()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        Cell[] Fila(string codigo, string variante = "", string tipo = "MATRICULA_NUEVA") => Libro.Fila(
            ("A", Libro.Texto(codigo)), ("C", Libro.Texto(variante)), ("F", Libro.Texto(tipo)));

        var body = await CotizacionTestSupport.EsperarErrorAsync(
            await ot.SubirAsync(client, UnaHoja(ot, Fila("MATRICULA_INICIAL"), Fila("REMATRICULA")), Ct),
            HttpStatusCode.UnprocessableEntity, "tipo_flit_duplicado", Ct);
        Detalles(body).Should().Equal("Tarifas:6:F:duplicado");
        (await ot.ContarAsync("transit_office_tariff_rows", "true", Ct)).Should().Be(0);

        // Con variante no compiten por el precio, y los que no cotizan pueden repetirse.
        await ot.CargarAsync(
            client,
            UnaHoja(
                ot, Fila("MATRICULA_INICIAL"), Fila("REMATRICULA", "Pública"),
                Fila("TRASPASO", tipo: "SIN TIPO ACTIVO"), Fila("CAMBIO_MOTOR", tipo: "SIN TIPO ACTIVO")),
            Ct);
    }

    // ── AC8 y seguridad ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC8_SinSuperAdmin_403EnTodasLasRutas_SinGuardarNada()
    {
        await using var ot = await OrganismoAsync();
        using var superAdmin = SuperAdmin();
        var preview = await ot.PrevisualizarAsync(superAdmin, VariasHojas(ot, "SI", [Libro.Fila()]), Ct);
        var importId = preview.GetProperty("importId").GetGuid();
        var cobro = (await ot.CrearCobroAsync(superAdmin, OrganismoDePrueba.Cobro(), Ct)).GetProperty("id").GetGuid();
        var antes = await ot.VigenteAsync(Ct);

        foreach (var rol in new[] { "Gerente", "Operador", "AdminCompany", "ot_admin" })
        {
            using var client = CotizacionTestSupport.Cliente(_factory, TestTokenFactory.CreateToken(rol));
            HttpResponseMessage[] respuestas =
            [
                await ot.SubirAsync(client, VariasHojas(ot, "SI", [Libro.Fila()]), Ct),
                await client.GetAsync($"{ot.Base}/imports/{importId}", Ct),
                await client.PostAsync($"{ot.Base}/imports/{importId}/confirm", null, Ct),
                await client.GetAsync(ot.Cobros, Ct),
                await client.PostAsJsonAsync(ot.Cobros, OrganismoDePrueba.Cobro(("concept", "Otro")), Ct),
                await client.PutAsJsonAsync($"{ot.Cobros}/{cobro}", OrganismoDePrueba.Cobro(("rowVersion", 0)), Ct),
                await client.DeleteAsync($"{ot.Cobros}/{cobro}?rowVersion=0", Ct),
            ];
            respuestas.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Forbidden, rol);
        }

        (await ot.VigenteAsync(Ct)).Should().Be(antes);
        (await ot.ContarAsync("transit_office_tariff_imports", "true", Ct)).Should().Be(1);
    }

    [Fact]
    public async Task Detalle_GetDevuelveLoMismoQueElPreview_Y404SiEsDeOtroOrganismoOAnio()
    {
        await using var ot = await OrganismoAsync();
        await using var otro = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.CrearCobroAsync(client, OrganismoDePrueba.Cobro(), Ct);
        var preview = await ot.PrevisualizarAsync(
            client, VariasHojas(ot, "SI", [Libro.Fila(("F", Libro.Texto("TIPO_X")))], CobroFijo("Papelería", "1000")), Ct);
        var importId = preview.GetProperty("importId").GetGuid();

        var detalle = await OrganismoDePrueba.JsonAsync(
            await client.GetAsync($"{ot.Base}/imports/{importId}", Ct), HttpStatusCode.OK, Ct);
        detalle.GetRawText().Should().Be(preview.GetRawText());

        foreach (var ruta in new[] { otro.Base, ot.RutaDe(2084) })
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.GetAsync($"{ruta}/imports/{importId}", Ct), HttpStatusCode.NotFound, "importacion_no_encontrada", Ct);

        // Un lote confirmado conserva lo que se avisó y sus conteos, aunque después se edite una fila (H-8).
        await ot.ConfirmarAsync(client, preview, Ct);
        await ot.SqlAsync(
            "UPDATE admin.transit_office_tariff_rows SET control_status = 'REVISAR', flit_type_raw = 'SIN TIPO ACTIVO' WHERE import_id = @p0",
            Ct, importId);
        var confirmado = await OrganismoDePrueba.JsonAsync(
            await client.GetAsync($"{ot.Base}/imports/{importId}", Ct), HttpStatusCode.OK, Ct);
        confirmado.GetProperty("status").GetString().Should().Be("confirmed");
        foreach (var campo in new[]
                 {
                     "controlCounts", "controlNoOkCount", "sinTipoActivoCount", "tipoNoReconocidoCount", "unrecognizedTypes",
                     "manualChanges", "taxFlag", "warnings", "additionalCharges",
                 })
            confirmado.GetProperty(campo).GetRawText().Should().Be(preview.GetProperty(campo).GetRawText(), campo);
    }

    [Fact]
    public async Task SP17_ElContenidoDeUnaCeldaDeCobro_NoSaleEnLaRespuestaNiEnElLote()
    {
        const string centinela = "CENTINELA-123";
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        var body = await CotizacionTestSupport.EsperarErrorAsync(
            await ot.SubirAsync(
                client,
                VariasHojas(ot, "SI", [Libro.Fila()], Libro.Cobro("Papelería", "SI", "", "TODAS", "FIJO", Libro.Texto(centinela))),
                Ct),
            HttpStatusCode.UnprocessableEntity, "celda_invalida", Ct);
        body.GetRawText().Should().NotContain(centinela);
        (await ot.EscalarAsync<string>(
                "SELECT string_agg(i::text, '') FROM admin.transit_office_tariff_imports i WHERE transit_office_id = @p0", Ct, ot.Id))
            .Should().NotContain(centinela);
    }

    // ── Candado y huella, §3.7 ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task SP11_LaHuellaDelPreview_CambiaConCualquierCambioDelTarifario_YNoSinElla()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.CargarAsync(client, UnaHoja(ot, Libro.Fila()), Ct);

        var huellas = new List<string> { await HuellaAsync() };
        huellas[0].Should().MatchRegex("^[0-9a-f]{64}$");
        (await HuellaAsync()).Should().Be(huellas[0], "otro preview no cambia el tarifario");

        var fila = (await FilasAsync(client, ot)).Values.Single();
        await OrganismoDePrueba.JsonAsync(
            await client.PatchAsJsonAsync(
                $"{ot.Base}/rows/{fila.GetProperty("id").GetGuid()}",
                new { totalCop = 5, rowVersion = fila.GetProperty("rowVersion").GetInt64() }, Ct),
            HttpStatusCode.OK, Ct);
        huellas.Add(await HuellaAsync());

        var cobro = await ot.CrearCobroAsync(client, OrganismoDePrueba.Cobro(), Ct);
        huellas.Add(await HuellaAsync());
        var ruta = $"{ot.Cobros}/{cobro.GetProperty("id").GetGuid()}";
        cobro = await OrganismoDePrueba.JsonAsync(
            await client.PutAsJsonAsync(
                ruta, OrganismoDePrueba.Cobro(("amountCop", 1), ("rowVersion", cobro.GetProperty("rowVersion").GetInt64())), Ct),
            HttpStatusCode.OK, Ct);
        huellas.Add(await HuellaAsync());
        await OrganismoDePrueba.JsonAsync(
            await client.PutAsJsonAsync(ot.Base + "/settings", new { chargesTaxOrSemaforizacion = true }, Ct), HttpStatusCode.OK, Ct);
        huellas.Add(await HuellaAsync());

        huellas.Should().OnlyHaveUniqueItems();

        async Task<string> HuellaAsync()
        {
            var preview = await ot.PrevisualizarAsync(client, UnaHoja(ot, Libro.Fila()), Ct);
            return (await ot.EscalarAsync<string>(
                "SELECT base_fingerprint FROM admin.transit_office_tariff_imports WHERE id = @p0",
                Ct, preview.GetProperty("importId").GetGuid()))!;
        }
    }

    [Fact]
    public async Task SP11_TodasLasEscrituras_EsperanElCandadoDelOrganismoYElAnio()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.CargarAsync(client, UnaHoja(ot, Libro.Fila()), Ct);
        var fila = (await FilasAsync(client, ot)).Values.Single();
        var a = await ot.CrearCobroAsync(client, OrganismoDePrueba.Cobro(("concept", "A")), Ct);
        var b = await ot.CrearCobroAsync(client, OrganismoDePrueba.Cobro(("concept", "B")), Ct);
        var preview = await ot.PrevisualizarAsync(client, UnaHoja(ot, Libro.Fila()), Ct);

        var nueva = new Dictionary<string, object?>
        {
            ["templateProcedureCode"] = "TRASPASO",
            ["variant"] = "Nueva",
            ["vehicleTariffClassId"] = fila.GetProperty("vehicleTariffClassId").GetGuid(),
        };
        var rutaPropia = $"{ot.Base}/rows/{fila.GetProperty("id").GetGuid()}";
        var propia = new Dictionary<string, object?>(nueva)
        {
            ["variant"] = "Editada",
            ["rowVersion"] = fila.GetProperty("rowVersion").GetInt64(),
        };

        // El candado se toma desde otra conexión con la clave del contrato; mientras, nadie más escribe.
        await ot.SqlAsync("SELECT pg_advisory_lock(hashtextextended(@p0, 0))", Ct, $"ot-tariff:{ot.Id}:{ot.Anio}");
        (string Nombre, Task<HttpResponseMessage> Peticion)[] escrituras =
        [
            ("preview", ot.SubirAsync(client, UnaHoja(ot, Libro.Fila()), Ct)),
            ("patch", client.PatchAsJsonAsync(
                $"{ot.Base}/rows/{fila.GetProperty("id").GetGuid()}",
                new { totalCop = 5, rowVersion = fila.GetProperty("rowVersion").GetInt64() }, Ct)),
            ("crear fila", client.PostAsJsonAsync($"{ot.Base}/rows", nueva, Ct)),
            ("editar fila", client.PutAsJsonAsync(rutaPropia, propia, Ct)),
            ("retirar fila", client.DeleteAsync($"{rutaPropia}?rowVersion={propia["rowVersion"]}", Ct)),
            ("settings", client.PutAsJsonAsync(ot.Base + "/settings", new { chargesTaxOrSemaforizacion = true }, Ct)),
            ("crear cobro", client.PostAsJsonAsync(ot.Cobros, OrganismoDePrueba.Cobro(("concept", "C")), Ct)),
            ("editar cobro", client.PutAsJsonAsync(
                $"{ot.Cobros}/{a.GetProperty("id").GetGuid()}",
                OrganismoDePrueba.Cobro(("concept", "A2"), ("rowVersion", a.GetProperty("rowVersion").GetInt64())), Ct)),
            ("retirar cobro", client.DeleteAsync(
                $"{ot.Cobros}/{b.GetProperty("id").GetGuid()}?rowVersion={b.GetProperty("rowVersion").GetInt64()}", Ct)),
        ];
        var confirmar = client.PostAsync($"{ot.Base}/imports/{preview.GetProperty("importId").GetGuid()}/confirm", null, Ct);
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        var adelantadas = escrituras.Where(e => e.Peticion.IsCompleted).Select(e => e.Nombre).ToList();
        if (confirmar.IsCompleted)
            adelantadas.Add("confirmar");
        await ot.SqlAsync("SELECT pg_advisory_unlock(hashtextextended(@p0, 0))", Ct, $"ot-tariff:{ot.Id}:{ot.Anio}");
        await Task.WhenAll([confirmar, .. escrituras.Select(e => e.Peticion)]);

        adelantadas.Should().BeEmpty();
        // El orden de salida no es fijo: si otra escritura pasó antes, el lote ya es obsoleto.
        (await confirmar).StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Conflict);
        foreach (var (nombre, peticion) in escrituras.Where(e => e.Nombre is not ("patch" or "editar fila" or "retirar fila")))
            ((int)(await peticion).StatusCode).Should().BeInRange(200, 204, nombre);

        // Las tres compiten por la misma fila: gana la primera y las demás la encuentran cambiada o retirada.
        foreach (var (nombre, peticion) in escrituras.Where(e => e.Nombre is "patch" or "editar fila" or "retirar fila"))
            ((int)(await peticion).StatusCode).Should().BeOneOf([200, 204, 404, 409], nombre);
    }

    [Fact]
    public async Task ConfirmarConUnCobroQueOtraPersonaCambia_409_YNoPublicaNada()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.CargarAsync(client, VariasHojas(ot, "SI", [Libro.Fila()], CobroFijo("Papelería", "1000")), Ct);
        var preview = await ot.PrevisualizarAsync(client, VariasHojas(ot, "NO", [Traspaso()], CobroFijo("Papelería", "2000")), Ct);

        var carrera = new AccionAntesDeGuardar(
            "transit_office_additional_charges",
            EntityState.Modified,
            AccionAntesDeGuardar.CambioAjeno(
                $"UPDATE admin.transit_office_additional_charges SET observation = 'ajena' WHERE transit_office_id = '{ot.Id}' AND is_current"));
        await using var factory = CotizacionTestSupport.ConInterceptores(_factory, carrera);
        using var otro = CotizacionTestSupport.Cliente(factory, TestTokenFactory.CreateToken("SuperAdmin"));
        await CotizacionTestSupport.EsperarErrorAsync(
            await otro.PostAsync($"{ot.Base}/imports/{preview.GetProperty("importId").GetGuid()}/confirm", null, Ct),
            HttpStatusCode.Conflict, "conflicto_concurrencia", Ct);

        (await FilasAsync(client, ot)).Keys.Should().Equal("MATRICULA_INICIAL");
        (await ot.CobrosVigentesAsync(client, Ct)).Single().GetProperty("amountCop").GetInt64().Should().Be(1_000);
        (await ot.ContarAsync("transit_office_year_settings", "charges_tax_or_semaforizacion", Ct)).Should().Be(1);
    }

    [Fact]
    public async Task ConflictoEnElSegundoGuardadoAlConfirmar_409_YDeshaceTambienElPrimero()
    {
        await using var ot = await OrganismoAsync();
        using var client = SuperAdmin();
        await ot.CargarAsync(client, VariasHojas(ot, "SI", [Libro.Fila()], CobroFijo("Papelería", "1000")), Ct);
        var preview = await ot.PrevisualizarAsync(client, VariasHojas(ot, "NO", [Traspaso()], CobroFijo("Papelería", "2000")), Ct);
        var importId = preview.GetProperty("importId").GetGuid();
        var antes = await ot.VigenteAsync(Ct);

        // El lote solo se modifica en el segundo guardado; para entonces lo vigente ya se retiró en la transacción.
        var retiradas = 0;
        var cambioAjeno = AccionAntesDeGuardar.CambioAjeno(
            $"UPDATE admin.transit_office_tariff_imports SET source_filename = 'ajeno.xlsx' WHERE id = '{importId}'");
        var carrera = new AccionAntesDeGuardar(
            "transit_office_tariff_imports",
            EntityState.Modified,
            async context =>
            {
                retiradas = await context.Set<Flit.Infrastructure.Persistence.Entities.Admin.TransitOfficeTariffRow>()
                    .CountAsync(x => x.TransitOfficeId == ot.Id && x.RetiredByImportId == importId, Ct);
                await cambioAjeno(context);
            });
        await using var factory = CotizacionTestSupport.ConInterceptores(_factory, carrera);
        using var otro = CotizacionTestSupport.Cliente(factory, TestTokenFactory.CreateToken("SuperAdmin"));
        await CotizacionTestSupport.EsperarErrorAsync(
            await otro.PostAsync($"{ot.Base}/imports/{importId}/confirm", null, Ct),
            HttpStatusCode.Conflict, "conflicto_concurrencia", Ct);

        retiradas.Should().Be(1, "el primer guardado ya se había hecho");
        (await ot.VigenteAsync(Ct)).Should().Be(antes, "filas, cobros y marca quedan iguales");
        (await ot.ContarAsync("transit_office_tariff_imports", $"id = '{importId}' AND status = 'preview'", Ct)).Should().Be(1);
    }

    // ── Soporte ─────────────────────────────────────────────────────────────────────────────────

    private static List<string> Detalles(JsonElement body) =>
        body.GetProperty("details").EnumerateArray()
            .Select(d => $"{d.GetProperty("sheet").GetString()}:{d.GetProperty("row").GetInt32()}:{d.GetProperty("column").GetString()}:{d.GetProperty("reason").GetString()}")
            .ToList();

    private static async Task<Dictionary<string, JsonElement>> FilasAsync(HttpClient client, OrganismoDePrueba ot) =>
        (await OrganismoDePrueba.JsonAsync(await client.GetAsync(ot.Base, Ct), HttpStatusCode.OK, Ct))
            .GetProperty("items").EnumerateArray().ToDictionary(f => f.GetProperty("templateProcedureCode").GetString()!);

    private async Task<long?> CotizarAsync(OrganismoDePrueba ot, string tipo)
    {
        var tipoId = await ot.EscalarAsync<Guid>("SELECT id FROM tramites.procedure_types WHERE code = @p0", Ct, tipo);
        var clase = await ot.EscalarAsync<Guid>("SELECT id FROM catalogs.vehicle_tariff_classes WHERE code = 'CARRO'", Ct);
        using var scope = _factory.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IOtTariffQuoteLookup>()
            .FindQuotableAsync(ot.Id, ot.Anio, tipoId, clase, Ct))?.TotalCop;
    }
}
