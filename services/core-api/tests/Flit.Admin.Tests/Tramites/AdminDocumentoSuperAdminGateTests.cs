using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Flit.Api.Authorization;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Tramites;

/// <summary>
/// HU #15250 AC3 — las rutas de cambio de documentos exigen el rol Super Admin: el permiso
/// <c>AdminTramiteCargarDocumento</c> ya no basta. Host real sin PostgreSQL, con el repositorio sustituido.
/// </summary>
public sealed class AdminDocumentoSuperAdminGateTests : IClassFixture<AdminDocumentoSuperAdminGateTests.Factory>
{
    private static readonly Guid Tenant = Guid.Parse("a0000000-0000-4000-8000-000000015250");
    private static readonly Guid Tramite = Guid.Parse("a0000000-0003-4000-8000-000000015250");
    private readonly Factory _factory;

    public AdminDocumentoSuperAdminGateTests(Factory factory)
    {
        _factory = factory;
        _factory.Instances.ClearReceivedCalls();
    }

    [Theory]
    [InlineData("GET", "documentos/tipos")]
    [InlineData("POST", "documentos")]
    public async Task OtroRol_ConElPermisoDeCargaAdministrativa_Recibe403(string method, string ruta)
    {
        var response = await SendAsync("AdminCompany", method, ruta);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        _factory.Instances.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData("GET", "documentos/tipos")]
    [InlineData("POST", "documentos")]
    public async Task SuperAdmin_PasaLaPuerta(string method, string ruta)
    {
        var response = await SendAsync("SuperAdmin", method, ruta);

        // El trámite sustituido no existe: 404 significa que la autorización dejó pasar.
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private async Task<HttpResponseMessage> SendAsync(string role, string method, string ruta)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), $"/api/v1/admin/tramites/{Tramite}/{ruta}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(role));
        request.Headers.Add("X-Tenant-Id", Tenant.ToString());
        if (method == "POST")
        {
            var file = new ByteArrayContent("%PDF-1.7"u8.ToArray());
            file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            request.Content = new MultipartFormDataContent
            {
                { file, "file", "x.pdf" },
                { new StringContent("soat"), "tipo" },
                { new StringContent("motivo"), "observacion" },
            };
        }

        return await _factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static string Token(string role) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = "https://api.flit.co",
        Audience = "flit-api",
        Subject = new ClaimsIdentity(
        [
            new Claim("sub", "11111111-1111-1111-1111-111111111111"),
            new Claim("tenant_id", Tenant.ToString()),
            new Claim("role", role),
            new Claim("role_code", role),
            new Claim("permissions", AdminTramiteAuthorization.CargarDocumentoSlug),
        ]),
        Expires = DateTime.UtcNow.AddHours(1),
        SigningCredentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64))), SecurityAlgorithms.HmacSha256),
    });

    public sealed class Factory : WebApplicationFactory<Program>
    {
        public IProcedureInstanceRepository Instances { get; } = Substitute.For<IProcedureInstanceRepository>();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.ConfigureTestServices(services => services.AddScoped(_ => Instances));
        }
    }
}
