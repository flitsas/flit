using System.Security.Claims;
using Flit.Api.Identity;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Security;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Admin.Tests.Identity;

/// <summary>HU #14831 (Épica #14492, ADR-0097 B) — cierre por inactividad con el reloj del servidor, y poda.</summary>
public sealed class SessionIdleCheckTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid UserId = Guid.NewGuid();
    private const string Sid = "auth-idle";

    private sealed class FakeClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Env
    {
        public required FlitDbContext Db { get; init; }
        public required FakeClock Clock { get; init; }
        public required IServiceProvider Services { get; init; }
    }

    private static Env Build(bool withPolicy = true)
    {
        var db = new FlitDbContext(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase("idle-" + Guid.NewGuid()).Options);
        var clock = new FakeClock(T0);
        var cache = new MemoryCache(new MemoryCacheOptions());
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<ISessionActivityReader>(new SessionActivityReader(db, cache, clock));
        if (withPolicy)
            services.AddSingleton<ISessionIdlePolicy, DefaultSessionIdlePolicy>();
        return new Env { Db = db, Clock = clock, Services = services.BuildServiceProvider() };
    }

    private static TokenValidatedContext Context(Env env, string? sid = Sid, bool superAdmin = false, DateTimeOffset? issuedAt = null)
    {
        var http = new DefaultHttpContext { RequestServices = env.Services };
        var claims = new List<Claim> { new("sub", UserId.ToString()) };
        if (sid is not null)
            claims.Add(new Claim("oi_au_id", sid));
        if (issuedAt is { } at)
            claims.Add(new Claim("iat", at.ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64));
        if (superAdmin)
            claims.Add(new Claim(ClaimTypes.Role, "SuperAdmin"));
        var scheme = new AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler));
        return new TokenValidatedContext(http, scheme, new JwtBearerOptions())
        {
            Principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")),
        };
    }

    private static async Task Seed(Env env, DateTimeOffset last, string sid = Sid)
    {
        env.Db.SessionActivities.Add(new SessionActivity { Sid = sid, UserId = UserId, LastActivityAt = last });
        await env.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task Mas_de_60_min_sin_actividad_corta_con_IDLE()
    {
        var env = Build();
        await Seed(env, T0.AddMinutes(-61));
        var ctx = Context(env);

        await SessionIdleCheck.ValidateAsync(ctx);

        ctx.Result!.Failure.Should().BeOfType<SessionCutoffException>().Which.Reason.Should().Be("IDLE");
    }

    [Fact]
    public async Task Dentro_de_los_60_min_no_corta()
    {
        var env = Build();
        await Seed(env, T0.AddMinutes(-59));
        var ctx = Context(env);

        await SessionIdleCheck.ValidateAsync(ctx);

        ctx.Result.Should().BeNull();
    }

    [Fact]
    public async Task Super_Admin_tambien_se_cierra()
    {
        var env = Build();
        await Seed(env, T0.AddMinutes(-90));
        var ctx = Context(env, superAdmin: true);

        await SessionIdleCheck.ValidateAsync(ctx);

        ctx.Result!.Failure.Should().BeOfType<SessionCutoffException>().Which.Reason.Should().Be("IDLE");
    }

    [Fact]
    public async Task Token_cortado_por_IDLE_no_revive_al_reutilizarse()
    {
        var env = Build();
        await Seed(env, T0.AddMinutes(-61));
        var primero = Context(env);
        await SessionIdleCheck.ValidateAsync(primero);
        env.Clock.Now = T0.AddMinutes(5);
        var segundo = Context(env);
        await SessionIdleCheck.ValidateAsync(segundo);

        primero.Result!.Failure.Should().BeOfType<SessionCutoffException>();
        segundo.Result!.Failure.Should().BeOfType<SessionCutoffException>();
    }

    [Fact]
    public async Task Latido_reciente_oculto_por_la_cache_no_corta()
    {
        var env = Build();
        await Seed(env, T0.AddMinutes(-61));
        // Una lectura vieja queda en caché; luego llega el latido y el corte debe confirmarse sin caché.
        var reader = env.Services.GetRequiredService<ISessionActivityReader>();
        await reader.GetLastActivityAsync(Sid, UserId, false, default);
        var row = await env.Db.SessionActivities.SingleAsync();
        row.LastActivityAt = T0;
        await env.Db.SaveChangesAsync();
        var ctx = Context(env);

        await SessionIdleCheck.ValidateAsync(ctx);

        ctx.Result.Should().BeNull();
    }

    [Fact]
    public async Task Sin_latido_no_cambia_nada()
    {
        var env = Build();
        var ctx = Context(env);

        await SessionIdleCheck.ValidateAsync(ctx);

        ctx.Result.Should().BeNull();
    }

    [Fact]
    public async Task Legacy_sin_oi_au_id_ni_iat_no_corta()
    {
        var env = Build();
        await Seed(env, T0.AddHours(-5));
        var ctx = Context(env, sid: null);

        await SessionIdleCheck.ValidateAsync(ctx);

        ctx.Result.Should().BeNull();
    }

    [Fact]
    public async Task Legacy_sin_latido_se_cierra_si_el_token_lleva_mas_de_una_hora()
    {
        var env = Build();
        var ctx = Context(env, sid: null, issuedAt: T0.AddMinutes(-61));

        await SessionIdleCheck.ValidateAsync(ctx);

        ctx.Result!.Failure.Should().BeOfType<SessionCutoffException>().Which.Reason.Should().Be("IDLE");
    }

    [Fact]
    public async Task Legacy_recien_emitido_no_se_cierra()
    {
        var env = Build();
        var ctx = Context(env, sid: null, issuedAt: T0.AddMinutes(-10));

        await SessionIdleCheck.ValidateAsync(ctx);

        ctx.Result.Should().BeNull();
    }

    [Fact]
    public async Task Sin_politica_registrada_como_core_ict_no_se_ejecuta()
    {
        var env = Build(withPolicy: false);
        await Seed(env, T0.AddHours(-5));
        var ctx = Context(env);

        await SessionIdleCheck.ValidateAsync(ctx);

        ctx.Result.Should().BeNull();
    }

    [Fact]
    public async Task Poda_borra_las_vencidas_y_conserva_las_vigentes()
    {
        var env = Build();
        await Seed(env, T0.AddDays(-2), "vieja-1");
        await Seed(env, T0.AddHours(-25), "vieja-2");
        await Seed(env, T0.AddHours(-23), "vigente-1");
        await Seed(env, T0, "vigente-2");
        var reader = (SessionActivityReader)env.Services.GetRequiredService<ISessionActivityReader>();

        var borradas = await reader.PruneAsync(T0, default);

        borradas.Should().Be(2);
        (await env.Db.SessionActivities.Select(x => x.Sid).ToListAsync())
            .Should().BeEquivalentTo("vigente-1", "vigente-2");
    }
}
