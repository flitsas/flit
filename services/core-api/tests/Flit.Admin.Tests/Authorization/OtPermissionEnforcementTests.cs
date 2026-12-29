using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using Flit.Api.Authorization;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Flit.Admin.Tests.Authorization;

/// <summary>
/// HU #13639 (Feature #13100 FA-3/FA-4, Épica #12753) — exigencia del slug OT del Anexo A por ruta, detrás del flag
/// <c>Security:OtPermissionEnforcement:Enabled</c> (apagado por defecto, P2). Las rutas salen de
/// <see cref="OtPermissionMap"/> (90 = Parte 2 del Anexo). Las rutas pueden responder 400/404 por datos: lo que
/// importa es que no pasen a 401/403.
/// <para>Uso de ejemplo: un Theory con MemberData(Rutas) llama cada ruta con el flag encendido.</para>
/// </summary>
public sealed class OtPermissionEnforcementTests : IClassFixture<OtPermissionEnforcementTests.Hosts>
{
    private static readonly string[] SlugsDock =
        [OtPermissionMap.Tramites, OtPermissionMap.Improntas, OtPermissionMap.Reportes, OtPermissionMap.Mandatos];

    private static readonly string[] TodosLosSlugs = [.. OtPermissionMap.BySignature.Values.Distinct()];
    private static readonly Guid TenantOt = Guid.Parse("0e000000-0000-4000-8000-000000013639");

    private readonly WebApplicationFactory<Program> _apagado;
    private readonly WebApplicationFactory<Program> _encendido;

    public OtPermissionEnforcementTests(Hosts hosts)
    {
        _apagado = hosts.Apagado;
        _encendido = hosts.Encendido;
    }

    /// <summary>Un host con el flag por defecto y otro con el flag encendido, compartidos por toda la clase.</summary>
    public sealed class Hosts : IDisposable
    {
        public WebApplicationFactory<Program> Apagado { get; } = new();

        public WebApplicationFactory<Program> Encendido { get; }

        public Hosts() =>
            Encendido = Apagado.WithWebHostBuilder(b => b.UseSetting("Security:OtPermissionEnforcement:Enabled", "true"));

        public void Dispose()
        {
            Encendido.Dispose();
            Apagado.Dispose();
        }
    }

    public static TheoryData<string> Rutas() => Datos(_ => true);

    public static TheoryData<string> RutasDock() => Datos(slug => SlugsDock.Contains(slug));

    public static TheoryData<string> RutasUsuariosEIntegracion() =>
        Datos(slug => slug is OtPermissionMap.Usuarios or OtPermissionMap.Integracion);

    private static TheoryData<string> Datos(Func<string, bool> slugFilter)
    {
        var data = new TheoryData<string>();
        foreach (var kv in OtPermissionMap.BySignature.Where(kv => slugFilter(kv.Value)))
        {
            data.Add(kv.Key);
        }

        return data;
    }

    // ── Cobertura: el mapa es el inventario del Anexo y apunta a rutas reales ──────────────────

    [Fact]
    public void Mapa_Tiene113RutasConElConteoDelAnexoPorSlug()
    {
        // 90 del Anexo A + 2 de la invitación masiva OT (Feature #14420, HU #14425): plantilla y carga, ambas ot.usuarios.manage.
        // + 1 de Reportes: trámites por cliente corporativo del Inicio del organismo (rediseño 2026-11-17).
        // + 1 de Trámites: PDF del tracking del trámite (Épica #14781).
        // + 1 de Usuarios: corregir el rol de una invitación pendiente (HU #14955), ot.usuarios.manage.
        // + 1 de Trámites: conteo por familia de la bandeja (pestañas, Épica #14676).
        // + 3 de Trámites: muro de mensajes del trámite (Épica #14775): listar, publicar y editar.
        // + 12 de Trámites: lote de licencias de tránsito del OT (Épica #14676, HU #15066), mismo slug que adjuntar la LT.
        // + 1 de Trámites: pedir la devolución del estado (HU #15121).
        // + 1 de Mandatos: lectura del mandatario de FLIT desde el organismo (HU #15264).
        OtPermissionMap.BySignature.Should().HaveCount(113);
        OtPermissionMap.BySignature.GroupBy(kv => kv.Value).ToDictionary(g => g.Key, g => g.Count()).Should().BeEquivalentTo(
            new Dictionary<string, int>
            {
                [OtPermissionMap.Tramites] = 47, [OtPermissionMap.Reportes] = 24, [OtPermissionMap.Mandatos] = 12,
                [OtPermissionMap.Mandatarios] = 11, [OtPermissionMap.Usuarios] = 9, [OtPermissionMap.Improntas] = 4,
                [OtPermissionMap.Integracion] = 4, [OtPermissionMap.Documentos] = 2,
            });
    }

