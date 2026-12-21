using System.Security.Claims;
using Flit.Api.Platform;
using Flit.Modules.Platform.Domain.Access;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Platform;

/// <summary>
/// Épica #14791 · HU #14923 — <c>/api/v1/dr-flit</c> fuera de la exigencia de Trámites, pero solo para los tokens de
/// producto del hub (claim <c>product</c>). El JWT de siempre es Trámites y sigue exigiéndolo (hallazgo de JULES: si
/// no, una empresa con Trámites apagado entraría a DR. FLIT con él).
/// </summary>
public sealed class RequireProductDrFlitTests
{
    private static readonly Guid Tenant = Guid.Parse("14923000-0000-4000-8000-0000000000a1");

    private readonly IProductAccessStore _store = Substitute.For<IProductAccessStore>();

    public RequireProductDrFlitTests()
    {
        // Empresa existente con Trámites APAGADO.
        _store.GetTenantChainAsync(Tenant, Arg.Any<CancellationToken>()).Returns([Tenant]);
        _store.GetTenantsWithProductEnabledAsync(Arg.Any<IReadOnlyList<Guid>>(), "tramites", Arg.Any<CancellationToken>())
            .Returns(new HashSet<Guid>());
    }

    [Fact]
    public async Task TokenDeComparendos_EnDrFlit_NoExigeTramites()
    {
        var (status, reachedNext) = await RunAsync("/api/v1/dr-flit/chat", new Claim("product", "comparendos"));

        reachedNext.Should().BeTrue();
        status.Should().Be(StatusCodes.Status200OK);
    }

    [Fact]
    public async Task JwtDeSiempre_EnDrFlit_SigueExigiendoTramites()
    {
        var (status, reachedNext) = await RunAsync("/api/v1/dr-flit/chat");

        reachedNext.Should().BeFalse();
        status.Should().Be(StatusCodes.Status403Forbidden);
    }

    [Fact]
    public async Task TokenOidcDeTramites_EnDrFlit_SigueExigiendoTramites()
    {
        var (status, reachedNext) = await RunAsync("/api/v1/dr-flit/chat", new Claim("product", "tramites"));

        reachedNext.Should().BeFalse("el servidor OIDC emite el token de Trámites aunque esté apagado si hay roles de plataforma");
        status.Should().Be(StatusCodes.Status403Forbidden);
    }

    [Fact]
    public async Task TokenDeProducto_FueraDeDrFlit_SigueExigiendoTramites()
    {
        var (status, reachedNext) = await RunAsync("/api/v1/tramites/instances", new Claim("product", "comparendos"));

        reachedNext.Should().BeFalse();
        status.Should().Be(StatusCodes.Status403Forbidden);
    }

    private async Task<(int Status, bool ReachedNext)> RunAsync(string path, params Claim[] extra)
    {
        var reached = false;
        var middleware = new RequireProductMiddleware(
            _ => { reached = true; return Task.CompletedTask; },
            Monitor(new ProductAccessOptions { Enforce = true }),
            new MemoryCache(new MemoryCacheOptions()),
            NullLogger<RequireProductMiddleware>.Instance);

        var claims = new List<Claim> { new("sub", Guid.NewGuid().ToString()), new("tenant_id", Tenant.ToString()) };
        claims.AddRange(extra);
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer")),
            RequestServices = new ServiceCollection().AddLogging().AddSingleton(_store).BuildServiceProvider(),
        };
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);
        return (context.Response.StatusCode, reached);
    }

    private static IOptionsMonitor<ProductAccessOptions> Monitor(ProductAccessOptions value)
    {
        var monitor = Substitute.For<IOptionsMonitor<ProductAccessOptions>>();
        monitor.CurrentValue.Returns(value);
        return monitor;
    }
}
