using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Flit.Api.Identity;
using Flit.Infrastructure.Persistence;
using Flit.Modules.Platform.Application.Hosts;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Flit.Infrastructure.Persistence.Entities.Platform;
using Flit.Infrastructure.Persistence.Entities.Security;
using Flit.Modules.Security.Application.Products;
using Flit.Modules.Security.Domain.Auth;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using OpenIddict.Abstractions;
using Xunit;

namespace Flit.Admin.Tests.Identity;

/// <summary>
/// HU #12992 (FLIT Suite A-07) — token por producto (contrato §2): roles y permisos del producto (más los de plataforma
/// hasta B-12), sin token si
/// el producto está apagado o el usuario no tiene rol, refresh rotado que se relee de la base, SuperAdmin con bypass,
/// y core-api aceptando el token del hub.
/// </summary>
public sealed class OidcProductTokenTests : IClassFixture<OidcProductTokenTests.Host>, IDisposable
{
    /// <summary>Un host para toda la clase (<see cref="HostPorClase"/>): cada prueba siembra su propio tenant y usuario.</summary>
    public sealed class Host : HostPorClase
    {
        protected override WebApplicationFactory<Program> Configurar(WebApplicationFactory<Program> factory) =>
            OidcServerTests.WithOidc(factory).WithWebHostBuilder(b =>
            {
                b.UseSetting("Jwt:PersistSigningKey", "true");
                b.UseSetting("Jwt:ValidateIssuedTokens", "true");
            });
    }

    private const string Password = "OidcPass1!";
    private const string PlatformCallback = "https://dev.flitsas.online/auth/callback";

    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _suffix = Guid.NewGuid().ToString("N")[..10];
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _platformRoleId = Guid.NewGuid();
    private readonly Guid _tramitesRoleId = Guid.NewGuid();
    private readonly List<Guid> _modules = [];
    private readonly List<Guid> _actions = [];
    private string Email => $"oidc-prod-{_suffix}@flit.local";
    private string TramitesSlug => $"oidc{_suffix}.bandeja.read";
    private string PlatformSlug => $"oidcplat{_suffix}.empresa.read";

    public OidcProductTokenTests(Host host)
    {
        _factory = host.Factory;
        SeedAsync().GetAwaiter().GetResult();
    }

