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
        var captura = new CapturaSql();
        await using var factory = CotizacionTestSupport.ConInterceptores(_factory, captura);
        using var client = CotizacionTestSupport.Cliente(factory, TestTokenFactory.CreateToken("SuperAdmin"));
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

            captura.Sql.Should().Contain(q => q.Contains("vehicle_tariff_classes", StringComparison.Ordinal));
            captura.Sql.Should().NotContain(q =>
                q.Contains("persona_natural_tariffs", StringComparison.Ordinal)
                || q.Contains("vehicle_classification_fur", StringComparison.Ordinal));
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

    // ── Contrato de clases y mapeos (CR-5, CR-6, C-4) ───────────────────────────────────────────

    [Fact]
    public async Task CR5_CrearClase_ConIsActiveFalse_NaceInactiva_YOmitidoNaceActiva()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        var suffix = UniqueSuffix();
        string[] codes = ["I15289" + suffix, "A15289" + suffix];

        try
        {
            var inactiva = await client.PostAsJsonAsync(ClassesPath, new { code = codes[0], name = "Inactiva", isActive = false }, ct);
            inactiva.StatusCode.Should().Be(HttpStatusCode.Created, await inactiva.Content.ReadAsStringAsync(ct));
            using var doc = JsonDocument.Parse(await inactiva.Content.ReadAsStringAsync(ct));
            doc.RootElement.GetProperty("isActive").GetBoolean().Should().BeFalse();
            (await ScalarAsync<bool>(db, "SELECT is_active FROM catalogs.vehicle_tariff_classes WHERE code = {0}", ct, codes[0]))
                .Should().BeFalse();

            var activa = await client.PostAsJsonAsync(ClassesPath, new { code = codes[1], name = "Activa" }, ct);
            activa.StatusCode.Should().Be(HttpStatusCode.Created);
            (await ScalarAsync<bool>(db, "SELECT is_active FROM catalogs.vehicle_tariff_classes WHERE code = {0}", ct, codes[1]))
                .Should().BeTrue();
        }
        finally
        {
            foreach (var code in codes)
                await ExecuteAsync(db, "DELETE FROM catalogs.vehicle_tariff_classes WHERE code = {0}", ct, code);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CR6_PutSinClase_CambiaSoloElEstado_YConservaLaClaseGuardada(bool organismo)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        await using var mapa = await ArrangeMapaAsync(db, organismo, ct);
        var carroId = await CanonicalIdAsync(client, "CARRO", ct);
        var motoId = await CanonicalIdAsync(client, "MOTO", ct);

        (await client.PutAsJsonAsync(mapa.Path, new[] { mapa.Item(carroId) }, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        // Otra persona cambia la clase; la pantalla vieja solo desactiva.
        (await client.PutAsJsonAsync(mapa.Path, new[] { mapa.Item(motoId) }, ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        var off = await client.PutAsJsonAsync(mapa.Path, new[] { mapa.Item(null, isActive: false) }, ct);
        off.StatusCode.Should().Be(HttpStatusCode.OK, await off.Content.ReadAsStringAsync(ct));
        (await mapa.LeerAsync(ct)).Should().Be((motoId, false), "CR-6: desactivar no revierte la clase que cambió otra persona");

        var on = await client.PutAsJsonAsync(mapa.Path, new[] { mapa.Item(null, isActive: true) }, ct);
        on.StatusCode.Should().Be(HttpStatusCode.OK, await on.Content.ReadAsStringAsync(ct));
        (await mapa.LeerAsync(ct)).Should().Be((motoId, true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CR6_PutSinClase_SinEstado422_YSinMapeo404(bool organismo)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        await using var mapa = await ArrangeMapaAsync(db, organismo, ct);

        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PutAsJsonAsync(mapa.Path, new[] { mapa.Item(null) }, ct),
            HttpStatusCode.UnprocessableEntity, "estado_obligatorio", ct);
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PutAsJsonAsync(mapa.Path, new[] { mapa.Item(null, isActive: false) }, ct),
            HttpStatusCode.NotFound, "mapa_no_encontrado", ct);
        (await mapa.LeerAsync(ct)).Should().BeNull();
    }

    [Theory]
    [InlineData("\0")]
    [InlineData("\u0007")]
    [InlineData("\n")]
    [InlineData("\u0085")]
    public async Task SN4_CaracterDeControlEnNombreCodigoOEtiqueta_422DelCampo(string control)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        await using var runt = await ArrangeMapaAsync(db, organismo: false, ct);
        await using var organismo = await ArrangeMapaAsync(db, organismo: true, ct);
        var carroId = await CanonicalIdAsync(client, "CARRO", ct);
        var code = "K15289" + UniqueSuffix();
        var malo = code + control + "B";

        try
        {
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.PostAsJsonAsync(ClassesPath, new { code, name = malo }, ct),
                HttpStatusCode.UnprocessableEntity, "nombre_invalido", ct);
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.PostAsJsonAsync(ClassesPath, new { code = code[..^2] + control + "XY", name = "Valido" }, ct),
                HttpStatusCode.UnprocessableEntity, "codigo_invalido", ct);
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.PatchAsJsonAsync($"{ClassesPath}/{Guid.NewGuid()}", new { name = malo }, ct),
                HttpStatusCode.UnprocessableEntity, "nombre_invalido", ct);
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.PutAsJsonAsync(
                    runt.Path, new[] { new { runtClass = malo, vehicleTariffClassId = carroId, isActive = false } }, ct),
                HttpStatusCode.UnprocessableEntity, "clase_runt_invalida", ct);
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.PutAsJsonAsync(
                    organismo.Path, new[] { new { otClass = malo, vehicleTariffClassId = carroId, isActive = false } }, ct),
                HttpStatusCode.UnprocessableEntity, "clase_ot_invalida", ct);
        }
        finally
        {
            // Si la validación fallara, lo escrito no debe quedar en el catálogo compartido.
            await ExecuteAsync(db, "DELETE FROM catalogs.vehicle_tariff_classes WHERE code LIKE {0}", ct, code[..^2] + "%");
            await ExecuteAsync(db, "DELETE FROM catalogs.runt_vehicle_class_maps WHERE runt_class_normalized LIKE {0}", ct, code + "%");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SN5_MasDe500Mapeos_422LimiteMapeos_Y500SeValidanConUnaConsultaDeClases(bool organismo)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        var captura = new CapturaSql();
        await using var factory = CotizacionTestSupport.ConInterceptores(_factory, captura);
        using var client = CotizacionTestSupport.Cliente(factory, TestTokenFactory.CreateToken("SuperAdmin"));
        await using var mapa = await ArrangeMapaAsync(db, organismo, ct);
        var carroId = await CanonicalIdAsync(client, "CARRO", ct);

        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PutAsJsonAsync(mapa.Path, Enumerable.Repeat(mapa.Item(carroId), 501), ct),
            HttpStatusCode.UnprocessableEntity, "limite_mapeos", ct);
        (await mapa.LeerAsync(ct)).Should().BeNull();

        // 499 válidos y el último con una clase que no existe: valida los 500 y no escribe ninguno.
        captura.Reiniciar();
        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PutAsJsonAsync(
                mapa.Path, Enumerable.Repeat(mapa.Item(carroId), 499).Append(mapa.Item(Guid.NewGuid())), ct),
            HttpStatusCode.NotFound, "clase_no_encontrada", ct);
        // El listado de mapeos guardados también une con las clases; no es una consulta por elemento.
        captura.Sql.Count(q =>
                q.Contains("FROM catalogs.vehicle_tariff_classes", StringComparison.Ordinal)
                && !q.Contains("vehicle_class_maps", StringComparison.Ordinal))
            .Should().Be(1, "S-N5: las clases se cargan de una vez");
        (await mapa.LeerAsync(ct)).Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CR5_MapeoActivoConClaseInactiva_422_YDesactivadoSeAcepta(bool organismo)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        var code = "X15289" + UniqueSuffix();
        var claseId = Guid.NewGuid();
        await ExecuteAsync(
            db,
            "INSERT INTO catalogs.vehicle_tariff_classes (id, code, name, is_active) VALUES ({0}, {1}, 'Inactiva', false)",
            ct,
            claseId,
            code);

        try
        {
            await using var mapa = await ArrangeMapaAsync(db, organismo, ct);
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.PutAsJsonAsync(mapa.Path, new[] { mapa.Item(claseId) }, ct),
                HttpStatusCode.UnprocessableEntity, "clase_inactiva", ct);
            (await mapa.LeerAsync(ct)).Should().BeNull();

            (await client.PutAsJsonAsync(mapa.Path, new[] { mapa.Item(claseId, isActive: false) }, ct))
                .StatusCode.Should().Be(HttpStatusCode.OK, "un mapeo desactivado puede apuntar a una clase inactiva");
            await CotizacionTestSupport.EsperarErrorAsync(
                await client.PutAsJsonAsync(mapa.Path, new[] { mapa.Item(null, isActive: true) }, ct),
                HttpStatusCode.UnprocessableEntity, "clase_inactiva", ct);
            (await mapa.LeerAsync(ct)).Should().Be((claseId, false));
        }
        finally
        {
            await ExecuteAsync(db, "DELETE FROM catalogs.vehicle_tariff_classes WHERE id = {0}", ct, claseId);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CR12_MismaEtiquetaDosVecesEnLaPeticion_409MapaDuplicado(bool organismo)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var client = SuperAdminClient();
        await using var mapa = await ArrangeMapaAsync(db, organismo, ct);
        var carroId = await CanonicalIdAsync(client, "CARRO", ct);

        await CotizacionTestSupport.EsperarErrorAsync(
            await client.PutAsJsonAsync(mapa.Path, new[] { mapa.Item(carroId), mapa.Item(carroId) }, ct),
            HttpStatusCode.Conflict, "mapa_duplicado", ct);
        (await mapa.LeerAsync(ct)).Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CR6_GuardarVariosMapeos_LosBuscaEnUnaSolaConsulta(bool organismo)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        var captura = new CapturaSql();
        await using var factory = CotizacionTestSupport.ConInterceptores(_factory, captura);
        using var client = CotizacionTestSupport.Cliente(factory, TestTokenFactory.CreateToken("SuperAdmin"));
        await using var mapa = await ArrangeMapaAsync(db, organismo, ct);
        var carroId = await CanonicalIdAsync(client, "CARRO", ct);
        var motoId = await CanonicalIdAsync(client, "MOTO", ct);
        var campo = organismo ? "otClass" : "runtClass";
        var tabla = organismo ? "transit_office_vehicle_class_maps" : "runt_vehicle_class_maps";
        var etiqueta = (string)mapa.Item(carroId)[campo]!;

        try
        {
            foreach (var claseId in new[] { carroId, motoId })
            {
                captura.Reiniciar();
                var items = Enumerable.Range(0, 20).Select(i => new Dictionary<string, object?>
                {
                    [campo] = i == 0 ? etiqueta : etiqueta + " " + i,
                    ["vehicleTariffClassId"] = claseId,
                });
                var response = await client.PutAsJsonAsync(mapa.Path, items, ct);
                response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
                captura.Sql.Count(q => q.TrimStart().StartsWith("SELECT", StringComparison.Ordinal)
                        && q.Contains("FROM catalogs." + tabla, StringComparison.Ordinal))
                    .Should().BeLessThanOrEqualTo(3, "la validación, los existentes y la respuesta");
                (await mapa.LeerAsync(ct))!.Value.ClassId.Should().Be(claseId);
            }
        }
        finally
        {
            await ExecuteAsync(db, "DELETE FROM catalogs.runt_vehicle_class_maps WHERE runt_class_normalized LIKE {0}", ct, etiqueta + "%");
        }
    }

    [Fact]
    public async Task C4_EscrituraSinActorValido_Recibe401YNoEscribe()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await OpenDbAsync(ct);
        using var superAdmin = SuperAdminClient();
        var carroId = await CanonicalIdAsync(superAdmin, "CARRO", ct);
        var code = "Z15289" + UniqueSuffix();
        await using var runt = await ArrangeMapaAsync(db, organismo: false, ct);
        await using var ot = await ArrangeMapaAsync(db, organismo: true, ct);

        try
        {
            foreach (var sub in CotizacionTestSupport.SubsSinActor)
            {
                using var client = ClientWith(CotizacionTestSupport.TokenConSub("SuperAdmin", sub));
                HttpResponseMessage[] respuestas =
                [
                    await client.PostAsJsonAsync(ClassesPath, new { code, name = "Sin actor" }, ct),
                    // Id inexistente: aun sin la guarda, no altera el catálogo sembrado.
                    await client.PatchAsJsonAsync($"{ClassesPath}/{Guid.NewGuid()}", new { name = "Sin actor" }, ct),
                    await client.PutAsJsonAsync(runt.Path, new[] { runt.Item(carroId) }, ct),
                    await client.PutAsJsonAsync(ot.Path, new[] { ot.Item(carroId) }, ct),
                ];
                foreach (var respuesta in respuestas)
                    await CotizacionTestSupport.EsperarErrorAsync(respuesta, HttpStatusCode.Unauthorized, "actor_requerido", ct);
            }

            (await ScalarAsync<long>(db, "SELECT COUNT(*) FROM catalogs.vehicle_tariff_classes WHERE code = {0}", ct, code))
                .Should().Be(0);
            (await runt.LeerAsync(ct)).Should().BeNull();
            (await ot.LeerAsync(ct)).Should().BeNull();
        }
        finally
        {
            await ExecuteAsync(db, "DELETE FROM catalogs.vehicle_tariff_classes WHERE code = {0}", ct, code);
        }
    }

    // ── Soporte ─────────────────────────────────────────────────────────────────────────────────

    private static async Task<MapaDePrueba> ArrangeMapaAsync(FlitDbContext db, bool organismo, CancellationToken ct)
    {
        var etiqueta = "ETIQUETA 15289 " + UniqueSuffix();
        if (!organismo)
            return new MapaDePrueba(db, etiqueta, null);

        var officeId = Guid.NewGuid();
        var suffix = UniqueSuffix();
        await ExecuteAsync(
            db,
            """
            INSERT INTO catalogs.transit_offices (id, code, name, department_code, city_code, city_name, department_name)
            VALUES ({0}, {1}, {2}, '99', '999', 'Municipio de prueba', 'Departamento de prueba')
            """,
            ct,
            officeId,
            "VM" + suffix,
            "Organismo prueba 15289 " + suffix);
        return new MapaDePrueba(db, etiqueta, officeId);
    }

    /// <summary>Un mapeo RUNT o de organismo con etiqueta única; al cerrar borra solo lo suyo.</summary>
    private sealed class MapaDePrueba(FlitDbContext db, string etiqueta, Guid? officeId) : IAsyncDisposable
    {
        public string Path => officeId is { } id
            ? $"/api/v1/admin/transit-offices/{id}/vehicle-class-maps"
            : RuntMapsPath;

        public Dictionary<string, object?> Item(Guid? classId, bool? isActive = null)
        {
            var item = new Dictionary<string, object?> { [officeId is null ? "runtClass" : "otClass"] = etiqueta };
            if (classId is not null)
                item["vehicleTariffClassId"] = classId;
            if (isActive is not null)
                item["isActive"] = isActive;
            return item;
        }

        public async Task<(Guid ClassId, bool IsActive)?> LeerAsync(CancellationToken ct)
        {
            var items = officeId is { } id
                ? await db.TransitOfficeVehicleClassMaps.AsNoTracking()
                    .Where(x => x.TransitOfficeId == id && x.OtClassNormalized == etiqueta)
                    .Select(x => new { x.VehicleTariffClassId, x.IsActive }).ToListAsync(ct)
                : await db.RuntVehicleClassMaps.AsNoTracking()
                    .Where(x => x.RuntClassNormalized == etiqueta)
                    .Select(x => new { x.VehicleTariffClassId, x.IsActive }).ToListAsync(ct);
            return items.Count == 0 ? null : (items.Single().VehicleTariffClassId, items.Single().IsActive);
        }

        public async ValueTask DisposeAsync()
        {
            if (officeId is not { } id)
            {
                await ExecuteAsync(db, "DELETE FROM catalogs.runt_vehicle_class_maps WHERE runt_class_normalized = {0}", default, etiqueta);
                return;
            }

            await ExecuteAsync(db, "DELETE FROM catalogs.transit_office_vehicle_class_maps WHERE transit_office_id = {0}", default, id);
            await ExecuteAsync(db, "DELETE FROM catalogs.transit_offices WHERE id = {0}", default, id);
        }
    }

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
