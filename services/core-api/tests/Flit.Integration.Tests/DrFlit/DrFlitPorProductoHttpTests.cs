using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Sql;
using Flit.Integration.Tests.MarcaBlanca;
using Flit.Integration.Tests.Postgres;
using FluentAssertions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace Flit.Integration.Tests.DrFlit;

/// <summary>
/// Épica #14791 · HU #14923, #14924 y #15209 — DR. FLIT por producto contra la API real y PostgreSQL real (sin dobles
/// del servicio del interruptor):
/// <list type="bullet">
///   <item><c>GET /api/v1/dr-flit/ui?producto=</c> solo lee: sin fila es <c>false</c> y no inserta nada, ni con
///   peticiones simultáneas.</item>
///   <item>El interruptor se aplica en el servidor con el producto del TOKEN (403 <c>dr_flit_disabled</c>).</item>
///   <item><c>POST /session</c>: modo <c>turnos</c>, 400 si el producto del body no es el del token.</item>
///   <item>Administración por producto con 409 por <c>rowVersion</c> y auditoría; la ruta global vieja es alias de Trámites.</item>
/// </list>
/// El host corre en modo permisivo (sin llave de firma): acepta cualquier firma pero sí aplica el emisor y la
/// restricción de rutas por <c>aud</c> (<c>OidcSessionCheck</c>), que es lo que se prueba aquí.
/// </summary>
public sealed class DrFlitPorProductoHttpTests(PostgresDatabaseFixture fixture, HostsPorClase hosts)
    : PostgresTestBase(fixture), IClassFixture<HostsPorClase>
{
    private const string LegacyIssuer = "https://api.flit.co";
    private const string HubIssuer = "https://hub.flit.test/";
    private const string AdminRuta = "/api/v1/admin/plataforma/dr-flit";
    private static readonly Guid Tenant = TenantSeed.LoneId;
    private static readonly Guid Usuario = Guid.Parse("14791000-0000-4000-8000-0000000000b1");
    private static readonly Guid SuperAdmin = Guid.Parse("14791000-0000-4000-8000-0000000000c1");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// El SuperAdmin existe de verdad: <c>tenant_config_audit_logs.changed_by</c> tiene FK a <c>identity.users</c> y el
    /// escritor de auditoría es best-effort (un actor inexistente se perdería en silencio).
    /// </summary>
    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        if (!PostgresAvailability.IsAvailable)
            return;

        await using var ctx = NewContext();
        ctx.Tenants.Add(TenantSeed.Lone());
        ctx.Users.Add(new User
        {
            Id = SuperAdmin, Email = "superadmin.drflit@example.test", DisplayName = "SuperAdmin", Status = "active",
            HomeTenantId = Tenant, CreatedAt = DateTimeOffset.UtcNow,
        });
        await ctx.SaveChangesAsync(Ct);
    }

    // ── GET /ui: solo lectura (HU #14924 AC1/AC2) ────────────────────────────────────────────────

    [PostgresFact]
    public async Task Ui_TablaVacia_PeticionesSimultaneas_TodasFalse_YNoInsertaNiAudita()
    {
        var respuestas = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => Task.Run(() =>
            Cliente(i % 2 == 0 ? ProductToken("comparendos") : LegacyToken())
                .GetAsync(i % 2 == 0 ? "/api/v1/dr-flit/ui?producto=comparendos" : "/api/v1/dr-flit/ui", Ct))));

        foreach (var r in respuestas)
        {
            r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
            (await Json(r)).GetProperty("uiEnabled").GetBoolean().Should().BeFalse();
        }

        (await EscalarAsync("SELECT count(*) FROM admin.dr_flit_settings_productos")).Should().Be(0, "leer no siembra filas");
        (await EscalarAsync("SELECT count(*) FROM audit.audit_logs WHERE table_name = 'dr_flit_settings_productos'"))
            .Should().Be(0, "leer no deja rastro de auditoría");
    }

    [PostgresFact]
    public async Task Ui_EncendidoSoloComparendos_ComparendosTrue_YTramitesFalse()
    {
        await EncenderAsync("comparendos", true);
        await EncenderAsync("tramites", false);

        var comparendos = await Cliente(ProductToken("comparendos")).GetAsync("/api/v1/dr-flit/ui?producto=comparendos", Ct);
        var tramites = await Cliente(LegacyToken()).GetAsync("/api/v1/dr-flit/ui?producto=tramites", Ct);

        (await Json(comparendos)).GetProperty("uiEnabled").GetBoolean().Should().BeTrue();
        (await Json(tramites)).GetProperty("uiEnabled").GetBoolean().Should().BeFalse();
    }

    [PostgresFact]
    public async Task Ui_ProductoDistintoAlDelToken_400()
    {
        await EncenderAsync("tramites", true);

        var r = await Cliente(ProductToken("comparendos")).GetAsync("/api/v1/dr-flit/ui?producto=tramites", Ct);

        r.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [PostgresFact]
    public async Task Ui_TokenDeServicio_403()
    {
        // Con tenant_id para que lo frene el filtro de DR. FLIT y no el middleware de tenant: sin claim product no entra.
        var r = await Cliente(Mint(HubIssuer, "comparendos", [new Claim("sub", "flito-svc"), new Claim("tenant_id", Tenant.ToString())]))
            .GetAsync("/api/v1/dr-flit/ui", Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Codigo(r)).Should().Be("dr_flit_product_not_allowed");
    }

    // ── Interruptor en el servidor (HU #14923 AC1/AC3) ──────────────────────────────────────────

    [PostgresFact]
    public async Task Chat_ComparendosApagado_403DrFlitDisabled_AunqueTramitesEsteEncendido()
    {
        await EncenderAsync("tramites", true);
        await EncenderAsync("comparendos", false);

        foreach (var ruta in new[] { "/api/v1/dr-flit/chat", "/api/v1/dr-flit/support-cases", "/api/v1/dr-flit/consent" })
        {
            var r = await Cliente(ProductToken("comparendos")).PostAsync(ruta, JsonBody("""{"message":"hola","version":"x"}"""), Ct);

            r.StatusCode.Should().Be(HttpStatusCode.Forbidden, ruta);
            (await Codigo(r)).Should().Be("dr_flit_disabled", ruta);
        }
    }

    [PostgresFact]
    public async Task Chat_ComparendosEncendido_ElTokenDeComparendosEntra_YLlegaAlConsentimiento()
    {
        await EncenderAsync("comparendos", true);

        var r = await Cliente(ProductToken("comparendos")).PostAsync("/api/v1/dr-flit/chat", JsonBody("""{"message":"hola"}"""), Ct);

        // 428 = pasó la autenticación de la suite y el interruptor; lo detiene el consentimiento (no aceptado).
        r.StatusCode.Should().Be(HttpStatusCode.PreconditionRequired, await r.Content.ReadAsStringAsync(Ct));
    }

    [PostgresFact]
    public async Task TokenDeCaja_NoEntraADrFlit()
    {
        var r = await Cliente(ProductToken("caja")).GetAsync("/api/v1/dr-flit/ui", Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ── POST /session (HU #15209) ─────────────────────────────────────────────────────────────────

    [PostgresFact]
    public async Task Session_ProductoEncendido_200ModoTurnos_ConLasCapacidadesPedidas()
    {
        await EncenderAsync("comparendos", true);

        var r = await Cliente(ProductToken("comparendos")).PostAsync("/api/v1/dr-flit/session",
            JsonBody("""{"product":"comparendos","capabilities":["tramites.buscar-placa","tramites.buscar-placa","tramites.cliente"]}"""), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        var body = await Json(r);
        body.GetProperty("mode").GetString().Should().Be("turnos");
        body.GetProperty("capabilities").EnumerateArray().Select(c => c.GetString())
            .Should().Equal("tramites.buscar-placa", "tramites.cliente");
        body.GetProperty("external").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [PostgresFact]
    public async Task Session_ProductoDelBodyDistintoAlDelToken_400()
    {
        await EncenderAsync("comparendos", true);
        await EncenderAsync("tramites", true);

        var r = await Cliente(ProductToken("comparendos")).PostAsync("/api/v1/dr-flit/session",
            JsonBody("""{"product":"tramites","capabilities":[]}"""), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [PostgresFact]
    public async Task Session_ProductoApagado_403DrFlitDisabled()
    {
        var r = await Cliente(ProductToken("diagnostico")).PostAsync("/api/v1/dr-flit/session",
            JsonBody("""{"product":"diagnostico","capabilities":[]}"""), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Codigo(r)).Should().Be("dr_flit_disabled");
    }

    [PostgresFact]
    public async Task Session_JwtDeSiempre_EsTramites()
    {
        await EncenderAsync("tramites", true);

        var ok = await Cliente(LegacyToken()).PostAsync("/api/v1/dr-flit/session", JsonBody("""{"product":"tramites"}"""), Ct);
        var otro = await Cliente(LegacyToken()).PostAsync("/api/v1/dr-flit/session", JsonBody("""{"product":"comparendos"}"""), Ct);

        ok.StatusCode.Should().Be(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync(Ct));
        otro.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ── Administración por producto (HU #14924 AC3/AC4) ─────────────────────────────────────────

    [PostgresFact]
    public async Task Admin_Lista_LosSieteProductos_SinFilaApagadosYVersionNull()
    {
        var r = await Cliente(SuperAdminToken()).GetAsync($"{AdminRuta}/productos", Ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        var items = (await Json(r)).EnumerateArray().ToList();
        items.Select(i => i.GetProperty("producto").GetString()).Should()
            .Equal("tramites", "comparendos", "diagnostico", "flotas", "impuestos", "iruc", "plataforma");
        items.Should().OnlyContain(i => !i.GetProperty("uiEnabled").GetBoolean()
            && i.GetProperty("rowVersion").ValueKind == JsonValueKind.Null
            && i.GetProperty("updatedAt").ValueKind == JsonValueKind.Null
            && i.GetProperty("updatedBy").ValueKind == JsonValueKind.Null);
        (await EscalarAsync("SELECT count(*) FROM admin.dr_flit_settings_productos")).Should().Be(0);
    }

    [PostgresFact]
    public async Task Admin_Put_EnciendeConLaVersionLeida_YAuditaAntesYDespues()
    {
        var r = await Put("comparendos", """{"uiEnabled":true,"rowVersion":null}""");

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        var body = await Json(r);
        body.GetProperty("uiEnabled").GetBoolean().Should().BeTrue();
        var version = body.GetProperty("rowVersion").GetInt64();

        var segundo = await Put("comparendos", $$"""{"uiEnabled":false,"rowVersion":{{version}}}""");
        segundo.StatusCode.Should().Be(HttpStatusCode.OK, await segundo.Content.ReadAsStringAsync(Ct));
        (await Json(segundo)).GetProperty("rowVersion").GetInt64().Should().BeGreaterThan(version, "lo sube el trigger");

        await using var cn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT old_value, new_value, changed_by FROM admin.tenant_config_audit_logs " +
            "WHERE entity_name = 'dr_flit_settings_productos' AND result = 'success' ORDER BY changed_at", cn);
        await using var reader = await cmd.ExecuteReaderAsync(Ct);
        (await reader.ReadAsync(Ct)).Should().BeTrue("el cambio queda auditado");
        using var antesDoc = JsonDocument.Parse(reader.GetString(0));
        using var despuesDoc = JsonDocument.Parse(reader.GetString(1));
        var antes = antesDoc.RootElement;
        var despues = despuesDoc.RootElement;
        antes.GetProperty("producto").GetString().Should().Be("comparendos");
        antes.GetProperty("uiEnabled").GetBoolean().Should().BeFalse();
        despues.GetProperty("uiEnabled").GetBoolean().Should().BeTrue();
        reader.GetGuid(2).Should().Be(SuperAdmin);
    }

    [PostgresFact]
    public async Task Admin_Put_ConVersionVieja_O_NullConFilaExistente_409_YNoPisa()
    {
        var primero = await Put("flotas", """{"uiEnabled":true,"rowVersion":null}""");
        primero.StatusCode.Should().Be(HttpStatusCode.OK);
        var version = (await Json(primero)).GetProperty("rowVersion").GetInt64();

        var vieja = await Put("flotas", $$"""{"uiEnabled":false,"rowVersion":{{version + 7}}}""");
        var nullConFila = await Put("flotas", """{"uiEnabled":false,"rowVersion":null}""");
        var sinVersion = await Put("flotas", """{"uiEnabled":false}""");

        vieja.StatusCode.Should().Be(HttpStatusCode.Conflict);
        nullConFila.StatusCode.Should().Be(HttpStatusCode.Conflict, "null solo crea si no existe");
        sinVersion.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await EscalarAsync("SELECT count(*) FROM admin.dr_flit_settings_productos WHERE product_code = 'flotas' AND ui_enabled"))
            .Should().Be(1, "el cambio del primero sigue en pie");
    }

    [PostgresFact]
    public async Task Admin_Put_ConVersionSinFila_409_YNoCrea()
    {
        var r = await Put("plataforma", """{"uiEnabled":true,"rowVersion":3}""");

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await EscalarAsync("SELECT count(*) FROM admin.dr_flit_settings_productos")).Should().Be(0);
    }

    [PostgresFact]
    public async Task Admin_Put_DosSuperAdminSimultaneosSinFila_UnoGanaYElOtro409()
    {
        var respuestas = await Task.WhenAll(
            Task.Run(() => Put("iruc", """{"uiEnabled":true,"rowVersion":null}""")),
            Task.Run(() => Put("iruc", """{"uiEnabled":false,"rowVersion":null}""")));

        respuestas.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        (await EscalarAsync("SELECT count(*) FROM admin.dr_flit_settings_productos WHERE product_code = 'iruc'")).Should().Be(1);
    }

    [PostgresFact]
    public async Task Admin_Put_UnProductoNoTocaLosDemas()
    {
        await EncenderAsync("diagnostico", true);

        (await Put("impuestos", """{"uiEnabled":true,"rowVersion":null}""")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await EscalarAsync("SELECT count(*) FROM admin.dr_flit_settings_productos WHERE product_code = 'diagnostico' AND ui_enabled AND row_version = 1"))
            .Should().Be(1);
    }

    [PostgresFact]
    public async Task Admin_Put_NoSuperAdmin_403_YNadaCambia()
    {
        var r = await Cliente(Mint(LegacyIssuer, "flit-api",
            [new Claim("sub", Usuario.ToString()), new Claim("role", "AdminCompany"), new Claim("tenant_id", Tenant.ToString())]))
            .PutAsync($"{AdminRuta}/productos/comparendos", JsonBody("""{"uiEnabled":true,"rowVersion":null}"""), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await EscalarAsync("SELECT count(*) FROM admin.dr_flit_settings_productos")).Should().Be(0);
    }

    [PostgresFact]
    public async Task Admin_Get_NoSuperAdmin_403()
    {
        var cliente = Cliente(Mint(LegacyIssuer, "flit-api",
            [new Claim("sub", Usuario.ToString()), new Claim("role", "AdminCompany"), new Claim("tenant_id", Tenant.ToString())]));

        (await cliente.GetAsync($"{AdminRuta}/productos", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await cliente.GetAsync(AdminRuta, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [PostgresFact]
    public async Task Admin_Put_ProductoDesconocido_404()
    {
        (await Put("caja", """{"uiEnabled":true,"rowVersion":null}""")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [PostgresFact]
    public async Task Admin_RutaGlobalVieja_EsAliasDeTramites()
    {
        var put = await Cliente(SuperAdminToken()).PutAsync(AdminRuta, JsonBody("""{"uiEnabled":true,"rowVersion":null}"""), Ct);
        put.StatusCode.Should().Be(HttpStatusCode.OK, await put.Content.ReadAsStringAsync(Ct));

        var get = await Cliente(SuperAdminToken()).GetAsync(AdminRuta, Ct);
        var body = await Json(get);
        body.GetProperty("uiEnabled").GetBoolean().Should().BeTrue();
        body.GetProperty("rowVersion").GetInt64().Should().Be(1);
        (await EscalarAsync("SELECT count(*) FROM admin.dr_flit_settings_productos WHERE product_code = 'tramites' AND ui_enabled"))
            .Should().Be(1);
    }

    // ── Migración (HU #14924 AC5) ────────────────────────────────────────────────────────────────

    [PostgresFact]
    public async Task Migracion_TramitesConservaSuValor_ElRestoApagado_YReaplicarNoPisa()
    {
        await EjecutarAsync("INSERT INTO admin.dr_flit_settings (ui_enabled) VALUES (true)");

        await EjecutarAsync(EmbeddedDdl.LoadUp("223-Epica14791-dr-flit-por-producto.sql"));

        (await EscalarAsync("SELECT count(*) FROM admin.dr_flit_settings_productos")).Should().Be(7);
        (await EscalarAsync("SELECT count(*) FROM admin.dr_flit_settings_productos WHERE ui_enabled")).Should().Be(1);
        (await EscalarAsync("SELECT count(*) FROM admin.dr_flit_settings_productos WHERE product_code = 'tramites' AND ui_enabled")).Should().Be(1);

        await EjecutarAsync("UPDATE admin.dr_flit_settings_productos SET ui_enabled = true WHERE product_code = 'comparendos'");
        await EjecutarAsync(EmbeddedDdl.LoadUp("223-Epica14791-dr-flit-por-producto.sql"));

        (await EscalarAsync("SELECT count(*) FROM admin.dr_flit_settings_productos WHERE product_code = 'comparendos' AND ui_enabled"))
            .Should().Be(1, "ON CONFLICT DO NOTHING: reaplicar no pisa lo que cambió el SuperAdmin");
    }

    // ── Ayudas ────────────────────────────────────────────────────────────────────────────────────

    private Task<HttpResponseMessage> Put(string producto, string json) =>
        Cliente(SuperAdminToken()).PutAsync($"{AdminRuta}/productos/{producto}", JsonBody(json), Ct);

    private HttpClient Cliente(string token)
    {
        var client = hosts.Obtener(Fixture).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>Token de usuario del servidor OIDC del hub para <paramref name="product"/>: claim <c>product</c> y <c>aud</c> igual.</summary>
    private static string ProductToken(string product) => Mint(HubIssuer, product,
    [
        new Claim("sub", Usuario.ToString()),
        new Claim("tenant_id", Tenant.ToString()),
        new Claim("role", "AdminCompany"),
        new Claim("product", product),
    ]);

    /// <summary>JWT de siempre de Trámites (emisor <c>Jwt:Issuer</c>, sin <c>product</c>).</summary>
    private static string LegacyToken() => Mint(LegacyIssuer, "flit-api",
    [
        new Claim("sub", Usuario.ToString()),
        new Claim("tenant_id", Tenant.ToString()),
        new Claim("role", "AdminCompany"),
    ]);

    private static string SuperAdminToken() => Mint(LegacyIssuer, "flit-api",
    [
        new Claim("sub", SuperAdmin.ToString()),
        new Claim("role", "SuperAdmin"),
        new Claim("tenant_id", Tenant.ToString()),
    ]);

    private static string Mint(string issuer, string audience, Claim[] claims) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = issuer,
        Audience = audience,
        Subject = new ClaimsIdentity(claims),
        Expires = DateTime.UtcNow.AddHours(1),
        SigningCredentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64))), SecurityAlgorithms.HmacSha256),
    });

    private static StringContent JsonBody(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return doc.RootElement.Clone();
    }

    private static async Task<string?> Codigo(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        if (string.IsNullOrWhiteSpace(text))
            return null;
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private async Task EncenderAsync(string producto, bool encendido)
    {
        await using var cn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO admin.dr_flit_settings_productos (product_code, ui_enabled, row_version) VALUES (@p, @e, 1) " +
            "ON CONFLICT (product_code) DO UPDATE SET ui_enabled = EXCLUDED.ui_enabled", cn);
        cmd.Parameters.AddWithValue("p", producto);
        cmd.Parameters.AddWithValue("e", encendido);
        await cmd.ExecuteNonQueryAsync(Ct);
    }

    private async Task EjecutarAsync(string sql)
    {
        await using var cn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(sql, cn);
        await cmd.ExecuteNonQueryAsync(Ct);
    }

    private async Task<long> EscalarAsync(string sql)
    {
        await using var cn = await Fixture.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(sql, cn);
        return (long)(await cmd.ExecuteScalarAsync(Ct))!;
    }
}