    [Fact]
    public void Mapa_CadaFirmaCorrespondeAUnaRutaRegistrada_YLasRutasOtSinSlugSonLas33DelAnexo()
    {
        var registradas = _apagado.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [])
                .Select(m => (Firma: OtPermissionMap.Signature(m, e.RoutePattern.RawText), Endpoint: e)))
            .ToList();

        OtPermissionMap.BySignature.Keys.Except(registradas.Select(r => r.Firma)).Should().BeEmpty("cada ruta del mapa debe existir");

        // Épica #14297: marca y precios del portal se autorizan por rol, sin slug. No cuentan en el Anexo A, pero no pueden
        // quedar abiertos a otros roles OT ni entrar al mapa de permisos.
        static bool EsDelPortal(string firma) => firma.Contains(" /api/v1/admin/ot/portal-", StringComparison.Ordinal);
        var delPortal = registradas.Where(r => EsDelPortal(r.Firma)).ToList();
        delPortal.Should().NotBeEmpty();
        delPortal.Should().OnlyContain(r => r.Endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Any(a => a.Policy == AdminAuthorization.OtAdminOrSuperAdminPolicy));
        OtPermissionMap.BySignature.Keys.Where(EsDelPortal).Should().BeEmpty();

        var conPolicyOt = registradas
            .Where(r => !EsDelPortal(r.Firma))
            .Where(r => r.Endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Any(a =>
                a.Policy == AdminAuthorization.OtModulePolicy || a.Policy == AdminAuthorization.OtAdminOrSuperAdminPolicy))
            .Select(r => r.Firma).Distinct().ToList();
        // 123 + las 2 de la invitación masiva OT (HU #14425) + las 3 del alcance de clientes por usuario
        // (client-companies y GET/PUT client-scope) + clientes-por-familia del Inicio OT + el PDF del tracking (Épica #14781) + corregir el rol de una invitación (HU #14955).
        // + el conteo por familia de la bandeja (Épica #14676; lleva slug, no suma a las 36 sin slug).
        // + las 3 del muro de mensajes del trámite (Épica #14775, slug Tramites).
        // + las 12 del lote de licencias del OT (Épica #14676, HU #15066, slug Tramites).
        // + la devolución de estado del organismo (HU #15121, slug Tramites).
        // + la lectura del mandatario de FLIT desde el organismo (HU #15264, slug Mandatos).
        conPolicyOt.Should().HaveCount(149);
        // Las 33 del Anexo A + las 3 del alcance de clientes: son solo del Admin OT y del Super Admin aunque el Gestor
        // tenga «Usuarios» delegado, así que no llevan slug (un slug las abriría a quien lo tenga). clientes-por-familia
        // sí lleva slug (Reportes), así que no suma aquí.
        conPolicyOt.Except(OtPermissionMap.BySignature.Keys).Should().HaveCount(36);
    }

    // ── AC5: flag apagado (default) → solo política de rol, como hoy ────────────────────────────

    [Fact]
    public void AC5_FlagApagadoPorDefecto()
    {
        _apagado.Services.GetRequiredService<IOptions<OtPermissionEnforcementOptions>>().Value.Enabled.Should().BeFalse();
    }

    [Theory]
    [MemberData(nameof(Rutas))]
    public async Task AC5_FlagApagado_OtAdminSinSlugs_NoRecibe403PorPermiso(string firma)
    {
        var response = await Llamar(_apagado, firma, Token("ot_admin", []));

        await AssertNoBloqueada(response);
    }

    // ── AC1: sin regresión por ruta (Admin OT con los 8 slugs del backfill) ──────────────────────

    [Theory]
    [MemberData(nameof(Rutas))]
    public async Task AC1_FlagEncendido_OtAdminConLosSlugs_ObtieneElMismoEstadoQueConElFlagApagado(string firma)
    {
        var antes = await Llamar(_apagado, firma, Token("ot_admin", []));
        var despues = await Llamar(_encendido, firma, Token("ot_admin", TodosLosSlugs));

        await AssertNoBloqueada(despues);
        despues.StatusCode.Should().Be(antes.StatusCode, firma);
    }

    // ── AC2: cumple OtModule pero sin el slug en su claim → 403 ─────────────────────────────────

    [Theory]
    [MemberData(nameof(Rutas))]
    public async Task AC2_FlagEncendido_OtAdminSinElSlug_403ConCodigoYSlug(string firma)
    {
        var response = await Llamar(_encendido, firma, Token("ot_admin", []));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden, firma);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.Should().Contain("OT_PERMISSION_REQUIRED").And.Contain(OtPermissionMap.BySignature[firma]);
    }

    [Theory]
    [MemberData(nameof(Rutas))]
    public async Task AC2_FlagEncendido_SlugDeOtroModulo_NoAbreLaRuta(string firma)
    {
        var otro = TodosLosSlugs.First(s => s != OtPermissionMap.BySignature[firma]);
        var response = await Llamar(_encendido, firma, Token("ot_admin", [otro]));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden, firma);
    }

    [Fact]
    public async Task SuperAdmin_ConservaSuBypass_ConElFlagEncendido()
    {
        foreach (var firma in new[] { "GET /api/v1/admin/ot/metrics/operational", "GET /api/v1/admin/ot/users", "GET /api/v1/admin/ot/webhooks" })
        {
            var response = await Llamar(_encendido, firma, Token("SuperAdmin", []));
            await AssertNoBloqueada(response);
        }
    }

    [Fact]
    public async Task HU15121_DevolucionEstado_UsuarioOtSinElSlugDeTramites_403()
    {
        const string firma = "POST /api/v1/admin/ot/client-procedures/{id}/devolucion-estado";

        var response = await Llamar(_encendido, firma, Token("ot_admin", [OtPermissionMap.Reportes]));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))
            .Should().Contain("OT_PERMISSION_REQUIRED").And.Contain(OtPermissionMap.Tramites);
    }

    // ── AC3: usuarios OT no admin conservan lo que ven en el dock (slugs 1-4) ────────────────────

    [Theory]
    [MemberData(nameof(RutasDock))]
    public async Task AC3_FlagEncendido_OperadorOtConSlugsDelDock_ConservaElAcceso(string firma)
    {
        var response = await Llamar(_encendido, firma, Token("gestor_tramites_ot", SlugsDock));

        await AssertNoBloqueada(response);
    }

    // ── AC4 (P1): usuarios, invitaciones, webhooks y api-logs solo para ot_admin ─────────────────

    [Theory]
    [MemberData(nameof(RutasUsuariosEIntegracion))]
    public async Task AC4_FlagEncendido_OperadorOtSinAdmin_403_YOtAdminConserva(string firma)
    {
        var operador = await Llamar(_encendido, firma, Token("gestor_tramites_ot", SlugsDock));
        operador.StatusCode.Should().Be(HttpStatusCode.Forbidden, firma);
        (await operador.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("OT_PERMISSION_REQUIRED");

        var admin = await Llamar(_encendido, firma, Token("ot_admin", TodosLosSlugs));
        await AssertNoBloqueada(admin);
    }

    // HU #13655: Usuarios e Integración se exigen al Gestor OT aunque el flag esté apagado (no hay que tocar la base:
    // el 403 sale antes del handler). El ot_admin sin slugs con el flag apagado lo cubre AC5.
    [Theory]
    [MemberData(nameof(RutasUsuariosEIntegracion))]
    public async Task HU13655_FlagApagado_GestorOtSinElSlug_403PorPermiso(string firma)
    {
        var response = await Llamar(_apagado, firma, Token("gestor_tramites_ot", [OtPermissionMap.Tramites, OtPermissionMap.Reportes]));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden, firma);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("OT_PERMISSION_REQUIRED");
    }

    // ── Anexo A §1.4: mandatarios, baúl y prelación se delegan por slug, no por rol ──────────────

    [Theory]
    [MemberData(nameof(RutasDelegables))]
    public async Task FlagEncendido_OperadorOtConElSlug_ObtieneLoMismoQueElOtAdmin(string firma)
    {
        var slug = OtPermissionMap.BySignature[firma];
        var admin = await Llamar(_encendido, firma, Token("ot_admin", TodosLosSlugs));
        var operador = await Llamar(_encendido, firma, Token("gestor_tramites_ot", [slug]));

        await AssertNoBloqueada(operador);
        operador.StatusCode.Should().Be(admin.StatusCode, firma);
    }

    [Theory]
    [MemberData(nameof(RutasDelegables))]
    public async Task FlagEncendido_OperadorOtSinElSlug_403PorPermiso(string firma)
    {
        var response = await Llamar(_encendido, firma, Token("gestor_tramites_ot", SlugsDock));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden, firma);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("OT_PERMISSION_REQUIRED");
    }

    [Theory]
    [MemberData(nameof(RutasDelegables))]
    public async Task FlagApagado_OperadorOtConElSlug_SigueRecibiendo403PorRol(string firma)
    {
        var response = await Llamar(_apagado, firma, Token("gestor_tramites_ot", [OtPermissionMap.BySignature[firma]]));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden, firma);
    }

    public static TheoryData<string> RutasDelegables() =>
        Datos(slug => slug is OtPermissionMap.Mandatarios or OtPermissionMap.Documentos);

    // ── Soporte ──────────────────────────────────────────────────────────────────────────────────

    private static async Task AssertNoBloqueada(HttpResponseMessage response)
    {
        response.StatusCode.Should().NotBe(HttpStatusCode.Unauthorized);
        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))
                .Should().NotContain("OT_PERMISSION_REQUIRED");
        }
    }

    private static async Task<HttpResponseMessage> Llamar(WebApplicationFactory<Program> factory, string firma, string token)
    {
        var partes = firma.Split(' ', 2);
        var ruta = Regex.Replace(partes[1], @"\{\w+\}", _ => Guid.NewGuid().ToString());
        using var request = new HttpRequestMessage(new HttpMethod(partes[0]), ruta);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (partes[0] is "POST" or "PUT" or "PATCH")
        {
            // multipart: attachments y invite/bulk (IFormFile); JSON en el resto evita 415 antes del 403 de permiso.
            request.Content = partes[1].EndsWith("/attachments", StringComparison.Ordinal)
                || partes[1].EndsWith("/invite/bulk", StringComparison.Ordinal)
                ? new MultipartFormDataContent()
                : new StringContent("{}", Encoding.UTF8, "application/json");
        }

        return await factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static string Token(string role, IEnumerable<string> permisos)
    {
        var claims = new List<Claim>
        {
            new("sub", "13639000-0000-4000-8000-000000000001"),
            new("role", role),
            new("role_code", role),
            new("tenant_id", TenantOt.ToString()),
        };
        if (role != "SuperAdmin")
        {
            claims.Add(new Claim("entity_type", "TRANSIT_OFFICE"));
        }

        // ot_admin ya trae consolidado-masivo.download (HU #13369): POST /consolidados/lotes lo exige aparte.
        claims.Add(new Claim("permissions", "consolidado-masivo.download"));
        claims.AddRange(permisos.Select(p => new Claim("permissions", p)));

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://api.flit.co",
            Audience = "flit-api",
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64))), SecurityAlgorithms.HmacSha256),
        });
    }
}
