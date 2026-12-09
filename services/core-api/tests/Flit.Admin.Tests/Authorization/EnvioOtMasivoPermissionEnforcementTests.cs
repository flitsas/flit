using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Flit.Admin.Tests.Authorization;

/// <summary>
/// HU #14910 — las rutas del cambio masivo asignado → entregado exigen <c>tramites.enviar-al-ot.masivo</c> (con
/// <c>Security:ModulePermissionEnforcement:Enabled</c> encendido, que es el default). Sin el slug: 403 y no se llega al handler;
/// el SuperAdmin conserva su bypass. NO se reutiliza <c>AdminTramiteCambiarEstado</c>.
/// <para>Uso de ejemplo: <c>Llamar(host, "POST /api/v1/tramites/envio-ot-masivo/vista-previa", Token("Radicador", []))</c> ⇒ 403.</para>
/// </summary>
public sealed class EnvioOtMasivoPermissionEnforcementTests : IClassFixture<EnvioOtMasivoPermissionEnforcementTests.Host>
{
    private const string Slug = "tramites.enviar-al-ot.masivo";
    private static readonly Guid Tenant = Guid.Parse("0c000000-0000-4000-8000-000000014910");
    private static readonly string Lote = Guid.NewGuid().ToString();

    private readonly WebApplicationFactory<Program> _host;

    public EnvioOtMasivoPermissionEnforcementTests(Host host) => _host = host.Encendido;

    /// <summary>Un solo host (flag de permisos por módulo encendido) compartido por toda la clase.</summary>
    public sealed class Host : IDisposable
    {
        private readonly WebApplicationFactory<Program> _base = new();

        public WebApplicationFactory<Program> Encendido { get; }

        public Host() =>
            Encendido = _base.WithWebHostBuilder(b => b.UseSetting("Security:ModulePermissionEnforcement:Enabled", "true"));

        public void Dispose()
        {
            Encendido.Dispose();
            _base.Dispose();
        }
    }

    public static TheoryData<string> Rutas() => new()
    {
        "POST /api/v1/tramites/envio-ot-masivo/vista-previa",
        "POST /api/v1/tramites/envio-ot-masivo/lotes",
        $"GET /api/v1/tramites/envio-ot-masivo/lotes/{Lote}",
        $"GET /api/v1/tramites/envio-ot-masivo/lotes/{Lote}/items",
        $"POST /api/v1/tramites/envio-ot-masivo/lotes/{Lote}/reintentar",
    };

    [Theory]
    [MemberData(nameof(Rutas))]
    public async Task SinElSlug_403(string firma)
    {
        var response = await Llamar(firma, Token("Radicador", ["tramites.read", "tramites.create", "AdminTramiteCambiarEstado"]));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden, firma);
    }

    [Theory]
    [MemberData(nameof(Rutas))]
    public async Task SinToken_401(string firma)
    {
        var response = await Llamar(firma, token: null);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, firma);
    }

    [Theory]
    [InlineData("POST /api/v1/tramites/envio-ot-masivo/vista-previa")]
    [InlineData("POST /api/v1/tramites/envio-ot-masivo/lotes")]
    public async Task ConElSlug_PasaElPermiso_YUnTextoInvalidoEs400SinVeredictos(string firma)
    {
        var response = await Llamar(firma, Token("Radicador", [Slug]));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, firma);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("cabecera_invalida");
    }

    [Theory]
    [InlineData("POST /api/v1/tramites/envio-ot-masivo/vista-previa")]
    [InlineData("POST /api/v1/tramites/envio-ot-masivo/lotes")]
    public async Task SuperAdmin_ConservaSuBypass_SinElClaim(string firma)
    {
        var response = await Llamar(firma, Token("SuperAdmin", []));

        response.StatusCode.Should().NotBe(HttpStatusCode.Forbidden, firma);
        response.StatusCode.Should().NotBe(HttpStatusCode.Unauthorized, firma);
    }

    private async Task<HttpResponseMessage> Llamar(string firma, string? token)
    {
        var partes = firma.Split(' ', 2);
        using var request = new HttpRequestMessage(new HttpMethod(partes[0]), partes[1]);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (partes[0] == "POST")
            request.Content = new StringContent("""{"texto":"esto no es un lote"}""", Encoding.UTF8, "application/json");

        return await _host.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static string Token(string role, IEnumerable<string> permisos)
    {
        var claims = new List<Claim>
        {
            new("sub", "14910000-0000-4000-8000-000000000001"),
            new("role", role),
            new("role_code", role),
            new("tenant_id", Tenant.ToString()),
            new("entity_type", "COMPANY"),
        };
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
