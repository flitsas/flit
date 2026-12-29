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
/// HU #15289 — Super Admin mantiene el catálogo canónico de clases de tarifario y los mapeos
/// RUNT / organismo. Distinto de <c>tramites.vehicle_classification_fur</c> y de
/// <c>admin.persona_natural_tariffs</c>. Autorización: solo <c>SuperAdminPolicy</c>.
/// </summary>
public sealed class VehicleTariffCatalogTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string ClassesPath = "/api/v1/admin/plataforma/vehicle-tariff-classes";
    private const string RuntMapsPath = "/api/v1/admin/plataforma/runt-vehicle-class-maps";

    private static readonly string[] CanonicalCodes = ["CARRO", "MOTO", "MOTOCARRO", "REMOLQUE", "MAQUINARIA"];
    private static readonly string[] ForbiddenTariffCodes = ["CAR", "MOTORCYCLE", "TRAILER"];

    private readonly WebApplicationFactory<Program> _factory;

    public VehicleTariffCatalogTests(WebApplicationFactory<Program> factory) => _factory = factory;

    // ── AC1 positivo ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC1_SuperAdmin_CreaYActualizaClaseCanonica_PersisteEnVehicleTariffClasses()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        var suffix = UniqueSuffix();
        var code = "T15289" + suffix;
        Guid? createdId = null;

        try
        {
            using var client = SuperAdminClient();
            var created = await client.PostAsJsonAsync(ClassesPath, new { code, name = "Clase prueba " + suffix }, ct);
            created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(ct));

            using var createdDoc = JsonDocument.Parse(await created.Content.ReadAsStringAsync(ct));
            createdId = createdDoc.RootElement.GetProperty("id").GetGuid();
            createdDoc.RootElement.GetProperty("code").GetString().Should().Be(code);
            createdDoc.RootElement.GetProperty("name").GetString().Should().Be("Clase prueba " + suffix);

            (await ScalarAsync<string>(db, "SELECT code FROM catalogs.vehicle_tariff_classes WHERE id = {0} AND deleted_at IS NULL", ct, createdId))
                .Should().Be(code);

            var patched = await client.PatchAsJsonAsync($"{ClassesPath}/{createdId}", new { name = "Clase editada " + suffix, isActive = false }, ct);
            patched.StatusCode.Should().Be(HttpStatusCode.OK, await patched.Content.ReadAsStringAsync(ct));

            (await ScalarAsync<string>(db, "SELECT name FROM catalogs.vehicle_tariff_classes WHERE id = {0}", ct, createdId))
                .Should().Be("Clase editada " + suffix);
            (await ScalarAsync<bool>(db, "SELECT is_active FROM catalogs.vehicle_tariff_classes WHERE id = {0}", ct, createdId))
                .Should().BeFalse();
        }
        finally
        {
            if (createdId is { } id)
                await ExecuteAsync(db, "DELETE FROM catalogs.vehicle_tariff_classes WHERE id = {0}", ct, id);
        }
    }

    [Fact]
    public async Task AC1_SuperAdmin_CreaYActualizaMapeoRunt_PersisteEnRuntVehicleClassMaps()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        var carroId = await CanonicalIdAsync(client, "CARRO", ct);
        var motoId = await CanonicalIdAsync(client, "MOTO", ct);
        var runtClass = "CLASE RUNT 15289 " + UniqueSuffix();
        var normalized = runtClass.Trim().ToUpperInvariant();

        try
        {
            var put = await client.PutAsJsonAsync(
                RuntMapsPath,
                new[] { new { runtClass, vehicleTariffClassId = carroId } },
                ct);
            put.StatusCode.Should().Be(HttpStatusCode.OK, await put.Content.ReadAsStringAsync(ct));

            (await ScalarAsync<Guid>(
                    db,
                    "SELECT vehicle_tariff_class_id FROM catalogs.runt_vehicle_class_maps WHERE runt_class_normalized = {0} AND deleted_at IS NULL",
                    ct,
                    normalized))
                .Should().Be(carroId);

            var update = await client.PutAsJsonAsync(
                RuntMapsPath,
                new[] { new { runtClass = runtClass.ToLowerInvariant(), vehicleTariffClassId = motoId } },
                ct);
            update.StatusCode.Should().Be(HttpStatusCode.OK, await update.Content.ReadAsStringAsync(ct));

            (await ScalarAsync<Guid>(
                    db,
                    "SELECT vehicle_tariff_class_id FROM catalogs.runt_vehicle_class_maps WHERE runt_class_normalized = {0} AND deleted_at IS NULL",
                    ct,
                    normalized))
                .Should().Be(motoId);

            var list = await client.GetAsync(RuntMapsPath, ct);
            list.StatusCode.Should().Be(HttpStatusCode.OK);
            using var listDoc = JsonDocument.Parse(await list.Content.ReadAsStringAsync(ct));
            listDoc.RootElement.EnumerateArray()
                .Should().Contain(e => e.GetProperty("runtClassNormalized").GetString() == normalized
                    && e.GetProperty("vehicleTariffClassId").GetGuid() == motoId);
        }
        finally
        {
            await ExecuteAsync(db, "DELETE FROM catalogs.runt_vehicle_class_maps WHERE runt_class_normalized = {0}", ct, normalized);
        }
    }

    [Fact]
    public async Task AC1_SuperAdmin_CreaYActualizaMapeoOt_PersisteEnTransitOfficeVehicleClassMaps()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        var carroId = await CanonicalIdAsync(client, "CARRO", ct);
        var remolqueId = await CanonicalIdAsync(client, "REMOLQUE", ct);
        var officeId = Guid.NewGuid();
        var suffix = UniqueSuffix();
        var otClass = "Etiqueta OT 15289 " + suffix;
        var normalized = otClass.Trim().ToUpperInvariant();
        var mapsPath = $"/api/v1/admin/transit-offices/{officeId}/vehicle-class-maps";

        await ExecuteAsync(
            db,
            """
            INSERT INTO catalogs.transit_offices (id, code, name, department_code, city_code, city_name, department_name)
            VALUES ({0}, {1}, {2}, '99', '999', 'Municipio de prueba', 'Departamento de prueba')
            """,
            ct,
            officeId,
            "VT" + suffix,
            "Organismo prueba 15289 " + suffix);

        try
        {
            var put = await client.PutAsJsonAsync(
                mapsPath,
                new[] { new { otClass, vehicleTariffClassId = carroId } },
                ct);
            put.StatusCode.Should().Be(HttpStatusCode.OK, await put.Content.ReadAsStringAsync(ct));

            (await ScalarAsync<Guid>(
                    db,
                    "SELECT vehicle_tariff_class_id FROM catalogs.transit_office_vehicle_class_maps WHERE transit_office_id = {0} AND ot_class_normalized = {1} AND deleted_at IS NULL",
                    ct,
                    officeId,
                    normalized))
                .Should().Be(carroId);

            var update = await client.PutAsJsonAsync(
                mapsPath,
                new[] { new { otClass, vehicleTariffClassId = remolqueId } },
                ct);
            update.StatusCode.Should().Be(HttpStatusCode.OK, await update.Content.ReadAsStringAsync(ct));

            (await ScalarAsync<Guid>(
                    db,
                    "SELECT vehicle_tariff_class_id FROM catalogs.transit_office_vehicle_class_maps WHERE transit_office_id = {0} AND ot_class_normalized = {1} AND deleted_at IS NULL",
                    ct,
                    officeId,
                    normalized))
                .Should().Be(remolqueId);

            var list = await client.GetAsync(mapsPath, ct);
            list.StatusCode.Should().Be(HttpStatusCode.OK);
            using var listDoc = JsonDocument.Parse(await list.Content.ReadAsStringAsync(ct));
            listDoc.RootElement.EnumerateArray()
                .Should().Contain(e => e.GetProperty("otClassNormalized").GetString() == normalized
                    && e.GetProperty("vehicleTariffClassId").GetGuid() == remolqueId);
        }
        finally
        {
            await ExecuteAsync(db, "DELETE FROM catalogs.transit_office_vehicle_class_maps WHERE transit_office_id = {0}", ct, officeId);
            await ExecuteAsync(db, "DELETE FROM catalogs.transit_offices WHERE id = {0}", ct, officeId);
        }
    }

    [Fact]
    public async Task AC1_MantenerCatalogo_NoLeeNiEscribePersonaNaturalTariffsNiClasificacionFur()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        var pnBefore = await ScalarAsync<long>(db, "SELECT COUNT(*) FROM admin.persona_natural_tariffs", ct);
        var furBefore = await ScalarAsync<long>(db, "SELECT COUNT(*) FROM tramites.vehicle_classification_fur", ct);
        var suffix = UniqueSuffix();
        var code = "N15289" + suffix;
        Guid? createdId = null;

        try
        {
            var created = await client.PostAsJsonAsync(ClassesPath, new { code, name = "Sin PN " + suffix }, ct);
            created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(ct));
            using var createdDoc = JsonDocument.Parse(await created.Content.ReadAsStringAsync(ct));
            createdId = createdDoc.RootElement.GetProperty("id").GetGuid();

            (await client.GetAsync(ClassesPath, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await client.GetAsync(RuntMapsPath, ct)).StatusCode.Should().Be(HttpStatusCode.OK);

            (await ScalarAsync<long>(db, "SELECT COUNT(*) FROM admin.persona_natural_tariffs", ct)).Should().Be(pnBefore);
            (await ScalarAsync<long>(db, "SELECT COUNT(*) FROM tramites.vehicle_classification_fur", ct)).Should().Be(furBefore);
            (await ScalarAsync<long>(db, "SELECT COUNT(*) FROM catalogs.vehicle_tariff_classes WHERE code = {0}", ct, code))
                .Should().Be(1);
        }
        finally
        {
            if (createdId is { } id)
                await ExecuteAsync(db, "DELETE FROM catalogs.vehicle_tariff_classes WHERE id = {0}", ct, id);
        }
    }

    // ── AC2 negativo ────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("AdminCompany")]
    [InlineData("ot_admin")]
    [InlineData("Gerente")]
    public async Task AC2_UsuarioQueNoEsSuperAdmin_CrearOModificar_Recibe403(string rol)
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = ClientWith(TestTokenFactory.CreateToken(rol));
        var officeId = Guid.NewGuid();

        (await client.PostAsJsonAsync(ClassesPath, new { code = "NOAUTH", name = "No auth" }, ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PatchAsJsonAsync($"{ClassesPath}/{Guid.NewGuid()}", new { name = "No auth" }, ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PutAsJsonAsync(RuntMapsPath, new[] { new { runtClass = "X", vehicleTariffClassId = Guid.NewGuid() } }, ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PutAsJsonAsync(
                $"/api/v1/admin/transit-offices/{officeId}/vehicle-class-maps",
                new[] { new { otClass = "X", vehicleTariffClassId = Guid.NewGuid() } },
                ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task AC2_RutasDelCatalogo_ExigenSuperAdminPolicy_YNoHayPermisoNuevo()
    {
        var ct = TestContext.Current.CancellationToken;
        var rutas = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e =>
            {
                var raw = e.RoutePattern.RawText ?? string.Empty;
                return raw.StartsWith(ClassesPath, StringComparison.Ordinal)
                    || raw.StartsWith(RuntMapsPath, StringComparison.Ordinal)
                    || raw.Contains("/vehicle-class-maps", StringComparison.Ordinal);
            })
            .ToList();

        rutas.Should().NotBeEmpty("los endpoints de HU #15289 deben estar mapeados");
        foreach (var ruta in rutas)
        {
            ruta.Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>()
                .Should().Contain(a => a.Policy == AdminAuthorization.SuperAdminPolicy, ruta.RoutePattern.RawText);
            ruta.Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>()
                .Select(a => a.Policy)
                .Should().NotContain(p => p != null && p.Contains("vehicle", StringComparison.OrdinalIgnoreCase));
        }

        await using var db = await OpenDbAsync(ct);
        (await ScalarAsync<long>(
                db,
                """
                SELECT COUNT(*) FROM security.permissions
                WHERE deleted_at IS NULL
                  AND (slug ILIKE '%vehicle_tariff%' OR slug ILIKE '%vehicle-tariff%' OR slug ILIKE '%vehicle_class_map%')
                """,
                ct))
            .Should().Be(0, "AC2: no se crea un permiso nuevo; basta SuperAdminPolicy");
    }

    // ── AC3 borde ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC3_CatalogoSembradoSinMontos_TieneClasesCanonicasYNoUsaCodigosFur()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = SuperAdminClient();

        var response = await client.GetAsync(ClassesPath, ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var items = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.EnumerateArray().ToList()
            : doc.RootElement.GetProperty("items").EnumerateArray().ToList();

        var codes = items.Select(i => i.GetProperty("code").GetString()).Where(c => c is not null).Cast<string>().ToList();
        codes.Should().Contain(CanonicalCodes);
        codes.Should().NotContain(ForbiddenTariffCodes);

        foreach (var item in items.Where(i => CanonicalCodes.Contains(i.GetProperty("code").GetString())))
        {
            item.TryGetProperty("amountCop", out _).Should().BeFalse();
            item.TryGetProperty("amount", out _).Should().BeFalse();
            item.TryGetProperty("monto", out _).Should().BeFalse();
        }

        await using var db = await OpenDbAsync(ct);
        var seeded = await ListStringsAsync(
            db,
            "SELECT code FROM catalogs.vehicle_tariff_classes WHERE deleted_at IS NULL AND code IN ('CARRO','MOTO','MOTOCARRO','REMOLQUE','MAQUINARIA')",
            ct);
        seeded.Should().BeEquivalentTo(CanonicalCodes);
        (await ScalarAsync<long>(
                db,
                "SELECT COUNT(*) FROM catalogs.vehicle_tariff_classes WHERE deleted_at IS NULL AND code IN ('CAR','MOTORCYCLE','TRAILER')",
                ct))
            .Should().Be(0);
    }

    // ── Soporte ─────────────────────────────────────────────────────────────────────────────────

    private HttpClient SuperAdminClient() => ClientWith(TestTokenFactory.CreateToken("SuperAdmin"));

    private HttpClient ClientWith(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task<Guid> CanonicalIdAsync(HttpClient client, string code, CancellationToken ct)
    {
        var response = await client.GetAsync(ClassesPath, ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var items = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.EnumerateArray()
            : doc.RootElement.GetProperty("items").EnumerateArray();
        return items.Single(i => i.GetProperty("code").GetString() == code).GetProperty("id").GetGuid();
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
        await db.Database.ExecuteSqlRawAsync(ToEfSql(sql), args, ct);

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
        return (T)Convert.ChangeType(result, typeof(T));
    }

    private static async Task<List<string>> ListStringsAsync(FlitDbContext db, string sql, CancellationToken ct, params object[] args)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
            await connection.OpenAsync(ct);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = BindParameters(cmd, sql, args);

        var values = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            values.Add(reader.GetString(0));
        return values;
    }

    /// <summary>EF ExecuteSqlRaw usa {0}; Npgsql ADO usa @p0. Los arreglos se expanden a IN (...).</summary>
    private static string ToEfSql(string sql) => sql;

    private static string BindParameters(System.Data.Common.DbCommand cmd, string sql, object[] args)
    {
        var result = sql;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] is string[] values)
            {
                var names = new string[values.Length];
                for (var j = 0; j < values.Length; j++)
                {
                    var name = "p" + i + "_" + j;
                    names[j] = "@" + name;
                    var p = cmd.CreateParameter();
                    p.ParameterName = name;
                    p.Value = values[j];
                    cmd.Parameters.Add(p);
                }

                result = result.Replace("ANY({" + i + "})", "IN (" + string.Join(", ", names) + ")", StringComparison.Ordinal);
                result = result.Replace("{" + i + "}", names.Length == 0 ? "NULL" : names[0], StringComparison.Ordinal);
            }
            else
            {
                var p = cmd.CreateParameter();
                p.ParameterName = "p" + i;
                p.Value = args[i] ?? DBNull.Value;
                cmd.Parameters.Add(p);
                result = result.Replace("{" + i + "}", "@p" + i, StringComparison.Ordinal);
            }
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
