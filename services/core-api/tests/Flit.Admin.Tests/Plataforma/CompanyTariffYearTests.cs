using System.Data;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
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
/// HU #15292 — Super Admin crea la cabecera de año tarifario vacía y marca impuesto o
/// semaforización por organismo × año. El año calendario se interpreta en America/Bogota.
/// No lee ni escribe <c>admin.persona_natural_tariffs</c>. Autorización: solo <c>SuperAdminPolicy</c>.
/// </summary>
public sealed class CompanyTariffYearTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string YearsPath = "/api/v1/admin/plataforma/company-tariff-years";
    /// <summary>Año reservado de esta clase: 2093 y 2094 son de las otras, 2095 debe faltar. Nunca un año real.</summary>
    private const short TariffYear = 2096;
    private const string BogotaZone = "America/Bogota";

    private readonly WebApplicationFactory<Program> _factory;

    public CompanyTariffYearTests(WebApplicationFactory<Program> factory) => _factory = factory;

    // ── AC1 positivo ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC1_SuperAdmin_CreaAnio_InsertaCabeceraSinFilasDeTarifario()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        await CleanupYearAsync(db, TariffYear, ct);

        try
        {
            using var client = SuperAdminClient();
            var created = await client.PostAsJsonAsync(YearsPath, new { year = TariffYear }, ct);
            created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(ct));

            using var createdDoc = JsonDocument.Parse(await created.Content.ReadAsStringAsync(ct));
            createdDoc.RootElement.GetProperty("year").GetInt32().Should().Be(TariffYear);

            (await ScalarAsync<short>(db, "SELECT year FROM admin.company_tariff_years WHERE year = {0}", ct, TariffYear))
                .Should().Be(TariffYear);
            (await ScalarAsync<long>(
                    db,
                    "SELECT COUNT(*) FROM admin.transit_office_tariff_rows WHERE tariff_year = {0}",
                    ct,
                    TariffYear))
                .Should().Be(0, "AC1: crear el año inserta solo la cabecera, sin filas de tarifario");

            var list = await client.GetAsync(YearsPath, ct);
            list.StatusCode.Should().Be(HttpStatusCode.OK, await list.Content.ReadAsStringAsync(ct));
            using var listDoc = JsonDocument.Parse(await list.Content.ReadAsStringAsync(ct));
            YearItems(listDoc.RootElement)
                .Should().Contain(e => e.GetProperty("year").GetInt32() == TariffYear);
        }
        finally
        {
            await CleanupYearAsync(db, TariffYear, ct);
        }
    }

    [Fact]
    public async Task AC1_SuperAdmin_MarcaImpuestoOSemaforizacion_PorOrganismoYAnio()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        var officeId = Guid.NewGuid();
        var suffix = UniqueSuffix();
        var settingsPath = $"/api/v1/admin/transit-offices/{officeId}/tariffs/{TariffYear}/settings";

        await CleanupYearAsync(db, TariffYear, ct);
        await ExecuteAsync(
            db,
            """
            INSERT INTO catalogs.transit_offices (id, code, name, department_code, city_code, city_name, department_name)
            VALUES ({0}, {1}, {2}, '99', '999', 'Municipio de prueba', 'Departamento de prueba')
            """,
            ct,
            officeId,
            "CY" + suffix,
            "Organismo prueba 15292 " + suffix);

        try
        {
            var created = await client.PostAsJsonAsync(YearsPath, new { year = TariffYear }, ct);
            created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(ct));

            var marked = await client.PutAsJsonAsync(settingsPath, new { chargesTaxOrSemaforizacion = true }, ct);
            marked.StatusCode.Should().Be(HttpStatusCode.OK, await marked.Content.ReadAsStringAsync(ct));
            using var markedDoc = JsonDocument.Parse(await marked.Content.ReadAsStringAsync(ct));
            markedDoc.RootElement.GetProperty("chargesTaxOrSemaforizacion").GetBoolean().Should().BeTrue();
            markedDoc.RootElement.GetProperty("year").GetInt32().Should().Be(TariffYear);
            markedDoc.RootElement.GetProperty("transitOfficeId").GetGuid().Should().Be(officeId);

            (await ScalarAsync<bool>(
                    db,
                    """
                    SELECT charges_tax_or_semaforizacion
                    FROM admin.transit_office_year_settings
                    WHERE tariff_year = {0} AND transit_office_id = {1}
                    """,
                    ct,
                    TariffYear,
                    officeId))
                .Should().BeTrue();

            var cleared = await client.PutAsJsonAsync(settingsPath, new { chargesTaxOrSemaforizacion = false }, ct);
            cleared.StatusCode.Should().Be(HttpStatusCode.OK, await cleared.Content.ReadAsStringAsync(ct));
            (await ScalarAsync<bool>(
                    db,
                    """
                    SELECT charges_tax_or_semaforizacion
                    FROM admin.transit_office_year_settings
                    WHERE tariff_year = {0} AND transit_office_id = {1}
                    """,
                    ct,
                    TariffYear,
                    officeId))
                .Should().BeFalse();
        }
        finally
        {
            await ExecuteAsync(db, "DELETE FROM admin.transit_office_year_settings WHERE transit_office_id = {0}", ct, officeId);
            await CleanupYearAsync(db, TariffYear, ct);
            await ExecuteAsync(db, "DELETE FROM catalogs.transit_offices WHERE id = {0}", ct, officeId);
        }
    }

    [Fact]
    public async Task AC1_AnioCalendario_SeInterpretaEnAmericaBogota()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = SuperAdminClient();
        var bogotaYear = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-5)).Year;

        var list = await client.GetAsync(YearsPath, ct);
        list.StatusCode.Should().Be(HttpStatusCode.OK, await list.Content.ReadAsStringAsync(ct));

        using var doc = JsonDocument.Parse(await list.Content.ReadAsStringAsync(ct));
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Object, "el listado expone el año calendario de America/Bogota");
        doc.RootElement.GetProperty("timeZone").GetString().Should().Be(BogotaZone);
        doc.RootElement.GetProperty("currentYear").GetInt32().Should().Be(bogotaYear);
    }

    [Fact]
    public async Task AC1_CrearAnioYMarcarFlag_NoLeeNiEscribePersonaNaturalTariffs()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        var captura = new CapturaSql();
        await using var factory = CotizacionTestSupport.ConInterceptores(_factory, captura);
        using var client = CotizacionTestSupport.Cliente(factory, TestTokenFactory.CreateToken("SuperAdmin"));
        var officeId = Guid.NewGuid();
        var suffix = UniqueSuffix();
        var settingsPath = $"/api/v1/admin/transit-offices/{officeId}/tariffs/{TariffYear}/settings";

        await CleanupYearAsync(db, TariffYear, ct);
        await ExecuteAsync(
            db,
            """
            INSERT INTO catalogs.transit_offices (id, code, name, department_code, city_code, city_name, department_name)
            VALUES ({0}, {1}, {2}, '99', '999', 'Municipio de prueba', 'Departamento de prueba')
            """,
            ct,
            officeId,
            "PN" + suffix,
            "Organismo PN 15292 " + suffix);

        try
        {
            var created = await client.PostAsJsonAsync(YearsPath, new { year = TariffYear }, ct);
            created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(ct));
            (await client.GetAsync(YearsPath, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await client.PutAsJsonAsync(settingsPath, new { chargesTaxOrSemaforizacion = true }, ct))
                .StatusCode.Should().Be(HttpStatusCode.OK);

            captura.Sql.Should().Contain(q => q.Contains("company_tariff_years", StringComparison.Ordinal));
            captura.Sql.Should().NotContain(q => q.Contains("persona_natural_tariffs", StringComparison.Ordinal));
            (await ScalarAsync<long>(db, "SELECT COUNT(*) FROM admin.company_tariff_years WHERE year = {0}", ct, TariffYear))
                .Should().Be(1);
        }
        finally
        {
            await ExecuteAsync(db, "DELETE FROM admin.transit_office_year_settings WHERE transit_office_id = {0}", ct, officeId);
            await CleanupYearAsync(db, TariffYear, ct);
            await ExecuteAsync(db, "DELETE FROM catalogs.transit_offices WHERE id = {0}", ct, officeId);
        }
    }

    // ── AC2 negativo ────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("AdminCompany")]
    [InlineData("ot_admin")]
    [InlineData("Gerente")]
    public async Task AC2_UsuarioQueSoloConsulta_CrearAnioOCambiarFlag_Recibe403(string rol)
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = ClientWith(TestTokenFactory.CreateToken(rol));
        var officeId = Guid.NewGuid();

        (await client.PostAsJsonAsync(YearsPath, new { year = TariffYear }, ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PutAsJsonAsync(
                $"/api/v1/admin/transit-offices/{officeId}/tariffs/{TariffYear}/settings",
                new { chargesTaxOrSemaforizacion = true },
                ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync(YearsPath, ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task AC2_RutasDelAnioYFlag_ExigenSuperAdminPolicy_YNoHayPermisoNuevo()
    {
        var ct = TestContext.Current.CancellationToken;
        var rutas = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e =>
            {
                var raw = e.RoutePattern.RawText ?? string.Empty;
                return raw.StartsWith(YearsPath, StringComparison.Ordinal)
                    || raw.Contains("/tariffs/", StringComparison.Ordinal) && raw.Contains("/settings", StringComparison.Ordinal);
            })
            .ToList();

        rutas.Should().NotBeEmpty("los endpoints de HU #15292 deben estar mapeados");
        foreach (var ruta in rutas)
        {
            ruta.Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>()
                .Should().Contain(a => a.Policy == AdminAuthorization.SuperAdminPolicy, ruta.RoutePattern.RawText);
            ruta.Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>()
                .Select(a => a.Policy)
                .Should().NotContain(p => p != null && p.Contains("tariff", StringComparison.OrdinalIgnoreCase)
                    && p != AdminAuthorization.SuperAdminPolicy);
        }

        await using var db = await OpenDbAsync(ct);
        (await ScalarAsync<long>(
                db,
                """
                SELECT COUNT(*) FROM security.permissions
                WHERE deleted_at IS NULL
                  AND (slug ILIKE '%company_tariff%' OR slug ILIKE '%company-tariff%' OR slug ILIKE '%tariff_year%')
                """,
                ct))
            .Should().Be(0, "AC2: no se crea un permiso nuevo; basta SuperAdminPolicy");
    }

    [Fact]
    public async Task AC2_ConsultaRechazada_NoLeeNiEscribePersonaNaturalTariffs()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        var captura = new CapturaSql();
        await using var factory = CotizacionTestSupport.ConInterceptores(_factory, captura);
        using var client = CotizacionTestSupport.Cliente(factory, TestTokenFactory.CreateToken("Gerente"));
        await CleanupYearAsync(db, TariffYear, ct);

        (await client.PostAsJsonAsync(YearsPath, new { year = TariffYear }, ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PutAsJsonAsync(
                $"/api/v1/admin/transit-offices/{Guid.NewGuid()}/tariffs/{TariffYear}/settings",
                new { chargesTaxOrSemaforizacion = true },
                ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        captura.Sql.Should().NotContain(q =>
            q.Contains("persona_natural_tariffs", StringComparison.Ordinal)
            || q.Contains("company_tariff_years", StringComparison.Ordinal)
            || q.Contains("transit_office_year_settings", StringComparison.Ordinal));
        (await ScalarAsync<long>(db, "SELECT COUNT(*) FROM admin.company_tariff_years WHERE year = {0}", ct, TariffYear))
            .Should().Be(0, "AC2: el rechazo no crea el año");
    }

    // ── Correcciones de la revisión ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task CR7_DosPersonasCambianLaMismaMarca_LaSegundaRecibe409()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        var officeId = await ArrangeOfficeAndYearAsync(db, ct);
        var settingsPath = $"/api/v1/admin/transit-offices/{officeId}/tariffs/{TariffYear}/settings";

        try
        {
            using var primera = SuperAdminClient();
            (await primera.PutAsJsonAsync(settingsPath, new { chargesTaxOrSemaforizacion = false }, ct))
                .StatusCode.Should().Be(HttpStatusCode.OK);

            var carrera = new AccionAntesDeGuardar(
                "transit_office_year_settings",
                EntityState.Modified,
                AccionAntesDeGuardar.CambioAjeno(
                    $"UPDATE admin.transit_office_year_settings SET updated_at = now() WHERE transit_office_id = '{officeId}'"));
            await using var factory = CotizacionTestSupport.ConInterceptores(_factory, carrera);
            using var segunda = CotizacionTestSupport.Cliente(factory, TestTokenFactory.CreateToken("SuperAdmin"));

            var response = await segunda.PutAsJsonAsync(settingsPath, new { chargesTaxOrSemaforizacion = true }, ct);

            await CotizacionTestSupport.EsperarErrorAsync(
                response, HttpStatusCode.Conflict, "conflicto_concurrencia", ct);
            carrera.Disparos.Should().Be(1);
        }
        finally
        {
            await CleanupOfficeAsync(db, officeId, ct);
            await CleanupYearAsync(db, TariffYear, ct);
        }
    }

    [Fact]
    public async Task CR7_DosPersonasCreanLaMismaMarcaALaVez_QuedaUnaSolaFilaConLoUltimo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        var officeId = await ArrangeOfficeAndYearAsync(db, ct);

        try
        {
            var carrera = new AccionAntesDeGuardar(
                "transit_office_year_settings",
                EntityState.Added,
                AccionAntesDeGuardar.CambioAjeno(
                    $"""
                    INSERT INTO admin.transit_office_year_settings (tariff_year, transit_office_id, charges_tax_or_semaforizacion)
                    VALUES ({TariffYear}, '{officeId}', false)
                    """));
            await using var factory = CotizacionTestSupport.ConInterceptores(_factory, carrera);
            using var client = CotizacionTestSupport.Cliente(factory, TestTokenFactory.CreateToken("SuperAdmin"));

            var response = await client.PutAsJsonAsync(
                $"/api/v1/admin/transit-offices/{officeId}/tariffs/{TariffYear}/settings",
                new { chargesTaxOrSemaforizacion = true },
                ct);

            response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
            carrera.Disparos.Should().Be(1);
            (await ScalarAsync<string>(
                    db,
                    """
                    SELECT string_agg(charges_tax_or_semaforizacion::text, ',')
                    FROM admin.transit_office_year_settings WHERE transit_office_id = {0}
                    """,
                    ct,
                    officeId))
                .Should().Be("true");
        }
        finally
        {
            await CleanupOfficeAsync(db, officeId, ct);
            await CleanupYearAsync(db, TariffYear, ct);
        }
    }

    [Fact]
    public async Task C4_EscrituraSinActorValido_Recibe401YNoEscribe()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        var officeId = await ArrangeOfficeAndYearAsync(db, ct);

        try
        {
            foreach (var sub in CotizacionTestSupport.SubsSinActor)
            {
                using var client = ClientWith(CotizacionTestSupport.TokenConSub("SuperAdmin", sub));
                await CotizacionTestSupport.EsperarErrorAsync(
                    await client.PostAsJsonAsync(YearsPath, new { year = 2097 }, ct),
                    HttpStatusCode.Unauthorized, "actor_requerido", ct);
                await CotizacionTestSupport.EsperarErrorAsync(
                    await client.PutAsJsonAsync(
                        $"/api/v1/admin/transit-offices/{officeId}/tariffs/{TariffYear}/settings",
                        new { chargesTaxOrSemaforizacion = true },
                        ct),
                    HttpStatusCode.Unauthorized, "actor_requerido", ct);
            }

            (await ScalarAsync<long>(db, "SELECT COUNT(*) FROM admin.company_tariff_years WHERE year = 2097", ct))
                .Should().Be(0);
            (await ScalarAsync<long>(
                    db,
                    "SELECT COUNT(*) FROM admin.transit_office_year_settings WHERE transit_office_id = {0}",
                    ct,
                    officeId))
                .Should().Be(0);
        }
        finally
        {
            await CleanupOfficeAsync(db, officeId, ct);
            await CleanupYearAsync(db, TariffYear, ct);
            await CleanupYearAsync(db, 2097, ct);
        }
    }

    // ── Soporte ─────────────────────────────────────────────────────────────────────────────────

    private HttpClient SuperAdminClient() => ClientWith(TestTokenFactory.CreateToken("SuperAdmin"));

    private HttpClient ClientWith(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static IEnumerable<JsonElement> YearItems(JsonElement root) =>
        root.ValueKind == JsonValueKind.Array
            ? root.EnumerateArray()
            : root.GetProperty("items").EnumerateArray();

    /// <summary>
    /// Borra solo la cabecera del año reservado. No toca marcas ni filas de ningún organismo: si alguna
    /// lo referencia, la FK lo impide y la prueba falla en vez de borrar datos ajenos.
    /// </summary>
    private static async Task CleanupYearAsync(FlitDbContext db, short year, CancellationToken ct) =>
        await ExecuteAsync(db, "DELETE FROM admin.company_tariff_years WHERE year = {0}", ct, year);

    private static async Task CleanupOfficeAsync(FlitDbContext db, Guid officeId, CancellationToken ct)
    {
        await ExecuteAsync(db, "DELETE FROM admin.transit_office_year_settings WHERE transit_office_id = {0}", ct, officeId);
        await ExecuteAsync(db, "DELETE FROM catalogs.transit_offices WHERE id = {0}", ct, officeId);
    }

    private static async Task<Guid> ArrangeOfficeAndYearAsync(FlitDbContext db, CancellationToken ct)
    {
        var officeId = Guid.NewGuid();
        var suffix = UniqueSuffix();
        await ExecuteAsync(
            db,
            "INSERT INTO admin.company_tariff_years (year) VALUES ({0}) ON CONFLICT (year) DO NOTHING",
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
            "CY" + suffix,
            "Organismo prueba 15292 " + suffix);
        return officeId;
    }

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
        if (typeof(T) == typeof(short) && result is int i)
            return (T)(object)(short)i;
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
