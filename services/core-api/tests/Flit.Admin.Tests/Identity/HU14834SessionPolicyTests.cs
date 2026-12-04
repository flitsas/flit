using System.Security.Claims;
using Flit.Api.Authorization;
using Flit.Api.Identity;
using Flit.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Admin.Tests.Identity;

/// <summary>HU #14834 (Épica #14492, ADR-0097 C) — minutos de inactividad y aviso en la configuración global.</summary>
public sealed class HU14834SessionPolicyTests : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    private readonly WebApplicationFactory<Program> _factory;

    public HU14834SessionPolicyTests(WebApplicationFactory<Program> factory) => _factory = factory;

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => T0;
    }

    private static (SessionIdlePolicyService Policy, FlitDbContext Db, SessionHeartbeatService Heartbeat) Build()
    {
        var db = new FlitDbContext(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase("sp-" + Guid.NewGuid()).Options);
        var clock = new FixedClock();
        var policy = new SessionIdlePolicyService(db, clock);
        return (policy, db, new SessionHeartbeatService(db, policy, clock));
    }

    private static ClaimsPrincipal Token() =>
        new(new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString()), new Claim("oi_au_id", "auth-1")], "test"));

    [Fact]
    public async Task Sin_configuracion_guardada_el_estado_devuelve_3600_y_3300()
    {
        var (_, _, hb) = Build();

        var status = await hb.GetStatusAsync(Token(), default);

        (status.IdleTimeoutSec, status.WarnAfterSec).Should().Be((3600, 3300));
    }

    [Fact]
    public async Task Cambio_a_45_y_40_minutos_se_refleja_como_2700_y_2400_segundos()
    {
        var (policy, db, hb) = Build();

        var outcome = await policy.UpdateAsync(45, 40, Guid.NewGuid(), default);

        outcome.Should().Be(SessionPolicyUpdateOutcome.Updated);
        (await db.SessionPolicySettings.CountAsync()).Should().Be(1);
        var status = await hb.GetStatusAsync(Token(), default);
        (status.IdleTimeoutSec, status.WarnAfterSec).Should().Be((2700, 2400));
    }

    [Fact]
    public async Task Segundo_guardado_actualiza_la_misma_fila()
    {
        var (policy, db, _) = Build();
        await policy.UpdateAsync(45, 40, null, default);
        await policy.UpdateAsync(30, 20, null, default);

        (await db.SessionPolicySettings.CountAsync()).Should().Be(1);
        (await policy.GetMinutesAsync(default)).Should().Be(new SessionPolicyMinutes(30, 20));
    }

    [Theory]
    [InlineData(40, 40)]
    [InlineData(40, 50)]
    public async Task Aviso_igual_o_mayor_que_el_cierre_se_rechaza_y_no_guarda(int idle, int warn)
    {
        var (policy, db, _) = Build();

        var outcome = await policy.UpdateAsync(idle, warn, null, default);

        outcome.Should().Be(SessionPolicyUpdateOutcome.WarnNotLessThanIdle);
        (await db.SessionPolicySettings.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-5, -10)]
    [InlineData(60, 0)]
    [InlineData(60, -1)]
    [InlineData(20000, 10)]
    public async Task Valores_no_positivos_o_fuera_de_rango_se_rechazan_y_no_guardan(int idle, int warn)
    {
        var (policy, db, _) = Build();

        var outcome = await policy.UpdateAsync(idle, warn, null, default);

        outcome.Should().Be(SessionPolicyUpdateOutcome.NotPositiveIntegers);
        (await db.SessionPolicySettings.CountAsync()).Should().Be(0);
    }

    // Las pruebas HTTP del arnés (WebApplicationFactory) responden 500 en este entorno aun en las HU ya existentes
    // (AdminBannersAuthorizationTests), así que el rechazo sin permiso se verifica sobre la política exigida por la ruta.
    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    public void Sin_permiso_de_configuracion_de_FLIT_el_cambio_se_rechaza_la_ruta_exige_SuperAdmin(string method)
    {
        var endpoints = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();
        var endpoint = endpoints.Single(e =>
            e.RoutePattern.RawText!.TrimEnd('/') == "/api/v1/admin/plataforma/sesion"
            && e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains(method));

        endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy)
            .Should().Contain(AdminAuthorization.SuperAdminPolicy);
    }
}
