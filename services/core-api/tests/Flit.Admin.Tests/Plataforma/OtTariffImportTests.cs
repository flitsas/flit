using System.Data;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Flit.Admin.Tests.Companies;
using Flit.Api.Authorization;
using Flit.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// HU #15293 — Super Admin importa la plantilla de 21 columnas del tarifario OT.
/// Preview y confirmación idempotente. Parser DocumentFormat.OpenXml.
/// No lee ni escribe <c>admin.persona_natural_tariffs</c>. Autorización: solo <c>SuperAdminPolicy</c>.
/// </summary>
public sealed class OtTariffImportTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string TemplatePath = "/api/v1/admin/plataforma/ot-tariff-template";
    private const short TariffYear = 2093;
    private const string SpreadsheetMimetype =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private readonly WebApplicationFactory<Program> _factory;

    public OtTariffImportTests(WebApplicationFactory<Program> factory) => _factory = factory;

    // ── AC1 positivo ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC1_SuperAdmin_DescargaPlantillaVacia_Con21Encabezados()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = SuperAdminClient();

        var response = await client.GetAsync(TemplatePath, ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        response.Content.Headers.ContentType!.MediaType.Should().Be(SpreadsheetMimetype);

        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        using var stream = new MemoryStream(bytes);
        using var doc = SpreadsheetDocument.Open(stream, false);
        var sheet = doc.WorkbookPart!.Workbook.Descendants<Sheet>().Single();
        sheet.Name!.Value.Should().Be("Tarifas");

        var headers = ReadHeaderRow(doc);
        headers.Should().Equal(OtTariffXlsxBuilder.Headers);
        headers.Should().HaveCount(21);
    }

    [Fact]
    public async Task AC1_PreviewYConfirmacion_UpsertIdempotente_Conserva21ColumnasControlYLote()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        var fixture = await ArrangeOfficeAsync(db, ct);
        var pnBefore = await ScalarAsync<long>(db, "SELECT COUNT(*) FROM admin.persona_natural_tariffs", ct);

        try
        {
            var xlsx = BuildStandardFile(fixture);
            var preview = await PreviewAsync(client, fixture.OfficeId, xlsx, "tarifas-sintetico.xlsx", ct);
            preview.StatusCode.Should().Be(HttpStatusCode.OK, await preview.Content.ReadAsStringAsync(ct));

            using var previewDoc = JsonDocument.Parse(await preview.Content.ReadAsStringAsync(ct));
            var importId = previewDoc.RootElement.GetProperty("importId").GetGuid();
            previewDoc.RootElement.GetProperty("rowCount").GetInt32().Should().Be(4);
            previewDoc.RootElement.GetProperty("sinTipoActivoCount").GetInt32().Should().Be(1);
            previewDoc.RootElement.GetProperty("varianteCount").GetInt32().Should().Be(2);

            (await ScalarAsync<long>(
                    db,
                    """
                    SELECT COUNT(*) FROM admin.transit_office_tariff_rows
                    WHERE transit_office_id = {0} AND tariff_year = {1} AND is_current
                    """,
                    ct,
                    fixture.OfficeId,
                    TariffYear))
                .Should().Be(0, "AC1: el preview no publica filas vigentes");

            var confirm = await client.PostAsync(ConfirmPath(fixture.OfficeId, importId), content: null, ct);
            confirm.StatusCode.Should().Be(HttpStatusCode.OK, await confirm.Content.ReadAsStringAsync(ct));

            using var confirmDoc = JsonDocument.Parse(await confirm.Content.ReadAsStringAsync(ct));
            confirmDoc.RootElement.GetProperty("status").GetString().Should().Be("confirmed");
            confirmDoc.RootElement.GetProperty("insertedCount").GetInt32().Should().Be(4);

            (await ScalarAsync<long>(
                    db,
                    """
                    SELECT COUNT(*) FROM admin.transit_office_tariff_rows
                    WHERE transit_office_id = {0} AND tariff_year = {1} AND is_current
                    """,
                    ct,
                    fixture.OfficeId,
                    TariffYear))
                .Should().Be(4);

            var matricula = await LoadCurrentRowAsync(db, fixture.OfficeId, "MATRICULA_INICIAL", "", "CARRO", ct);
            matricula.ProcedureName.Should().Be("Matricula inicial sintetica");
            matricula.DocumentName.Should().Be("Matricula carro documento");
            matricula.FlitTypeRaw.Should().Be("MATRICULA_NUEVA");
            matricula.ProcedureTypeId.Should().NotBeNull();
            matricula.OrganismRightsCop.Should().Be(100_000);
            matricula.MinistryRightsCop.Should().Be(50_000);
            matricula.RuntRightsCop.Should().Be(29_000);
            matricula.CuplCop.Should().BeNull("NO APLICA se persiste como NULL");
            matricula.TotalCop.Should().Be(279_000, "el valor de cotización es el TOTAL, no la suma de conceptos");
            matricula.ConceptsSumCop.Should().Be(179_000);
            matricula.ControlStatus.Should().Be("OK");
            matricula.SourcePage.Should().Be("fila 2", "PÁGINA se guarda como texto");
            matricula.Observation.Should().Be("Observacion sintetica");
            matricula.ImportId.Should().Be(importId);
            matricula.Variant.Should().BeEmpty();

            var sinTipo = await LoadCurrentRowAsync(db, fixture.OfficeId, "CAMBIO_SERVICIO", "", "MOTO", ct);
            sinTipo.FlitTypeRaw.Should().Be("SIN TIPO ACTIVO");
            sinTipo.ProcedureTypeId.Should().BeNull();
            sinTipo.TotalCop.Should().Be(80_000);

            var variante = await LoadCurrentRowAsync(
                db, fixture.OfficeId, "MATRICULA_INICIAL", "Vehiculo electrico", "CARRO", ct);
            variante.FlitTypeRaw.Should().Be("VARIANTE");
            variante.ProcedureTypeId.Should().BeNull();
            variante.TotalCop.Should().Be(226_400);

            var totalCero = await LoadCurrentRowAsync(
                db, fixture.OfficeId, "MATRICULA_INICIAL", "Tricimoto o ciclomotor", "MOTO", ct);
            totalCero.TotalCop.Should().Be(0, "TOTAL 0 se persiste");
            totalCero.ControlStatus.Should().Be("TOTAL EN CERO");

            var history = await client.GetAsync(ImportsPath(fixture.OfficeId), ct);
            history.StatusCode.Should().Be(HttpStatusCode.OK, await history.Content.ReadAsStringAsync(ct));
            using var historyDoc = JsonDocument.Parse(await history.Content.ReadAsStringAsync(ct));
            ImportItems(historyDoc.RootElement)
                .Should().Contain(e => e.GetProperty("id").GetGuid() == importId
                    && e.GetProperty("status").GetString() == "confirmed");

            (await ScalarAsync<long>(db, "SELECT COUNT(*) FROM admin.persona_natural_tariffs", ct))
                .Should().Be(pnBefore);
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    [Fact]
    public async Task AC1_ReimportarElMismoArchivo_NoDuplicaFilasVigentes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            var xlsx = BuildStandardFile(fixture);
            await ConfirmFileAsync(client, fixture.OfficeId, xlsx, ct);
            await ConfirmFileAsync(client, fixture.OfficeId, xlsx, ct);

            (await ScalarAsync<long>(
                    db,
                    """
                    SELECT COUNT(*) FROM admin.transit_office_tariff_rows
                    WHERE transit_office_id = {0} AND tariff_year = {1} AND is_current
                    """,
                    ct,
                    fixture.OfficeId,
                    TariffYear))
                .Should().Be(4, "AC1: reimportar el mismo archivo no duplica filas vigentes");

            (await ScalarAsync<long>(
                    db,
                    """
                    SELECT COUNT(*) FROM (
                        SELECT template_procedure_code, variant, vehicle_tariff_class_id
                        FROM admin.transit_office_tariff_rows
                        WHERE transit_office_id = {0} AND tariff_year = {1} AND is_current
                        GROUP BY template_procedure_code, variant, vehicle_tariff_class_id
                        HAVING COUNT(*) > 1
                    ) d
                    """,
                    ct,
                    fixture.OfficeId,
                    TariffYear))
                .Should().Be(0);
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    [Fact]
    public async Task AC1_RutasDeImportacion_ExigenSuperAdminPolicy()
    {
        var ct = TestContext.Current.CancellationToken;
        var rutas = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e =>
            {
                var raw = e.RoutePattern.RawText ?? string.Empty;
                return raw.Contains("ot-tariff-template", StringComparison.Ordinal)
                    || raw.Contains("/tariffs/", StringComparison.Ordinal)
                    && raw.Contains("/imports", StringComparison.Ordinal);
            })
            .ToList();

        rutas.Should().NotBeEmpty("los endpoints de HU #15293 deben estar mapeados");
        foreach (var ruta in rutas)
        {
            ruta.Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>()
                .Should().Contain(a => a.Policy == AdminAuthorization.SuperAdminPolicy, ruta.RoutePattern.RawText);
        }

        using var client = ClientWith(TestTokenFactory.CreateToken("Gerente"));
        (await client.GetAsync(TemplatePath, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync(ImportsPath(Guid.NewGuid()), ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ── AC2 negativo ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC2_CodigoOtDistinto_RechazaYNoPersisteFilas()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            var xlsx = OtTariffXlsxBuilder.Valid(
                "Organismo sintetico",
                TariffYear,
                "9999999",
                StandardRows());

            var preview = await PreviewAsync(client, fixture.OfficeId, xlsx, "ot-distinto.xlsx", ct);
            preview.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, await preview.Content.ReadAsStringAsync(ct));
            using var doc = JsonDocument.Parse(await preview.Content.ReadAsStringAsync(ct));
            doc.RootElement.GetProperty("error").GetString().Should().Be("codigo_ot_no_coincide");

            (await CountRowsAsync(db, fixture.OfficeId, ct)).Should().Be(0, "AC2: no se persisten filas");
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    [Fact]
    public async Task AC2_SinHojaTarifas_RechazaYNoPersisteFilas()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            var xlsx = OtTariffXlsxBuilder.Valid(
                "Organismo sintetico",
                TariffYear,
                fixture.OfficeCode,
                StandardRows(),
                sheetName: "Hoja1");

            var preview = await PreviewAsync(client, fixture.OfficeId, xlsx, "sin-hoja.xlsx", ct);
            preview.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, await preview.Content.ReadAsStringAsync(ct));
            using var doc = JsonDocument.Parse(await preview.Content.ReadAsStringAsync(ct));
            doc.RootElement.GetProperty("error").GetString().Should().Be("archivo_invalido");

            (await CountRowsAsync(db, fixture.OfficeId, ct)).Should().Be(0, "AC2: no se persisten filas");
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    [Fact]
    public async Task AC2_Sin21Columnas_RechazaYNoPersisteFilas()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            var headers = OtTariffXlsxBuilder.Headers.Take(20).ToArray();
            var xlsx = OtTariffXlsxBuilder.Valid(
                "Organismo sintetico",
                TariffYear,
                fixture.OfficeCode,
                [StandardRows()[0].Take(20).ToArray()],
                headers: headers);

            var preview = await PreviewAsync(client, fixture.OfficeId, xlsx, "sin-columnas.xlsx", ct);
            preview.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, await preview.Content.ReadAsStringAsync(ct));
            using var doc = JsonDocument.Parse(await preview.Content.ReadAsStringAsync(ct));
            doc.RootElement.GetProperty("error").GetString().Should().Be("archivo_invalido");

            (await CountRowsAsync(db, fixture.OfficeId, ct)).Should().Be(0, "AC2: no se persisten filas");
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    // ── AC3 reimportar retira ausentes ──────────────────────────────────────────────────────────

    [Fact]
    public async Task AC3_ReimportarMismoOtYAnio_RetiraFilasAusentes_YConservaHistorialDelLoteAnterior()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            var first = BuildStandardFile(fixture);
            var firstImportId = await ConfirmFileAsync(client, fixture.OfficeId, first, ct);

            var reduced = OtTariffXlsxBuilder.Valid(
                "Organismo sintetico",
                TariffYear,
                fixture.OfficeCode,
                [StandardRows()[0]]);
            var secondImportId = await ConfirmFileAsync(client, fixture.OfficeId, reduced, ct);
            secondImportId.Should().NotBe(firstImportId);

            (await ScalarAsync<long>(
                    db,
                    """
                    SELECT COUNT(*) FROM admin.transit_office_tariff_rows
                    WHERE transit_office_id = {0} AND tariff_year = {1} AND is_current
                    """,
                    ct,
                    fixture.OfficeId,
                    TariffYear))
                .Should().Be(1);

            (await ScalarAsync<bool>(
                    db,
                    """
                    SELECT is_current FROM admin.transit_office_tariff_rows
                    WHERE transit_office_id = {0} AND tariff_year = {1}
                      AND template_procedure_code = 'CAMBIO_SERVICIO' AND variant = ''
                    ORDER BY created_at DESC
                    LIMIT 1
                    """,
                    ct,
                    fixture.OfficeId,
                    TariffYear))
                .Should().BeFalse("AC3: la fila ausente deja de estar vigente");

            (await ScalarAsync<long>(
                    db,
                    """
                    SELECT COUNT(*) FROM admin.transit_office_tariff_rows
                    WHERE import_id = {0}
                    """,
                    ct,
                    firstImportId))
                .Should().Be(4, "AC3: se conserva el historial del lote anterior");

            (await ScalarAsync<string>(
                    db,
                    "SELECT status FROM admin.transit_office_tariff_imports WHERE id = {0}",
                    ct,
                    firstImportId))
                .Should().Be("confirmed");

            (await ScalarAsync<int>(
                    db,
                    "SELECT retired_count FROM admin.transit_office_tariff_imports WHERE id = {0}",
                    ct,
                    secondImportId))
                .Should().Be(3);

            var history = await client.GetAsync(ImportsPath(fixture.OfficeId), ct);
            history.StatusCode.Should().Be(HttpStatusCode.OK, await history.Content.ReadAsStringAsync(ct));
            using var historyDoc = JsonDocument.Parse(await history.Content.ReadAsStringAsync(ct));
            var ids = ImportItems(historyDoc.RootElement).Select(e => e.GetProperty("id").GetGuid()).ToList();
            ids.Should().Contain(firstImportId);
            ids.Should().Contain(secondImportId);
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    // ── Soporte ─────────────────────────────────────────────────────────────────────────────────

    private static string PreviewPath(Guid officeId) =>
        $"/api/v1/admin/transit-offices/{officeId}/tariffs/{TariffYear}/imports/preview";

    private static string ConfirmPath(Guid officeId, Guid importId) =>
        $"/api/v1/admin/transit-offices/{officeId}/tariffs/{TariffYear}/imports/{importId}/confirm";

    private static string ImportsPath(Guid officeId) =>
        $"/api/v1/admin/transit-offices/{officeId}/tariffs/{TariffYear}/imports";

    private static IReadOnlyList<string[]> StandardRows() =>
    [
        OtTariffXlsxBuilder.BaseRow(
            "MATRICULA_INICIAL",
            "Matricula inicial sintetica",
            "",
            "CARRO",
            "Matricula carro documento",
            "MATRICULA_NUEVA",
            "100000",
            "50000",
            "29000",
            "279000",
            "179000",
            "OK",
            "fila 2",
            "Observacion sintetica"),
        OtTariffXlsxBuilder.BaseRow(
            "CAMBIO_SERVICIO",
            "Cambio de servicio sintetico",
            "",
            "MOTO",
            "Cambio servicio moto",
            "SIN TIPO ACTIVO",
            "NO APLICA",
            "NO APLICA",
            "NO APLICA",
            "80000",
            "0",
            "SIN DESGLOSE",
            "3",
            ""),
        OtTariffXlsxBuilder.BaseRow(
            "MATRICULA_INICIAL",
            "Matricula inicial sintetica",
            "Vehiculo electrico",
            "CARRO",
            "Electrico",
            "VARIANTE",
            "NO APLICA",
            "NO APLICA",
            "NO APLICA",
            "226400",
            "0",
            "SIN DESGLOSE",
            "4",
            ""),
        OtTariffXlsxBuilder.BaseRow(
            "MATRICULA_INICIAL",
            "Matricula inicial sintetica",
            "Tricimoto o ciclomotor",
            "MOTO",
            "Tricimoto",
            "VARIANTE",
            "NO APLICA",
            "NO APLICA",
            "NO APLICA",
            "0",
            "0",
            "TOTAL EN CERO",
            "5",
            ""),
    ];

    private static byte[] BuildStandardFile(OfficeFixture fixture) =>
        OtTariffXlsxBuilder.Valid("Organismo sintetico", TariffYear, fixture.OfficeCode, StandardRows());

    private async Task<Guid> ConfirmFileAsync(HttpClient client, Guid officeId, byte[] xlsx, CancellationToken ct)
    {
        var preview = await PreviewAsync(client, officeId, xlsx, "tarifas-sintetico.xlsx", ct);
        preview.StatusCode.Should().Be(HttpStatusCode.OK, await preview.Content.ReadAsStringAsync(ct));
        using var previewDoc = JsonDocument.Parse(await preview.Content.ReadAsStringAsync(ct));
        var importId = previewDoc.RootElement.GetProperty("importId").GetGuid();

        var confirm = await client.PostAsync(ConfirmPath(officeId, importId), content: null, ct);
        confirm.StatusCode.Should().Be(HttpStatusCode.OK, await confirm.Content.ReadAsStringAsync(ct));
        return importId;
    }

    private static async Task<HttpResponseMessage> PreviewAsync(
        HttpClient client,
        Guid officeId,
        byte[] xlsx,
        string filename,
        CancellationToken ct)
    {
        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(xlsx);
        file.Headers.ContentType = new MediaTypeHeaderValue(SpreadsheetMimetype);
        content.Add(file, "file", filename);
        return await client.PostAsync(PreviewPath(officeId), content, ct);
    }

    private async Task<OfficeFixture> ArrangeOfficeAsync(FlitDbContext db, CancellationToken ct)
    {
        var officeId = Guid.NewGuid();
        var suffix = UniqueSuffix();
        var code = "T" + suffix;
        await ExecuteAsync(
            db,
            """
            INSERT INTO admin.company_tariff_years (year)
            VALUES ({0})
            ON CONFLICT (year) DO NOTHING
            """,
            ct,
            TariffYear);
        await ExecuteAsync(
            db,
            """
            INSERT INTO catalogs.transit_offices (id, code, name, department_code, city_code, city_name, department_name)
            VALUES ({0}, {1}, {2}, '99', '999', 'Municipio de prueba', 'Departamento de prueba')
            """,
            ct,
            officeId,
            code,
            "Organismo prueba 15293 " + suffix);
        return new OfficeFixture(officeId, code);
    }

    private static async Task CleanupOfficeAsync(FlitDbContext db, OfficeFixture fixture, CancellationToken ct)
    {
        await ExecuteAsync(db, "DELETE FROM admin.transit_office_tariff_rows WHERE transit_office_id = {0}", ct, fixture.OfficeId);
        await ExecuteAsync(db, "DELETE FROM admin.transit_office_tariff_imports WHERE transit_office_id = {0}", ct, fixture.OfficeId);
        await ExecuteAsync(db, "DELETE FROM admin.transit_office_year_settings WHERE transit_office_id = {0}", ct, fixture.OfficeId);
        await ExecuteAsync(db, "DELETE FROM catalogs.transit_offices WHERE id = {0}", ct, fixture.OfficeId);
    }

    private static async Task<long> CountRowsAsync(FlitDbContext db, Guid officeId, CancellationToken ct) =>
        await ScalarAsync<long>(
            db,
            "SELECT COUNT(*) FROM admin.transit_office_tariff_rows WHERE transit_office_id = {0}",
            ct,
            officeId);

    private static async Task<TariffRowSnapshot> LoadCurrentRowAsync(
        FlitDbContext db,
        Guid officeId,
        string procedureCode,
        string variant,
        string classCode,
        CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
            await connection.OpenAsync(ct);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT r.procedure_name, r.variant, r.document_name, r.flit_type_raw, r.procedure_type_id,
                   r.organism_rights_cop, r.ministry_rights_cop, r.runt_rights_cop, r.cupl_cop,
                   r.total_cop, r.concepts_sum_cop, r.control_status, r.source_page, r.observation, r.import_id
            FROM admin.transit_office_tariff_rows r
            JOIN catalogs.vehicle_tariff_classes c ON c.id = r.vehicle_tariff_class_id
            WHERE r.transit_office_id = @office
              AND r.tariff_year = @year
              AND r.is_current
              AND r.template_procedure_code = @code
              AND r.variant = @variant
              AND c.code = @class
            """;
        AddParam(cmd, "office", officeId);
        AddParam(cmd, "year", TariffYear);
        AddParam(cmd, "code", procedureCode);
        AddParam(cmd, "variant", variant);
        AddParam(cmd, "class", classCode);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        (await reader.ReadAsync(ct)).Should().BeTrue($"debe existir la fila vigente {procedureCode}/{variant}/{classCode}");
        return new TariffRowSnapshot(
            reader.IsDBNull(0) ? null : reader.GetString(0),
            reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetGuid(4),
            reader.IsDBNull(5) ? null : reader.GetInt64(5),
            reader.IsDBNull(6) ? null : reader.GetInt64(6),
            reader.IsDBNull(7) ? null : reader.GetInt64(7),
            reader.IsDBNull(8) ? null : reader.GetInt64(8),
            reader.IsDBNull(9) ? null : reader.GetInt64(9),
            reader.IsDBNull(10) ? null : reader.GetInt64(10),
            reader.GetString(11),
            reader.IsDBNull(12) ? null : reader.GetString(12),
            reader.IsDBNull(13) ? null : reader.GetString(13),
            reader.IsDBNull(14) ? null : reader.GetGuid(14));
    }

    private static List<string> ReadHeaderRow(SpreadsheetDocument doc)
    {
        var workbookPart = doc.WorkbookPart!;
        var sheet = workbookPart.Workbook.Descendants<Sheet>().Single();
        var worksheet = ((WorksheetPart)workbookPart.GetPartById(sheet.Id!.Value!)).Worksheet;
        var shared = workbookPart.SharedStringTablePart?.SharedStringTable
            .Elements<SharedStringItem>().Select(x => x.InnerText).ToList();
        var header = worksheet.Descendants<Row>().First(r => r.RowIndex?.Value == 4);
        return header.Elements<Cell>().Select(c => CellText(c, shared)).ToList();
    }

    private static string CellText(Cell cell, List<string>? shared)
    {
        if (cell.DataType?.Value == CellValues.SharedString && shared is not null
            && int.TryParse(cell.CellValue?.Text, out var index) && index >= 0 && index < shared.Count)
        {
            return shared[index];
        }

        if (cell.DataType?.Value == CellValues.InlineString)
            return cell.InlineString?.InnerText ?? string.Empty;

        return cell.CellValue?.Text ?? cell.InnerText ?? string.Empty;
    }

    private HttpClient SuperAdminClient() => ClientWith(TestTokenFactory.CreateToken("SuperAdmin"));

    private HttpClient ClientWith(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static IEnumerable<JsonElement> ImportItems(JsonElement root) =>
        root.ValueKind == JsonValueKind.Array
            ? root.EnumerateArray()
            : root.GetProperty("items").EnumerateArray();

    private async Task<DbScope> OpenDbAsync(CancellationToken ct)
    {
        var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FlitDbContext>();
        await db.Database.OpenConnectionAsync(ct);
        return new DbScope(scope, db);
    }

    private static string UniqueSuffix() => Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private static async Task ExecuteAsync(FlitDbContext db, string sql, CancellationToken ct, params object[] args) =>
        await db.Database.ExecuteSqlRawAsync(sql, args, ct);

    private static async Task<T> ScalarAsync<T>(FlitDbContext db, string sql, CancellationToken ct, params object[] args)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
            await connection.OpenAsync(ct);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = BindParameters(cmd, sql, args);

        var result = await cmd.ExecuteScalarAsync(ct);
        if (result is null or DBNull)
            throw new InvalidOperationException("La consulta no devolvió valor: " + sql);
        if (result is T typed)
            return typed;
        if (typeof(T) == typeof(Guid))
            return (T)(object)(result is Guid g ? g : Guid.Parse(result.ToString()!));
        if (typeof(T) == typeof(int) && result is long l)
            return (T)(object)(int)l;
        if (typeof(T) == typeof(bool) && result is bool b)
            return (T)(object)b;
        return (T)Convert.ChangeType(result, typeof(T));
    }

    private static string BindParameters(System.Data.Common.DbCommand cmd, string sql, object[] args)
    {
        var result = sql;
        for (var i = 0; i < args.Length; i++)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = "p" + i;
            p.Value = args[i] ?? DBNull.Value;
            cmd.Parameters.Add(p);
            result = result.Replace("{" + i + "}", "@p" + i, StringComparison.Ordinal);
        }

        return result;
    }

    private static void AddParam(System.Data.Common.DbCommand cmd, string name, object value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value;
        cmd.Parameters.Add(p);
    }

    private sealed record OfficeFixture(Guid OfficeId, string OfficeCode);

    private sealed record TariffRowSnapshot(
        string? ProcedureName,
        string Variant,
        string? DocumentName,
        string FlitTypeRaw,
        Guid? ProcedureTypeId,
        long? OrganismRightsCop,
        long? MinistryRightsCop,
        long? RuntRightsCop,
        long? CuplCop,
        long? TotalCop,
        long? ConceptsSumCop,
        string ControlStatus,
        string? SourcePage,
        string? Observation,
        Guid? ImportId);

    private sealed class DbScope : IAsyncDisposable
    {
        private readonly IServiceScope _scope;
        public FlitDbContext Db { get; }

        public DbScope(IServiceScope scope, FlitDbContext db)
        {
            _scope = scope;
            Db = db;
        }

        public static implicit operator FlitDbContext(DbScope scope) => scope.Db;

        public async ValueTask DisposeAsync()
        {
            await Db.Database.CloseConnectionAsync();
            _scope.Dispose();
        }
    }
}