    private HttpClient NewClient()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true, BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add("X-Flit-Domain", OidcServerTests.Hub);
        return client;
    }

    private async Task<HttpClient> LoggedInAsync(CancellationToken ct)
    {
        var client = NewClient();
        (await client.PostAsJsonAsync("/connect/login", new { email = Email, password = Password }, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }

    /// <summary>
    /// Re-sincroniza clientes OIDC justo antes del code flow: otras suites (p. ej. snapshot con OIDC)
    /// pueden haber reescrito <c>redirect_uris</c> en la base compartida de CI.
    /// </summary>
    private async Task<JsonElement> CodeFlowAsync(HttpClient client, string clientId, CancellationToken ct, string? redirect = null)
    {
        using (var scope = _factory.Services.CreateScope())
            await EnsureOidcClientsAsync(scope.ServiceProvider);
        return await OidcServerTests.CodeFlowAsync(client, clientId, ct, redirect ?? OidcServerTests.Callback);
    }

    [Fact]
    public async Task TokenDeTramites_RolesYPermisosDeTramites_MasLosDePlataforma_ConLosClaimsDeSiempre()
    {
        var ct = TestContext.Current.CancellationToken;
        var tokens = await CodeFlowAsync(await LoggedInAsync(ct), "tramites", ct);
        var jwt = new JsonWebToken(tokens.GetProperty("access_token").GetString());
        var payload = JsonDocument.Parse(Base64UrlDecode(jwt.EncodedPayload)).RootElement;

        payload.GetProperty("aud").GetString().Should().Be("tramites");
        payload.GetProperty("product").GetString().Should().Be("tramites");
        payload.GetProperty("tenant_id").GetString().Should().Be(_tenantId.ToString());
        payload.GetProperty("tenant_type").GetString().Should().Be("RENTING");
        payload.GetProperty("is_group_parent").ValueKind.Should().Be(JsonValueKind.False);
        payload.GetProperty("dom").GetString().Should().Be("flit");

        payload.GetProperty("roles").ValueKind.Should().Be(JsonValueKind.Array);
        payload.GetProperty("roles").EnumerateArray().Select(r => r.GetProperty("code").GetString())
            .Should().Equal($"OidcTram-{_suffix}", $"OidcPlat-{_suffix}");
        payload.GetProperty("role_id").EnumerateArray().Select(r => r.GetString())
            .Should().Equal(_tramitesRoleId.ToString(), _platformRoleId.ToString());
        payload.GetProperty("permissions").ValueKind.Should().Be(JsonValueKind.Array);
        payload.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).Should().Equal(TramitesSlug, PlatformSlug);
    }

    [Fact]
    public async Task TokenDelHub_SoloRolesDePlataforma()
    {
        var ct = TestContext.Current.CancellationToken;
        var tokens = await CodeFlowAsync(await LoggedInAsync(ct), "plataforma", ct, PlatformCallback);
        var payload = JsonDocument.Parse(Base64UrlDecode(new JsonWebToken(tokens.GetProperty("access_token").GetString()).EncodedPayload)).RootElement;

        payload.GetProperty("aud").GetString().Should().Be("plataforma");
        payload.GetProperty("roles").EnumerateArray().Select(r => r.GetProperty("code").GetString()).Should().Equal($"OidcPlat-{_suffix}");
        payload.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).Should().Equal(PlatformSlug);
    }

    [Fact]
    public async Task ProductoApagado_SinRolDePlataforma_NoHayCodigo_PRODUCT_NOT_ENABLED()
    {
        var ct = TestContext.Current.CancellationToken;
        await SetTramitesEnabledAsync(false);
        await RemoveAssignmentAsync(_platformRoleId);

        var error = await AuthorizeErrorAsync(await LoggedInAsync(ct), "tramites", ct);

        error.Should().Be(("access_denied", "PRODUCT_NOT_ENABLED"));
    }

    [Fact]
    public async Task TramitesApagado_ConRolDePlataforma_EntraAUsuariosSinPermisosDeTramites()
    {
        var ct = TestContext.Current.CancellationToken;
        await SetTramitesEnabledAsync(false);

        var tokens = await CodeFlowAsync(await LoggedInAsync(ct), "tramites", ct);
        var payload = JsonDocument.Parse(Base64UrlDecode(new JsonWebToken(tokens.GetProperty("access_token").GetString()).EncodedPayload)).RootElement;

        payload.GetProperty("roles").EnumerateArray().Select(r => r.GetProperty("code").GetString())
            .Should().Equal($"OidcPlat-{_suffix}");
        payload.GetProperty("permissions").EnumerateArray().Select(p => p.GetString())
            .Should().Equal(PlatformSlug);
        payload.GetProperty("permissions").EnumerateArray().Select(p => p.GetString())
            .Should().NotContain(TramitesSlug);
    }

    [Fact]
    public async Task SinRolEnElProducto_NoHayCodigo_PRODUCT_ROLE_REQUIRED_PeroEntraAlHub()
    {
        var ct = TestContext.Current.CancellationToken;
        await RemoveAssignmentAsync(_tramitesRoleId);
        var client = await LoggedInAsync(ct);

        (await AuthorizeErrorAsync(client, "tramites", ct)).Should().Be(("access_denied", "PRODUCT_ROLE_REQUIRED"));

        await RemoveAssignmentAsync(_platformRoleId);
        var hub = await CodeFlowAsync(await LoggedInAsync(ct), "plataforma", ct, PlatformCallback);
        hub.GetProperty("access_token").GetString().Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task RefreshUsadoDosVeces_SeRechazaYRevocaLaCadena()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = await LoggedInAsync(ct);
        var first = (await CodeFlowAsync(client, "tramites", ct)).GetProperty("refresh_token").GetString()!;

        var rotated = await OidcServerTests.RefreshAsync(client, first, ct);
        rotated.StatusCode.Should().Be(HttpStatusCode.OK);
        var second = (await rotated.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("refresh_token").GetString()!;
        second.Should().NotBe(first, "el refresh se rota en cada uso");

        (await OidcServerTests.RefreshAsync(client, first, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "reusar un refresh es señal de robo");
        (await OidcServerTests.RefreshAsync(client, second, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "el reuso revoca toda la cadena");
    }

    [Fact]
    public async Task RefreshDespuesDeQuitarElRol_SeRechaza()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = await LoggedInAsync(ct);
        var refresh = (await CodeFlowAsync(client, "tramites", ct)).GetProperty("refresh_token").GetString()!;

        await RemoveAssignmentAsync(_tramitesRoleId);
        var response = await OidcServerTests.RefreshAsync(client, refresh, ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("error_description").GetString().Should().Be("PRODUCT_ROLE_REQUIRED");
    }

    [Fact]
    public async Task CerrarSesion_RevocaLosRefreshDeEsteNavegador_NoLosDeOtroDispositivo()
    {
        var ct = TestContext.Current.CancellationToken;
        var browser = await LoggedInAsync(ct);
        var otherDevice = await LoggedInAsync(ct);
        var refreshHere = (await CodeFlowAsync(browser, "tramites", ct)).GetProperty("refresh_token").GetString()!;
        var refreshThere = (await CodeFlowAsync(otherDevice, "tramites", ct)).GetProperty("refresh_token").GetString()!;

        var logout = await browser.GetAsync(
            $"/connect/logout?client_id=tramites&post_logout_redirect_uri={Uri.EscapeDataString("https://dev.tramites.flitsas.online/")}", ct);

        logout.StatusCode.Should().Be(HttpStatusCode.OK);
        var page = await logout.Content.ReadAsStringAsync(ct);
        page.Should().Contain("https://dev.tramites.flitsas.online/auth/frontchannel-logout");
        page.Should().Contain("url=https://dev.tramites.flitsas.online/");
        logout.Headers.CacheControl!.NoStore.Should().BeTrue();
        (await OidcServerTests.RefreshAsync(browser, refreshHere, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "la sesión de este navegador se cerró");
        (await OidcServerTests.RefreshAsync(otherDevice, refreshThere, ct)).StatusCode.Should().Be(HttpStatusCode.OK, "otro dispositivo conserva su sesión");

        using (var scope = _factory.Services.CreateScope())
            await EnsureOidcClientsAsync(scope.ServiceProvider);
        var reauthorize = await browser.GetAsync(OidcServerTests.AuthorizeUrl("tramites", "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM"), ct);
        reauthorize.Headers.Location!.AbsolutePath.Should().Be("/login", "la sesión del hub también se cerró");
    }

    [Fact]
    public async Task CerrarSesion_SinProductosConSesion_RedirigeComoSiempre()
    {
        var ct = TestContext.Current.CancellationToken;
        var browser = await LoggedInAsync(ct);

        var logout = await browser.GetAsync(
            $"/connect/logout?client_id=tramites&post_logout_redirect_uri={Uri.EscapeDataString("https://dev.tramites.flitsas.online/")}", ct);

        logout.StatusCode.Should().Be(HttpStatusCode.Redirect);
        logout.Headers.Location!.ToString().Should().StartWith("https://dev.tramites.flitsas.online/");
    }

    [Fact]
    public async Task CerrarSesion_AvisaACadaProductoUnaSolaVez_YLaPaginaNoEjecutaScriptsAjenos()
    {
        var ct = TestContext.Current.CancellationToken;
        var browser = await LoggedInAsync(ct);
        await CodeFlowAsync(browser, "tramites", ct);
        await CodeFlowAsync(browser, "tramites", ct);

        var logout = await browser.GetAsync(
            $"/connect/logout?client_id=tramites&post_logout_redirect_uri={Uri.EscapeDataString("https://dev.tramites.flitsas.online/")}", ct);
        var page = await logout.Content.ReadAsStringAsync(ct);

        System.Text.RegularExpressions.Regex.Matches(page, "<iframe ").Count.Should().Be(1, "un aviso por producto, aunque haya abierto sesión dos veces");
        var csp = logout.Headers.GetValues("Content-Security-Policy").Single();
        csp.Should().Contain("script-src 'nonce-").And.Contain("frame-src https://dev.tramites.flitsas.online").And.Contain("frame-ancestors 'none'");
    }

    [Fact]
    public async Task UsuarioDesactivado_PierdeElAccesoEnSuSiguienteRenovacion()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = await LoggedInAsync(ct);
        var refresh = (await CodeFlowAsync(client, "tramites", ct)).GetProperty("refresh_token").GetString()!;

        await using (var db = NewDb())
            await db.Users.Where(u => u.Id == _userId).ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, "inactive"), ct);
        var response = await OidcServerTests.RefreshAsync(client, refresh, ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("error_description").GetString().Should().Be("SESSION_INVALID");
    }

    [Fact]
    public async Task SuperAdmin_EntraAUnProductoApagado_ConSuperAdminEnLosRoles()
    {
        var ct = TestContext.Current.CancellationToken;
        await SetTramitesEnabledAsync(false);
        await MakeSuperAdminAsync();

        var tokens = await CodeFlowAsync(await LoggedInAsync(ct), "tramites", ct);
        var payload = JsonDocument.Parse(Base64UrlDecode(new JsonWebToken(tokens.GetProperty("access_token").GetString()).EncodedPayload)).RootElement;

        payload.GetProperty("roles").EnumerateArray().Select(r => r.GetProperty("code").GetString()).Should().Contain("SuperAdmin");
        Values(payload.GetProperty("role")).Should().Contain("SuperAdmin");
        Values(payload.GetProperty("role_code")).Should().Contain("SuperAdmin");
    }

    [Fact]
    public async Task LaApiAceptaElTokenDelHub()
    {
        var ct = TestContext.Current.CancellationToken;
        var accessToken = (await CodeFlowAsync(await LoggedInAsync(ct), "tramites", ct)).GetProperty("access_token").GetString()!;

        var api = NewClient();
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var me = await api.GetAsync("/api/v1/auth/me", ct);

        me.StatusCode.Should().Be(HttpStatusCode.OK, await me.Content.ReadAsStringAsync(ct));
    }

    [Fact]
    public async Task TokenDeComparendos_ListaLosProductos_DesdeLaBarraDeLaSuite()
    {
        // HU #13700: en DEV (con ValidateIssuedTokens) el menú de productos de Comparendos daba 401 y cerraba su sesión.
        var ct = TestContext.Current.CancellationToken;
        await MakeSuperAdminAsync();
        var accessToken = await ComparendosTokenAsync(ct);

        var apps = await GetWithTokenAsync("/api/v1/platform/me/apps", accessToken, ct);

        apps.StatusCode.Should().Be(HttpStatusCode.OK, await apps.Content.ReadAsStringAsync(ct));
    }

    [Fact]
    public async Task TokenDeComparendos_NoEntraAlRestoDeLaApi()
    {
        var ct = TestContext.Current.CancellationToken;
        await MakeSuperAdminAsync();
        var accessToken = await ComparendosTokenAsync(ct);

        var me = await GetWithTokenAsync("/api/v1/auth/me", accessToken, ct);

        me.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "core-api no atiende a Comparendos: su token solo vale en las rutas comunes");
    }

    [Theory]
    [InlineData(new[] { "comparendos" }, "/api/v1/platform/me/apps", true)]
    [InlineData(new[] { "diagnostico" }, "/API/V1/PLATFORM/ME/APPS", true)]
    [InlineData(new[] { "comparendos" }, "/api/v1/auth/me", false)]
    [InlineData(new[] { "comparendos" }, "/api/v1/platform/me/apps/otra", false)]
    [InlineData(new[] { "diagnostico" }, "/api/v1/tramites", false)]
    [InlineData(new[] { "tramites" }, "/api/v1/auth/me", true)]
    [InlineData(new[] { "comparendos", "plataforma" }, "/api/v1/auth/me", true)]
    [InlineData(new string[0], "/api/v1/auth/me", true)]
    // Épica #14791 (HU #14923) — DR. FLIT atiende a todos los productos de la suite, salvo Caja.
    [InlineData(new[] { "comparendos" }, "/api/v1/dr-flit/chat", true)]
    [InlineData(new[] { "diagnostico" }, "/API/V1/DR-FLIT/UI", true)]
    [InlineData(new[] { "flotas" }, "/api/v1/dr-flit/support-cases/attachments", true)]
    [InlineData(new[] { "impuestos" }, "/api/v1/dr-flit/session", true)]
    [InlineData(new[] { "iruc" }, "/api/v1/dr-flit", true)]
    [InlineData(new[] { "caja" }, "/api/v1/dr-flit/chat", false)]
    [InlineData(new[] { "comparendos" }, "/api/v1/dr-flitx/chat", false)]
    [InlineData(new[] { "comparendos" }, "/api/v1/admin/plataforma/dr-flit", false)]
    public void SoloLasRutasComunes_AceptanElTokenDeUnProductoQueSeAtiendeEnOtroServicio(string[] audiences, string path, bool allowed) =>
        OidcTokenAcceptance.AllowsRoute(audiences, new PathString(path)).Should().Be(allowed);

    private async Task<string> ComparendosTokenAsync(CancellationToken ct)
    {
        var callback = _factory.Services.GetRequiredService<IProductHosts>().UrlFor(ProductCodes.Comparendos).TrimEnd('/') + "/auth/callback";
        var tokens = await CodeFlowAsync(await LoggedInAsync(ct), ProductCodes.Comparendos, ct, callback);
        var accessToken = tokens.GetProperty("access_token").GetString()!;
        JsonDocument.Parse(Base64UrlDecode(new JsonWebToken(accessToken).EncodedPayload)).RootElement
            .GetProperty("aud").GetString().Should().Be("comparendos");
        return accessToken;
    }

    private async Task<HttpResponseMessage> GetWithTokenAsync(string path, string accessToken, CancellationToken ct)
    {
        var api = NewClient();
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await api.GetAsync(path, ct);
    }

    [Fact]
    public async Task CerrarSesion_ElTokenDeAccesoYaEmitidoDejaDeServir_EnOtroDispositivoSigue()
    {
        var ct = TestContext.Current.CancellationToken;
        var browser = await LoggedInAsync(ct);
        var otherDevice = await LoggedInAsync(ct);
        var tokenHere = (await CodeFlowAsync(browser, "tramites", ct)).GetProperty("access_token").GetString()!;
        var tokenThere = (await CodeFlowAsync(otherDevice, "tramites", ct)).GetProperty("access_token").GetString()!;

        async Task<HttpResponseMessage> MeAsync(string token)
        {
            var api = NewClient();
            api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await api.GetAsync("/api/v1/auth/me", ct);
        }
        await browser.GetAsync($"/connect/logout?client_id=tramites&post_logout_redirect_uri={Uri.EscapeDataString("https://dev.tramites.flitsas.online/")}", ct);

        var after = await MeAsync(tokenHere);
        after.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await after.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString().Should().Be("SESSION_EXPIRED");
        (await MeAsync(tokenThere)).StatusCode.Should().Be(HttpStatusCode.OK, "otro dispositivo conserva su sesión");
    }

    private async Task<(string? Error, string? Description)> AuthorizeErrorAsync(HttpClient client, string clientId, CancellationToken ct)
    {
        using (var scope = _factory.Services.CreateScope())
            await EnsureOidcClientsAsync(scope.ServiceProvider);
        var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes("verificador-de-prueba-suficientemente-largo-123"))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var response = await client.GetAsync(OidcServerTests.AuthorizeUrl(clientId, challenge), ct);
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var query = HttpUtility.ParseQueryString(response.Headers.Location!.Query);
        query["code"].Should().BeNull("sin acceso no se emite código");
        return (query["error"], query["error_description"]);
    }

    private static IEnumerable<string?> Values(JsonElement claim) =>
        claim.ValueKind == JsonValueKind.Array ? claim.EnumerateArray().Select(v => v.GetString()) : [claim.GetString()];

    private static byte[] Base64UrlDecode(string value)
    {
        var s = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + ((4 - (s.Length % 4)) % 4), '='));
    }

    private FlitDbContext NewDb() => _factory.Services.CreateScope().ServiceProvider.GetRequiredService<FlitDbContext>();

    private async Task SetTramitesEnabledAsync(bool enabled)
    {
        await using var db = NewDb();
        await db.Set<TenantProductEntity>().Where(r => r.TenantId == _tenantId && r.ProductCode == "tramites")
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.Enabled, enabled));
    }

    private async Task RemoveAssignmentAsync(Guid roleId)
    {
        await using var db = NewDb();
        await db.UserRoleAssignments.Where(a => a.UserId == _userId && a.RoleId == roleId)
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.DeletedAt, DateTimeOffset.UtcNow));
    }

    private async Task MakeSuperAdminAsync()
    {
        await using var db = NewDb();
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Code == "SuperAdmin" && r.TargetEntityType == "COMPANY" && r.DeletedAt == null);
        if (role is null)
        {
            role = new Role { Id = Guid.NewGuid(), Code = "SuperAdmin", Name = "Super Administrador", TargetEntityType = "COMPANY", ProductCode = "plataforma", IsSystem = true, IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
            db.Roles.Add(role);
            await db.SaveChangesAsync();
        }

        await db.UserRoleAssignments.Where(a => a.UserId == _userId).ExecuteDeleteAsync();
        var assignment = new UserRoleAssignment { Id = Guid.CreateVersion7(), TenantId = _tenantId, UserId = _userId, RoleId = role.Id, AssignedAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow };
        db.UserRoleAssignments.Add(assignment);
        await db.SaveChangesAsync();
    }

    private async Task SeedAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FlitDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var now = DateTimeOffset.UtcNow;
        db.Tenants.Add(new Tenant { Id = _tenantId, Code = $"IT-OIDCP-{_suffix}", LegalName = "Empresa OIDC producto", TaxId = TestNit.Unique(), TenantType = "RENTING", IsActive = true, CreatedAt = now });
        db.Users.Add(new User { Id = _userId, Email = Email, DisplayName = "OIDC producto", Status = "active", HomeTenantId = _tenantId, CreatedAt = now });
        db.UserCredentials.Add(new UserCredential { Id = Guid.CreateVersion7(), UserId = _userId, PasswordHash = hasher.Hash(Password), CreatedAt = now });

        var tramitesModule = new SecurityModule { Id = Guid.NewGuid(), Code = $"oidc{_suffix}", Name = "Módulo OIDC", ProductCode = "tramites", SortOrder = 99, IsActive = true, CreatedAt = now };
        var platformModule = new SecurityModule { Id = Guid.NewGuid(), Code = $"oidcplat{_suffix}", Name = "Módulo OIDC plataforma", ProductCode = "plataforma", SortOrder = 99, IsActive = true, CreatedAt = now };
        db.SecurityModules.AddRange(tramitesModule, platformModule);
        var tramitesAction = new RbacAction { Id = Guid.NewGuid(), ModuleId = tramitesModule.Id, Slug = TramitesSlug, Name = "Leer", HttpMethod = "GET", RoutePattern = "/x", IsActive = true, CreatedAt = now };
        var platformAction = new RbacAction { Id = Guid.NewGuid(), ModuleId = platformModule.Id, Slug = PlatformSlug, Name = "Leer", HttpMethod = "GET", RoutePattern = "/y", IsActive = true, CreatedAt = now };
        db.RbacActions.AddRange(tramitesAction, platformAction);
        _modules.AddRange([tramitesModule.Id, platformModule.Id]);
        _actions.AddRange([tramitesAction.Id, platformAction.Id]);

        db.Roles.Add(new Role { Id = _tramitesRoleId, Code = $"OidcTram-{_suffix}", Name = "Rol Trámites OIDC", TargetEntityType = "COMPANY", ProductCode = "tramites", IsActive = true, CreatedAt = now });
        db.Roles.Add(new Role { Id = _platformRoleId, Code = $"OidcPlat-{_suffix}", Name = "Rol plataforma OIDC", TargetEntityType = "COMPANY", ProductCode = "plataforma", IsActive = true, CreatedAt = now });
        await db.SaveChangesAsync();

        db.RoleGrants.Add(new RoleGrant { Id = Guid.NewGuid(), RoleId = _tramitesRoleId, PermissionId = tramitesAction.Id, CreatedAt = now });
        db.RoleGrants.Add(new RoleGrant { Id = Guid.NewGuid(), RoleId = _platformRoleId, PermissionId = platformAction.Id, CreatedAt = now });
        db.UserRoleAssignments.Add(new UserRoleAssignment { Id = Guid.CreateVersion7(), TenantId = _tenantId, UserId = _userId, RoleId = _tramitesRoleId, AssignedAt = now, CreatedAt = now });
        db.UserRoleAssignments.Add(new UserRoleAssignment { Id = Guid.CreateVersion7(), TenantId = _tenantId, UserId = _userId, RoleId = _platformRoleId, AssignedAt = now, CreatedAt = now });
        await db.SaveChangesAsync();

        // Garantiza clientes OIDC en el store/caché de ESTA fábrica (carrera con OidcClientSync en suite paralela).
        await EnsureOidcClientsAsync(scope.ServiceProvider);
    }

    private static async Task EnsureOidcClientsAsync(IServiceProvider sp)
    {
        var hosts = sp.GetRequiredService<IProductHosts>();
        var options = sp.GetRequiredService<IOptions<OidcOptions>>().Value;
        var manager = sp.GetRequiredService<IOpenIddictApplicationManager>();

        foreach (var productCode in ProductCodes.All)
        {
            var descriptor = OidcClientSync.ProductClient(productCode, hosts, options);

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    var existing = await manager.FindByClientIdAsync(descriptor.ClientId!);
                    if (existing is null)
                        await manager.CreateAsync(descriptor);
                    else
                        await manager.UpdateAsync(existing, descriptor);
                    break;
                }
                catch (Exception ex) when (ex is OpenIddictExceptions.ConcurrencyException
                                               or OpenIddictExceptions.ValidationException
                                               or Microsoft.EntityFrameworkCore.DbUpdateException
                                               or System.Data.Common.DbException)
                {
                    // ValidationException: otra fábrica creó el mismo cliente entre el Find y el Create (misma carrera
                    // que OidcClientSync). El siguiente intento lo encuentra y lo actualiza.
                    if (attempt >= 3) break;
                }
            }
        }
    }

    public void Dispose()
    {
        using var db = NewDb();
        db.Database.ExecuteSql($"DELETE FROM identity.oidc_tokens WHERE subject = {_userId.ToString()}");
        db.Database.ExecuteSql($"DELETE FROM identity.oidc_authorizations WHERE subject = {_userId.ToString()}");
        db.UserRoleAssignments.Where(a => a.UserId == _userId).ExecuteDelete();
        db.RoleGrants.Where(g => g.RoleId == _tramitesRoleId || g.RoleId == _platformRoleId).ExecuteDelete();
        db.Roles.Where(r => r.Id == _tramitesRoleId || r.Id == _platformRoleId).ExecuteDelete();
        db.RbacActions.Where(a => _actions.Contains(a.Id)).ExecuteDelete();
        db.SecurityModules.Where(m => _modules.Contains(m.Id)).ExecuteDelete();
        db.UserCredentials.Where(c => c.UserId == _userId).ExecuteDelete();
        db.Set<TenantProductEntity>().Where(r => r.TenantId == _tenantId).ExecuteDelete();
        db.TenantConfigAuditLogs.Where(a => a.TenantId == _tenantId).ExecuteDelete();
        db.Users.Where(u => u.Id == _userId).ExecuteDelete();
        db.Tenants.Where(t => t.Id == _tenantId).ExecuteDelete();
    }
}
