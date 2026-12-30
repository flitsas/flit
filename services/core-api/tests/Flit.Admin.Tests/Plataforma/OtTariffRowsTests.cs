using System.Data;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Admin.Domain.Plataforma.OtTariff;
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
/// HU #15294 — Super Admin consulta filas vigentes del tarifario OT, corrige TOTAL
/// y el lookup interno entrega solo la fila base cotizable.
/// No lee ni escribe <c>admin.persona_natural_tariffs</c>. Autorización: solo <c>SuperAdminPolicy</c>.
/// Año 2094 para no chocar con HU #15293 (2093).
/// </summary>
public sealed class OtTariffRowsTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const short TariffYear = 2094;
    private const short MissingYear = 2095;
    private const long BaseTotalCop = 279_000;
    private const long SinDesgloseTotalCop = 150_000;
    private const long CorrectedTotalCop = 185_000;

    private readonly WebApplicationFactory<Program> _factory;

    public OtTariffRowsTests(WebApplicationFactory<Program> factory) => _factory = factory;

    // ── AC1 positivo ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC1_Get_ListaFilasVigentes_21ColumnasControlVariantesYSinTipoActivo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        var captura = new CapturaSql();
        await using var factory = CotizacionTestSupport.ConInterceptores(_factory, captura);
        using var client = CotizacionTestSupport.Cliente(factory, TestTokenFactory.CreateToken("SuperAdmin"));
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            await SeedListingRowsAsync(db, fixture, ct);
            await ExecuteAsync(
                db,
                """
                INSERT INTO admin.transit_office_year_settings (tariff_year, transit_office_id, charges_tax_or_semaforizacion)
                VALUES ({0}, {1}, true)
                """,
                ct,
                TariffYear,
                fixture.OfficeId);

            var response = await client.GetAsync(RowsPath(fixture.OfficeId), ct);
            response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root = doc.RootElement;
            root.GetProperty("year").GetInt32().Should().Be(TariffYear);
            root.GetProperty("transitOfficeId").GetGuid().Should().Be(fixture.OfficeId);
            root.GetProperty("chargesTaxOrSemaforizacion").GetBoolean().Should().BeTrue();

            var items = RowItems(root).ToList();
            items.Should().HaveCount(4, "AC1: GET lista las filas vigentes, incluidas variantes y SIN TIPO ACTIVO");

            var baseRow = items.Single(e =>
                e.GetProperty("templateProcedureCode").GetString() == "MATRICULA_INICIAL"
                && e.GetProperty("variant").GetString() == ""
                && e.GetProperty("vehicleClassCode").GetString() == "CARRO");
            AssertTwentyOneColumnsPlusControl(baseRow);
            baseRow.GetProperty("flitTypeRaw").GetString().Should().Be("MATRICULA_NUEVA");
            baseRow.GetProperty("totalCop").GetInt64().Should().Be(BaseTotalCop);
            baseRow.GetProperty("controlStatus").GetString().Should().Be("OK");
            baseRow.GetProperty("procedureName").GetString().Should().Be("Matricula inicial sintetica");
            baseRow.GetProperty("documentName").GetString().Should().Be("Matricula carro documento");
            baseRow.GetProperty("organismRightsCop").GetInt64().Should().Be(100_000);
            baseRow.GetProperty("sourcePage").GetString().Should().Be("fila 2");
            baseRow.GetProperty("observation").GetString().Should().Be("Observacion sintetica");

            items.Should().Contain(e =>
                e.GetProperty("flitTypeRaw").GetString() == "SIN TIPO ACTIVO"
                && e.GetProperty("templateProcedureCode").GetString() == "CAMBIO_SERVICIO");
            items.Should().Contain(e =>
                e.GetProperty("flitTypeRaw").GetString() == "VARIANTE"
                && e.GetProperty("variant").GetString() == "Vehiculo electrico");
            items.Should().Contain(e =>
                e.GetProperty("variant").GetString() == "Bloque 1 del PDF");

            captura.Sql.Should().Contain(q => q.Contains("transit_office_tariff_rows", StringComparison.Ordinal));
            captura.Sql.Should().NotContain(q => q.Contains("persona_natural_tariffs", StringComparison.Ordinal));
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    [Fact]
    public async Task AC1_Lookup_FilaBaseConTotalMayorQueCero_DevuelveElTotal()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            var ids = await SeedLookupCatalogAsync(db, fixture, ct);
            await InsertRowAsync(
                db,
                fixture.OfficeId,
                "MATRICULA_INICIAL",
                "Matricula inicial sintetica",
                "",
                ids.CarroClassId,
                "MATRICULA_NUEVA",
                ids.MatriculaTypeId,
                BaseTotalCop,
                "OK",
                organismRights: 100_000,
                ct);

            var quote = await LookupAsync(fixture.OfficeId, TariffYear, ids.MatriculaTypeId, ids.CarroClassId, ct);
            quote.Should().NotBeNull("AC1: hay fila base cotizable");
            quote!.TotalCop.Should().Be(BaseTotalCop, "AC1: el rubro organismo es el TOTAL de la fila base");
            quote.ProcedureTypeId.Should().Be(ids.MatriculaTypeId);
            quote.VehicleTariffClassId.Should().Be(ids.CarroClassId);
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    [Fact]
    public async Task AC1_Lookup_SinDesgloseConTotalMayorQueCero_CotizaConTotal()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            var ids = await SeedLookupCatalogAsync(db, fixture, ct);
            await InsertRowAsync(
                db,
                fixture.OfficeId,
                "MATRICULA_INICIAL",
                "Matricula inicial sintetica",
                "",
                ids.CarroClassId,
                "MATRICULA_NUEVA",
                ids.MatriculaTypeId,
                SinDesgloseTotalCop,
                "SIN DESGLOSE",
                organismRights: null,
                ct);

            var quote = await LookupAsync(fixture.OfficeId, TariffYear, ids.MatriculaTypeId, ids.CarroClassId, ct);
            quote.Should().NotBeNull("AC1: SIN DESGLOSE con TOTAL > 0 y fila base cotiza");
            quote!.TotalCop.Should().Be(SinDesgloseTotalCop);
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    [Fact]
    public async Task AC1_RutasDeFilas_ExigenSuperAdminPolicy()
    {
        var ct = TestContext.Current.CancellationToken;
        var rutas = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e =>
            {
                var raw = e.RoutePattern.RawText ?? string.Empty;
                return raw.Contains("/tariffs/{year:int}", StringComparison.Ordinal)
                    && !raw.Contains("/imports", StringComparison.Ordinal)
                    && !raw.Contains("/settings", StringComparison.Ordinal);
            })
            .ToList();

        rutas.Should().NotBeEmpty("los endpoints de HU #15294 deben estar mapeados");
        foreach (var ruta in rutas)
        {
            ruta.Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>()
                .Should().Contain(a => a.Policy == AdminAuthorization.SuperAdminPolicy, ruta.RoutePattern.RawText);
        }

        using var gestor = ClientWith(TestTokenFactory.CreateToken("Gerente"));
        (await gestor.GetAsync(RowsPath(Guid.NewGuid()), ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ── AC2 negativo ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC2_Lookup_SinTarifarioDelAnio_NoHayMontoCotizable()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            var ids = await SeedLookupCatalogAsync(db, fixture, ct);
            var quote = await LookupAsync(fixture.OfficeId, MissingYear, ids.MatriculaTypeId, ids.CarroClassId, ct);
            quote.Should().BeNull("AC2: sin tarifario del año no hay monto cotizable");
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    [Fact]
    public async Task AC2_Lookup_SinTipoActivo_NoHayMontoCotizable()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            var ids = await SeedLookupCatalogAsync(db, fixture, ct);
            await InsertRowAsync(
                db,
                fixture.OfficeId,
                "CAMBIO_SERVICIO",
                "Cambio de servicio sintetico",
                "",
                ids.MotoClassId,
                "SIN TIPO ACTIVO",
                procedureTypeId: null,
                80_000,
                "SIN DESGLOSE",
                organismRights: null,
                ct);

            var quote = await LookupAsync(fixture.OfficeId, TariffYear, ids.MatriculaTypeId, ids.MotoClassId, ct);
            quote.Should().BeNull("AC2: SIN TIPO ACTIVO se lista y no se cotiza");
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    [Fact]
    public async Task AC2_Lookup_FilaConVariante_NoHayMontoCotizable()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            var ids = await SeedLookupCatalogAsync(db, fixture, ct);
            await InsertRowAsync(
                db,
                fixture.OfficeId,
                "MATRICULA_INICIAL",
                "Matricula inicial sintetica",
                "Vehiculo electrico",
                ids.CarroClassId,
                "VARIANTE",
                procedureTypeId: null,
                226_400,
                "SIN DESGLOSE",
                organismRights: null,
                ct);
            await InsertRowAsync(
                db,
                fixture.OfficeId,
                "MATRICULA_INICIAL",
                "Matricula inicial sintetica",
                "Bloque 1 del PDF",
                ids.CarroClassId,
                "VARIANTE",
                procedureTypeId: null,
                190_000,
                "SIN DESGLOSE",
                organismRights: null,
                ct);

            var quote = await LookupAsync(fixture.OfficeId, TariffYear, ids.MatriculaTypeId, ids.CarroClassId, ct);
            quote.Should().BeNull("AC2: VARIANTE y bloques PDF no entran al lookup");
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    [Fact]
    public async Task AC2_Lookup_TotalCeroOVacio_NoHayMontoCotizable()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            var ids = await SeedLookupCatalogAsync(db, fixture, ct);
            await InsertRowAsync(
                db,
                fixture.OfficeId,
                "MATRICULA_INICIAL",
                "Matricula inicial sintetica",
                "",
                ids.CarroClassId,
                "MATRICULA_NUEVA",
                ids.MatriculaTypeId,
                0,
                "TOTAL EN CERO",
                organismRights: 100_000,
                ct);

            var cero = await LookupAsync(fixture.OfficeId, TariffYear, ids.MatriculaTypeId, ids.CarroClassId, ct);
            cero.Should().BeNull("AC2: TOTAL 0 no es cotizable");

            await ExecuteAsync(
                db,
                """
                UPDATE admin.transit_office_tariff_rows
                SET total_cop = NULL, control_status = 'FALTA TOTAL'
                WHERE transit_office_id = {0} AND tariff_year = {1} AND is_current
                """,
                ct,
                fixture.OfficeId,
                TariffYear);

            var vacio = await LookupAsync(fixture.OfficeId, TariffYear, ids.MatriculaTypeId, ids.CarroClassId, ct);
            vacio.Should().BeNull("AC2: TOTAL vacío no es cotizable");
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    [Fact]
    public async Task AC2_Lookup_TipoDeTramiteInactivo_NoHayMontoCotizable()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        var fixture = await ArrangeOfficeAsync(db, ct);
        var inactiveTypeId = Guid.NewGuid();
        var inactiveCode = "T15294_" + UniqueSuffix();

        try
        {
            var ids = await SeedLookupCatalogAsync(db, fixture, ct);
            await db.Db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO tramites.procedure_types (id, code, name, family, version, gate_profile, publication_status, published_at, is_active, wizard_enabled, created_at)
                VALUES ({inactiveTypeId}, {inactiveCode}, {"Tipo inactivo 15294 " + inactiveCode}, 'TRASPASO', 1, {"{}"}::jsonb, 'published', now(), false, true, now())
                """,
                ct);

            await InsertRowAsync(
                db,
                fixture.OfficeId,
                "MATRICULA_INICIAL",
                "Matricula inicial sintetica",
                "",
                ids.CarroClassId,
                inactiveCode,
                inactiveTypeId,
                BaseTotalCop,
                "OK",
                organismRights: 100_000,
                ct);

            var quote = await LookupAsync(fixture.OfficeId, TariffYear, inactiveTypeId, ids.CarroClassId, ct);
            quote.Should().BeNull("AC2: tipo de trámite inactivo no cotiza");
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
            await ExecuteAsync(db, "DELETE FROM tramites.procedure_types WHERE id = {0}", ct, inactiveTypeId);
        }
    }

    // ── AC3 Super Admin corrige TOTAL ───────────────────────────────────────────────────────────

    [Fact]
    public async Task AC3_SuperAdmin_CorrigeTotalCero_DejaFilaCotizable()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            var ids = await SeedLookupCatalogAsync(db, fixture, ct);
            var rowId = await InsertRowAsync(
                db,
                fixture.OfficeId,
                "MATRICULA_INICIAL",
                "Matricula inicial sintetica",
                "",
                ids.CarroClassId,
                "MATRICULA_NUEVA",
                ids.MatriculaTypeId,
                0,
                "TOTAL EN CERO",
                organismRights: 100_000,
                ct);

            (await LookupAsync(fixture.OfficeId, TariffYear, ids.MatriculaTypeId, ids.CarroClassId, ct))
                .Should().BeNull("AC3: TOTAL 0 aún no cotiza");

            var rowVersion = await ScalarAsync<long>(
                db,
                "SELECT row_version FROM admin.transit_office_tariff_rows WHERE id = {0}",
                ct,
                rowId);

            var patch = await client.PatchAsJsonAsync(
                RowPatchPath(fixture.OfficeId, rowId),
                new { totalCop = CorrectedTotalCop, rowVersion },
                ct);
            patch.StatusCode.Should().Be(HttpStatusCode.OK, await patch.Content.ReadAsStringAsync(ct));

            using var patchDoc = JsonDocument.Parse(await patch.Content.ReadAsStringAsync(ct));
            patchDoc.RootElement.GetProperty("totalCop").GetInt64().Should().Be(CorrectedTotalCop);
            patchDoc.RootElement.GetProperty("id").GetGuid().Should().Be(rowId);

            (await ScalarAsync<long>(
                    db,
                    "SELECT total_cop FROM admin.transit_office_tariff_rows WHERE id = {0}",
                    ct,
                    rowId))
                .Should().Be(CorrectedTotalCop);

            var quote = await LookupAsync(fixture.OfficeId, TariffYear, ids.MatriculaTypeId, ids.CarroClassId, ct);
            quote.Should().NotBeNull("AC3: si queda cotizable, entra al lookup");
            quote!.TotalCop.Should().Be(CorrectedTotalCop);
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    [Fact]
    public async Task AC3_SuperAdmin_CorrigeTotalVacio_DejaFilaCotizable()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            var ids = await SeedLookupCatalogAsync(db, fixture, ct);
            var rowId = await InsertRowAsync(
                db,
                fixture.OfficeId,
                "MATRICULA_INICIAL",
                "Matricula inicial sintetica",
                "",
                ids.CarroClassId,
                "MATRICULA_NUEVA",
                ids.MatriculaTypeId,
                totalCop: null,
                "FALTA TOTAL",
                organismRights: 100_000,
                ct);

            var rowVersion = await ScalarAsync<long>(
                db,
                "SELECT row_version FROM admin.transit_office_tariff_rows WHERE id = {0}",
                ct,
                rowId);

            var patch = await client.PatchAsJsonAsync(
                RowPatchPath(fixture.OfficeId, rowId),
                new { totalCop = CorrectedTotalCop, rowVersion },
                ct);
            patch.StatusCode.Should().Be(HttpStatusCode.OK, await patch.Content.ReadAsStringAsync(ct));

            var quote = await LookupAsync(fixture.OfficeId, TariffYear, ids.MatriculaTypeId, ids.CarroClassId, ct);
            quote.Should().NotBeNull("AC3: TOTAL vacío corregido a valor > 0 queda cotizable");
            quote!.TotalCop.Should().Be(CorrectedTotalCop);
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    [Fact]
    public async Task AC3_NoSuperAdmin_PatchTotal_403_YGestorNoPuedeEscribir()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            var ids = await SeedLookupCatalogAsync(db, fixture, ct);
            var rowId = await InsertRowAsync(
                db,
                fixture.OfficeId,
                "MATRICULA_INICIAL",
                "Matricula inicial sintetica",
                "",
                ids.CarroClassId,
                "MATRICULA_NUEVA",
                ids.MatriculaTypeId,
                0,
                "TOTAL EN CERO",
                organismRights: 100_000,
                ct);

            using var gerente = ClientWith(TestTokenFactory.CreateToken("Gerente"));
            using var operador = ClientWith(TestTokenFactory.CreateToken("Operador"));
            var body = new { totalCop = CorrectedTotalCop, rowVersion = 0L };

            (await gerente.PatchAsJsonAsync(RowPatchPath(fixture.OfficeId, rowId), body, ct))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden, "AC3: no-SuperAdmin recibe 403 en PATCH");
            (await operador.PatchAsJsonAsync(RowPatchPath(fixture.OfficeId, rowId), body, ct))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden, "AC3: el gestor del trámite no puede escribir el TOTAL");

            (await ScalarAsync<long>(
                    db,
                    "SELECT COALESCE(total_cop, -1) FROM admin.transit_office_tariff_rows WHERE id = {0}",
                    ct,
                    rowId))
                .Should().Be(0, "AC3: el TOTAL no cambia si el gestor intenta escribirlo");

            var writeRoutes = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                .Where(e =>
                {
                    var raw = e.RoutePattern.RawText ?? string.Empty;
                    var methods = e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [];
                    return raw.Contains("/tariffs/", StringComparison.Ordinal)
                        && raw.Contains("/rows/", StringComparison.Ordinal)
                        && methods.Any(m => m is "PATCH" or "PUT" or "POST");
                })
                .ToList();
            writeRoutes.Should().NotBeEmpty("el PATCH de TOTAL debe existir y ser solo Super Admin");
            foreach (var ruta in writeRoutes)
            {
                ruta.Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>()
                    .Should().Contain(a => a.Policy == AdminAuthorization.SuperAdminPolicy, ruta.RoutePattern.RawText);
            }
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    // ── Correcciones de la revisión y de seguridad ──────────────────────────────────────────────

    [Fact]
    public async Task CR2_DosPatchSeguidos_ConElRowVersionDeLaRespuesta_NoChocan()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            var rowId = await SeedBaseRowAsync(db, fixture, ct);
            var first = await client.PatchAsJsonAsync(
                RowPatchPath(fixture.OfficeId, rowId), new { totalCop = 1_000, rowVersion = 0L }, ct);
            first.StatusCode.Should().Be(HttpStatusCode.OK, await first.Content.ReadAsStringAsync(ct));
            using var doc = JsonDocument.Parse(await first.Content.ReadAsStringAsync(ct));
            var devuelto = doc.RootElement.GetProperty("rowVersion").GetInt64();
            devuelto.Should().Be(
                await ScalarAsync<long>(db, "SELECT row_version FROM admin.transit_office_tariff_rows WHERE id = {0}", ct, rowId),
                "CR-2: la respuesta lleva la versión posterior al trigger");

            var second = await client.PatchAsJsonAsync(
                RowPatchPath(fixture.OfficeId, rowId), new { totalCop = 2_000, rowVersion = devuelto }, ct);
            second.StatusCode.Should().Be(HttpStatusCode.OK, await second.Content.ReadAsStringAsync(ct));
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    [Fact]
    public async Task HU15316_Patch_CalculaElControlYElOrigen_YSiNoCambiaNoEscribe()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            var rowId = await SeedBaseRowAsync(db, fixture, ct);
            var suma = await ScalarAsync<long>(
                db, "SELECT organism_rights_cop FROM admin.transit_office_tariff_rows WHERE id = {0}", ct, rowId);

            (await CorregirAsync(suma + 3, 0)).Should().Be($"REVISAR {suma} import_edited 1");
            (await CorregirAsync(suma + 2, 1)).Should().Be($"OK {suma} import_edited 2");
            (await CorregirAsync(suma + 2, 2)).Should().Be($"OK {suma} import_edited 2", "el mismo total no escribe");
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.PatchAsJsonAsync(
                    RowPatchPath(fixture.OfficeId, rowId), new { totalCop = suma + 2, rowVersion = 1L }, ct),
                HttpStatusCode.Conflict, "conflicto_concurrencia", ct);

            async Task<string> CorregirAsync(long total, long rowVersion)
            {
                var response = await client.PatchAsJsonAsync(
                    RowPatchPath(fixture.OfficeId, rowId), new { totalCop = total, rowVersion }, ct);
                response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
                return await ScalarAsync<string>(
                    db,
                    "SELECT concat_ws(' ', control_status, concepts_sum_cop, origin, row_version) FROM admin.transit_office_tariff_rows WHERE id = {0}",
                    ct,
                    rowId);
            }
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    [Fact]
    public async Task CR10_PatchConRowVersionViejo_409_YNoCambiaElTotal()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            var rowId = await SeedBaseRowAsync(db, fixture, ct);
            (await client.PatchAsJsonAsync(
                    RowPatchPath(fixture.OfficeId, rowId), new { totalCop = 1_000, rowVersion = 0L }, ct))
                .StatusCode.Should().Be(HttpStatusCode.OK);

            await CotizacionTestSupport.EsperarErrorAsync(
                await client.PatchAsJsonAsync(
                    RowPatchPath(fixture.OfficeId, rowId), new { totalCop = 9_999, rowVersion = 0L }, ct),
                HttpStatusCode.Conflict, "conflicto_concurrencia", ct);
            (await TotalAsync(db, rowId, ct)).Should().Be(1_000);
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    [Theory]
    [InlineData(1_000_000_000_000)]
    [InlineData(long.MaxValue)]
    public async Task C5_PatchPorEncimaDelMaximo_422_YElMaximoSeAcepta(long excedido)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            var rowId = await SeedBaseRowAsync(db, fixture, ct);
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.PatchAsJsonAsync(
                    RowPatchPath(fixture.OfficeId, rowId), new { totalCop = excedido, rowVersion = 0L }, ct),
                HttpStatusCode.UnprocessableEntity, "total_invalido", ct);
            (await TotalAsync(db, rowId, ct)).Should().Be(BaseTotalCop);

            var maximo = await client.PatchAsJsonAsync(
                RowPatchPath(fixture.OfficeId, rowId), new { totalCop = 999_999_999_999, rowVersion = 0L }, ct);
            maximo.StatusCode.Should().Be(HttpStatusCode.OK, await maximo.Content.ReadAsStringAsync(ct));
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    [Fact]
    public async Task C4_PatchSinActorValido_401_YNoCambiaElTotal()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        var fixture = await ArrangeOfficeAsync(db, ct);

        try
        {
            var rowId = await SeedBaseRowAsync(db, fixture, ct);
            foreach (var sub in CotizacionTestSupport.SubsSinActor)
            {
                using var client = ClientWith(CotizacionTestSupport.TokenConSub("SuperAdmin", sub));
                await CotizacionTestSupport.EsperarErrorAsync(
                    await client.PatchAsJsonAsync(
                        RowPatchPath(fixture.OfficeId, rowId), new { totalCop = 1, rowVersion = 0L }, ct),
                    HttpStatusCode.Unauthorized, "actor_requerido", ct);
            }

            (await TotalAsync(db, rowId, ct)).Should().Be(BaseTotalCop);
        }
        finally
        {
            await CleanupOfficeAsync(db, fixture, ct);
        }
    }

    [Fact]
    public async Task SP10_FilaDeOtroOrganismoDeOtroAnioODeUnPreview_404_YQuedaIgual()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        var a = await ArrangeOfficeAsync(db, ct);
        var b = await ArrangeOfficeAsync(db, ct);
        await ExecuteAsync(
            db, "INSERT INTO admin.company_tariff_years (year) VALUES (2093) ON CONFLICT (year) DO NOTHING", ct);

        try
        {
            var rowId = await SeedBaseRowAsync(db, a, ct);
            var body = new { totalCop = 1, rowVersion = 0L };
            string[] rutas =
            [
                RowPatchPath(b.OfficeId, rowId),
                $"/api/v1/admin/transit-offices/{a.OfficeId}/tariffs/2093/rows/{rowId}",
            ];
            foreach (var ruta in rutas)
                await CotizacionTestSupport.EsperarErrorAsync(
                    await client.PatchAsJsonAsync(ruta, body, ct), HttpStatusCode.NotFound, "fila_no_encontrada", ct);

            using var deB = JsonDocument.Parse(await client.GetStringAsync(RowsPath(b.OfficeId), ct));
            RowItems(deB.RootElement).Should().BeEmpty("el listado de B no muestra filas de A");

            await ExecuteAsync(db, "UPDATE admin.transit_office_tariff_rows SET is_current = false WHERE id = {0}", ct, rowId);
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.PatchAsJsonAsync(RowPatchPath(a.OfficeId, rowId), body, ct),
                HttpStatusCode.NotFound, "fila_no_encontrada", ct);
            (await TotalAsync(db, rowId, ct)).Should().Be(BaseTotalCop);
        }
        finally
        {
            await CleanupOfficeAsync(db, a, ct);
            await CleanupOfficeAsync(db, b, ct);
        }
    }

    [Fact]
    public async Task SP9_TodaRutaDelTarifario_ExigeSuperAdmin_403OtrosRoles_401SinToken()
    {
        var ct = TestContext.Current.CancellationToken;
        var rutas = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => (e.RoutePattern.RawText ?? string.Empty) is var raw
                && (raw.Contains("/tariffs/{year", StringComparison.Ordinal)
                    || raw.Contains("ot-tariff", StringComparison.Ordinal)
                    || raw.Contains("company-tariff-years", StringComparison.Ordinal)
                    || raw.Contains("vehicle-tariff-classes", StringComparison.Ordinal)
                    || raw.Contains("vehicle-class-maps", StringComparison.Ordinal)))
            .ToList();
        rutas.Should().HaveCountGreaterThanOrEqualTo(16);

        string?[] tokens =
        [
            null,
            TestTokenFactory.CreateToken("Gerente"),
            TestTokenFactory.CreateToken("Operador"),
            TestTokenFactory.CreateToken("AdminCompany"),
            TestTokenFactory.CreateToken("ot_admin"),
        ];
        foreach (var ruta in rutas)
        {
            ruta.Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>()
                .Should().Contain(a => a.Policy == AdminAuthorization.SuperAdminPolicy, ruta.RoutePattern.RawText);

            var metodo = ruta.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Single();
            var url = System.Text.RegularExpressions.Regex.Replace(
                ruta.RoutePattern.RawText!,
                @"\{(\w+)(:\w+)?\}",
                m => m.Groups[1].Value == "year" ? "2094" : Guid.NewGuid().ToString());
            foreach (var token in tokens)
            {
                using var client = CotizacionTestSupport.Cliente(_factory, token);
                using var request = new HttpRequestMessage(new HttpMethod(metodo), url);
                (await client.SendAsync(request, ct)).StatusCode.Should().Be(
                    token is null ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden, $"{metodo} {url}");
            }
        }
    }

    [Fact]
    public async Task CR9_AnioNoNumerico_404ComoLasRutasHermanas()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = SuperAdminClient();
        (await client.GetAsync($"/api/v1/admin/transit-offices/{Guid.NewGuid()}/tariffs/abc/imports", ct))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync($"/api/v1/admin/transit-offices/{Guid.NewGuid()}/tariffs/abc", ct))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ── Soporte ─────────────────────────────────────────────────────────────────────────────────

    private static async Task<Guid> SeedBaseRowAsync(FlitDbContext db, OfficeFixture fixture, CancellationToken ct)
    {
        var ids = await SeedLookupCatalogAsync(db, fixture, ct);
        return await InsertRowAsync(
            db, fixture.OfficeId, "MATRICULA_INICIAL", "Matricula inicial sintetica", "",
            ids.CarroClassId, "MATRICULA_NUEVA", ids.MatriculaTypeId, BaseTotalCop, "OK", 100_000, ct);
    }

    private static Task<long> TotalAsync(FlitDbContext db, Guid rowId, CancellationToken ct) =>
        ScalarAsync<long>(db, "SELECT total_cop FROM admin.transit_office_tariff_rows WHERE id = {0}", ct, rowId);

    private static string RowsPath(Guid officeId) =>
        $"/api/v1/admin/transit-offices/{officeId}/tariffs/{TariffYear}";

    private static string RowPatchPath(Guid officeId, Guid rowId) =>
        $"/api/v1/admin/transit-offices/{officeId}/tariffs/{TariffYear}/rows/{rowId}";

    private async Task<OtTariffQuoteMatch?> LookupAsync(
        Guid officeId,
        short year,
        Guid procedureTypeId,
        Guid classId,
        CancellationToken ct)
    {
        using var scope = _factory.Services.CreateScope();
        var lookup = scope.ServiceProvider.GetService<IOtTariffQuoteLookup>();
        lookup.Should().NotBeNull("el lookup interno IOtTariffQuoteLookup debe estar registrado para el motor F4a");
        return await lookup!.FindQuotableAsync(officeId, year, procedureTypeId, classId, ct);
    }

    private static void AssertTwentyOneColumnsPlusControl(JsonElement row)
    {
        row.TryGetProperty("templateProcedureCode", out _).Should().BeTrue("CÓDIGO TRÁMITE");
        row.TryGetProperty("procedureName", out _).Should().BeTrue("TRÁMITE");
        row.TryGetProperty("variant", out _).Should().BeTrue("VARIANTE");
        row.TryGetProperty("vehicleClassCode", out _).Should().BeTrue("CLASE");
        row.TryGetProperty("documentName", out _).Should().BeTrue("NOMBRE EN EL DOCUMENTO");
        row.TryGetProperty("flitTypeRaw", out _).Should().BeTrue("TIPO EN FLIT");
        row.TryGetProperty("organismRightsCop", out _).Should().BeTrue("DERECHOS DEL ORGANISMO");
        row.TryGetProperty("ministryRightsCop", out _).Should().BeTrue("DERECHOS MINISTERIO");
        row.TryGetProperty("runtRightsCop", out _).Should().BeTrue("DERECHOS RUNT");
        row.TryGetProperty("cuplCop", out _).Should().BeTrue("CUPL");
        row.TryGetProperty("licenseOrPlateCop", out _).Should().BeTrue("LICENCIA, TARJETA O LÁMINA");
        row.TryGetProperty("plateSpeciesCop", out _).Should().BeTrue("ESPECIE VENAL PLACA");
        row.TryGetProperty("plateIssueCop", out _).Should().BeTrue("EXPEDICIÓN DE PLACA");
        row.TryGetProperty("provisionalPermitCop", out _).Should().BeTrue("PERMISO PROVISIONAL SIN PLACA");
        row.TryGetProperty("taxiStickersCop", out _).Should().BeTrue("AUTOADHESIVOS (TAXI)");
        row.TryGetProperty("operationCardCop", out _).Should().BeTrue("TARJETA DE OPERACIÓN");
        row.TryGetProperty("totalCop", out _).Should().BeTrue("TOTAL");
        row.TryGetProperty("conceptsSumCop", out _).Should().BeTrue("SUMA DE CONCEPTOS");
        row.TryGetProperty("controlStatus", out _).Should().BeTrue("CONTROL");
        row.TryGetProperty("sourcePage", out _).Should().BeTrue("PÁGINA");
        row.TryGetProperty("observation", out _).Should().BeTrue("OBSERVACIÓN");
        row.TryGetProperty("id", out _).Should().BeTrue();
        row.TryGetProperty("rowVersion", out _).Should().BeTrue();
    }

    private async Task SeedListingRowsAsync(FlitDbContext db, OfficeFixture fixture, CancellationToken ct)
    {
        var ids = await SeedLookupCatalogAsync(db, fixture, ct);
        await InsertRowAsync(
            db, fixture.OfficeId, "MATRICULA_INICIAL", "Matricula inicial sintetica", "",
            ids.CarroClassId, "MATRICULA_NUEVA", ids.MatriculaTypeId, BaseTotalCop, "OK", 100_000, ct,
            documentName: "Matricula carro documento", sourcePage: "fila 2", observation: "Observacion sintetica",
            ministryRights: 50_000, runtRights: 29_000, conceptsSum: 179_000);
        await InsertRowAsync(
            db, fixture.OfficeId, "CAMBIO_SERVICIO", "Cambio de servicio sintetico", "",
            ids.MotoClassId, "SIN TIPO ACTIVO", null, 80_000, "SIN DESGLOSE", null, ct);
        await InsertRowAsync(
            db, fixture.OfficeId, "MATRICULA_INICIAL", "Matricula inicial sintetica", "Vehiculo electrico",
            ids.CarroClassId, "VARIANTE", null, 226_400, "SIN DESGLOSE", null, ct);
        await InsertRowAsync(
            db, fixture.OfficeId, "MATRICULA_INICIAL", "Matricula inicial sintetica", "Bloque 1 del PDF",
            ids.CarroClassId, "VARIANTE", null, 190_000, "SIN DESGLOSE", null, ct);
    }

    private static async Task<LookupCatalog> SeedLookupCatalogAsync(
        FlitDbContext db,
        OfficeFixture fixture,
        CancellationToken ct)
    {
        _ = fixture;
        var carro = await ScalarAsync<Guid>(
            db, "SELECT id FROM catalogs.vehicle_tariff_classes WHERE code = {0}", ct, "CARRO");
        var moto = await ScalarAsync<Guid>(
            db, "SELECT id FROM catalogs.vehicle_tariff_classes WHERE code = {0}", ct, "MOTO");
        var matricula = await ScalarAsync<Guid>(
            db,
            "SELECT id FROM tramites.procedure_types WHERE code = {0} AND is_active",
            ct,
            "MATRICULA_NUEVA");
        return new LookupCatalog(carro, moto, matricula);
    }

    private static async Task<Guid> InsertRowAsync(
        FlitDbContext db,
        Guid officeId,
        string templateCode,
        string procedureName,
        string variant,
        Guid classId,
        string flitTypeRaw,
        Guid? procedureTypeId,
        long? totalCop,
        string controlStatus,
        long? organismRights,
        CancellationToken ct,
        string? documentName = null,
        string? sourcePage = null,
        string? observation = null,
        long? ministryRights = null,
        long? runtRights = null,
        long? conceptsSum = null)
    {
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO admin.transit_office_tariff_rows (
                id, tariff_year, transit_office_id, template_procedure_code, procedure_name, variant,
                vehicle_tariff_class_id, document_name, flit_type_raw, procedure_type_id,
                organism_rights_cop, ministry_rights_cop, runt_rights_cop,
                total_cop, concepts_sum_cop, control_status, source_page, observation, is_current)
            VALUES (
                {id}, {TariffYear}, {officeId}, {templateCode}, {procedureName}, {variant},
                {classId}, {documentName}, {flitTypeRaw}, {procedureTypeId},
                {organismRights}, {ministryRights}, {runtRights},
                {totalCop}, {conceptsSum}, {controlStatus}, {sourcePage}, {observation}, true)
            """,
            ct);
        return id;
    }

    private async Task<OfficeFixture> ArrangeOfficeAsync(FlitDbContext db, CancellationToken ct)
    {
        var officeId = Guid.NewGuid();
        var suffix = UniqueSuffix();
        var code = "R" + suffix;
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
            "Organismo prueba 15294 " + suffix);
        return new OfficeFixture(officeId, code);
    }

    private static async Task CleanupOfficeAsync(FlitDbContext db, OfficeFixture fixture, CancellationToken ct)
    {
        await ExecuteAsync(db, "DELETE FROM admin.transit_office_tariff_rows WHERE transit_office_id = {0}", ct, fixture.OfficeId);
        await ExecuteAsync(db, "DELETE FROM admin.transit_office_tariff_imports WHERE transit_office_id = {0}", ct, fixture.OfficeId);
        await ExecuteAsync(db, "DELETE FROM admin.transit_office_year_settings WHERE transit_office_id = {0}", ct, fixture.OfficeId);
        await ExecuteAsync(db, "DELETE FROM catalogs.transit_offices WHERE id = {0}", ct, fixture.OfficeId);
    }

    private HttpClient SuperAdminClient() => ClientWith(TestTokenFactory.CreateToken("SuperAdmin"));

    private HttpClient ClientWith(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static IEnumerable<JsonElement> RowItems(JsonElement root) =>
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
        if (typeof(T) == typeof(long) && result is int i)
            return (T)(object)(long)i;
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

    private sealed record OfficeFixture(Guid OfficeId, string OfficeCode);

    private sealed record LookupCatalog(Guid CarroClassId, Guid MotoClassId, Guid MatriculaTypeId);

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
