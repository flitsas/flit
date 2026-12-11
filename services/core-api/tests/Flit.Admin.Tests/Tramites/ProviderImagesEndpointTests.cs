using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Flit.Api.Authorization;
using Flit.Modules.Platform.Domain.Access;
using Flit.Queries.Domain.Tenancy;
using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Domain.Entities;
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
/// HU #14951 (Feature #14943) — <c>GET .../biometric-validations/{id}/provider-images/{kind}</c> con el pipeline HTTP real:
/// 403 a quien no es Super Admin (sin tocar el repositorio), 401 al anónimo, y bytes con <c>no-store</c>/<c>nosniff</c> + auditoría.
/// </summary>
public sealed class ProviderImagesEndpointTests : IClassFixture<ProviderImagesEndpointTests.ProviderFactory>
{
    private static readonly Guid TenantA = Guid.Parse("c1000000-0000-4000-8000-0000000000aa");
    private static readonly Guid UserId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 9, 9, 9, 9];

    private readonly ProviderFactory _factory;

    public ProviderImagesEndpointTests(ProviderFactory factory)
    {
        _factory = factory;
        _factory.Repo.ClearReceivedCalls();
        _factory.Audit.ClearReceivedCalls();
    }

    private string Url(string kind) => $"/api/v1/tramites/biometric-validations/{_factory.ValidationId}/provider-images/{kind}";

    [Fact]
    public async Task SuperAdmin_recibe_los_bytes_con_no_store_nosniff_y_queda_auditado()
    {
        var response = await ClientFor("SuperAdmin", null).GetAsync(Url("rostro"), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("image/jpeg");
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        response.Headers.GetValues("X-Content-Type-Options").Should().Contain("nosniff");
        (await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)).Should().Equal(Jpeg);
        await _factory.Audit.Received(1).LogAsync(
            Arg.Is<Flit.Tramites.Application.Identity.IdentityValidationAuditEntry>(e => e.Detail!.Contains("recurso=imagen:rostro")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Imagen_no_devuelta_responde_404()
    {
        var response = await ClientFor("SuperAdmin", null).GetAsync(Url("reverso"), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        await _factory.Audit.DidNotReceiveWithAnyArgs().LogAsync(default!, default);
    }

    [Theory]
    [InlineData("AdminCompany")]
    [InlineData("AdminOT")]
    [InlineData("Radicador")]
    public async Task Los_demas_roles_reciben_403_sin_consultar(string role)
    {
        var response = await ClientFor(role, TenantA).GetAsync(Url("rostro"), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        _factory.Repo.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Anonimo_recibe_401_sin_consultar()
    {
        var response = await _factory.CreateClient().GetAsync(Url("rostro"), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _factory.Repo.ReceivedCalls().Should().BeEmpty();
    }

    private HttpClient ClientFor(string role, Guid? tenant)
    {
        var claims = new List<Claim> { new("sub", UserId.ToString()), new("role", role), new("role_code", role) };
        if (tenant is { } t)
            claims.Add(new Claim("tenant_id", t.ToString()));
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://api.flit.co",
            Audience = "flit-api",
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64))), SecurityAlgorithms.HmacSha256),
        });
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public sealed class ProviderFactory : WebApplicationFactory<Program>
    {
        public Guid ValidationId { get; } = Guid.NewGuid();
        public IProcedureInstanceRepository Repo { get; } = Substitute.For<IProcedureInstanceRepository>();
        public IAttachmentStorage Storage { get; } = Substitute.For<IAttachmentStorage>();
        public IIdentityValidationAuditLog Audit { get; } = Substitute.For<IIdentityValidationAuditLog>();

        public ProviderFactory()
        {
            Repo.GetBiometricByIdAsync(ValidationId, Arg.Any<CancellationToken>()).Returns(new ProcedureInstanceBiometricValidation
            {
                Id = ValidationId,
                TenantId = TenantA,
                Provider = BiometricProviders.Kyverum,
                Status = BiometricEstados.Aprobado,
                FacePhotoPath = "ruta-opaca",
            });
            Storage.OpenReadAsync("ruta-opaca", Arg.Any<CancellationToken>()).Returns(_ => new MemoryStream(Jpeg));
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.ConfigureTestServices(services =>
            {
                services.AddScoped(_ => Repo);
                services.AddScoped(_ => Storage);
                services.AddScoped(_ => Audit);
                services.AddScoped<ITenantScopeResolver>(_ => new SingleScopeResolver());
                services.AddScoped<ITransitOfficeTenantProbe>(_ => new NoTransitOffices());
                var products = Substitute.For<IProductAccessStore>();
                products.GetTenantChainAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                    .Returns(call => (IReadOnlyList<Guid>)[call.ArgAt<Guid>(0)]);
                products.GetTenantsWithProductEnabledAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                    .Returns(call => (IReadOnlySet<Guid>)call.ArgAt<IReadOnlyList<Guid>>(0).ToHashSet());
                services.AddScoped(_ => products);
            });
        }
    }

    private sealed class SingleScopeResolver : ITenantScopeResolver
    {
        public Task<TenantScope> ResolveAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(TenantScope.Single(tenantId));
    }

    private sealed class NoTransitOffices : ITransitOfficeTenantProbe
    {
        public Task<bool> IsTransitOfficeAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);
    }
}
