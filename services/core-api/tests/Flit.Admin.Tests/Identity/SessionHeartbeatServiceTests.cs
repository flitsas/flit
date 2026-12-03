using System.Security.Claims;
using Flit.Api.Identity;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Security;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Admin.Tests.Identity;

/// <summary>HU #14830 (Épica #14492, ADR-0097 B1/C) — latido de actividad y estado de la sesión.</summary>
public sealed class SessionHeartbeatServiceTests
{
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid OtherUserId = Guid.NewGuid();
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    private const string Sid = "auth-aaa";

    private sealed class FakeClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static ClaimsPrincipal Token(Guid user, string? sid = Sid)
    {
        var claims = new List<Claim> { new("sub", user.ToString()) };
        if (sid is not null)
            claims.Add(new Claim("oi_au_id", sid));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    private static (SessionHeartbeatService Svc, FlitDbContext Db, FakeClock Clock) Build()
    {
        var db = new FlitDbContext(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase("hb-" + Guid.NewGuid()).Options);
        var clock = new FakeClock(T0);
        return (new SessionHeartbeatService(db, new SessionIdlePolicyService(db, clock), clock), db, clock);
    }

    [Fact]
    public async Task Latido_crea_la_fila_con_la_hora_del_servidor()
    {
        var (svc, db, _) = Build();

        var outcome = await svc.RecordAsync(Token(UserId), null, default);

        outcome.Should().Be(HeartbeatOutcome.Recorded);
        var row = await db.SessionActivities.SingleAsync();
        (row.Sid, row.UserId, row.LastActivityAt).Should().Be((Sid, UserId, T0));
    }

    [Fact]
    public async Task Latido_posterior_al_minuto_actualiza_la_misma_fila()
    {
        var (svc, db, clock) = Build();
        await svc.RecordAsync(Token(UserId), Sid, default);

        clock.Now = T0.AddSeconds(61);
        var outcome = await svc.RecordAsync(Token(UserId), Sid, default);

        outcome.Should().Be(HeartbeatOutcome.Recorded);
        (await db.SessionActivities.SingleAsync()).LastActivityAt.Should().Be(T0.AddSeconds(61));
    }

    [Fact]
    public async Task Segundo_latido_antes_de_un_minuto_no_escribe_y_no_falla()
    {
        var (svc, db, clock) = Build();
        await svc.RecordAsync(Token(UserId), null, default);

        clock.Now = T0.AddSeconds(30);
        var outcome = await svc.RecordAsync(Token(UserId), null, default);

        outcome.Should().Be(HeartbeatOutcome.Throttled);
        (await db.SessionActivities.SingleAsync()).LastActivityAt.Should().Be(T0);
    }

    [Fact]
    public async Task Sid_distinto_al_del_token_se_rechaza_y_no_toca_filas()
    {
        var (svc, db, _) = Build();

        var outcome = await svc.RecordAsync(Token(UserId), "auth-de-otra-persona", default);

        outcome.Should().Be(HeartbeatOutcome.Forbidden);
        (await db.SessionActivities.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Fila_del_sid_que_es_de_otra_persona_se_rechaza_sin_modificarla()
    {
        var (svc, db, clock) = Build();
        db.SessionActivities.Add(new SessionActivity { Sid = Sid, UserId = OtherUserId, LastActivityAt = T0 });
        await db.SaveChangesAsync();

        clock.Now = T0.AddMinutes(10);
        var outcome = await svc.RecordAsync(Token(UserId), null, default);

        outcome.Should().Be(HeartbeatOutcome.Forbidden);
        var row = await db.SessionActivities.SingleAsync();
        (row.UserId, row.LastActivityAt).Should().Be((OtherUserId, T0));
    }

    [Fact]
    public async Task Token_sin_oi_au_id_ni_iat_no_tiene_sesion_que_latir()
    {
        var (svc, db, _) = Build();

        var outcome = await svc.RecordAsync(Token(UserId, sid: null), null, default);

        outcome.Should().Be(HeartbeatOutcome.NoSessionId);
        (await db.SessionActivities.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Legacy_con_iat_late_en_la_sesion_de_ese_login()
    {
        var (svc, db, _) = Build();
        var iat = new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", UserId.ToString()), new Claim("iat", iat.ToString(), ClaimValueTypes.Integer64)], "test"));

        var outcome = await svc.RecordAsync(user, null, default);

        outcome.Should().Be(HeartbeatOutcome.Recorded);
        (await db.SessionActivities.SingleAsync()).Sid.Should().Be($"legacy:{UserId}:{iat}");
    }

    [Fact]
    public async Task Estado_devuelve_valores_por_defecto_y_la_ultima_actividad()
    {
        var (svc, _, clock) = Build();
        await svc.RecordAsync(Token(UserId), null, default);
        clock.Now = T0.AddMinutes(5);

        var status = await svc.GetStatusAsync(Token(UserId), default);

        status.Should().Be(new SessionStatus(T0.AddMinutes(5), T0, 3600, 3300));
    }

    [Fact]
    public async Task Estado_sin_latido_no_escribe_nada_y_no_trae_actividad()
    {
        var (svc, db, _) = Build();

        var status = await svc.GetStatusAsync(Token(UserId), default);

        status.LastActivityAt.Should().BeNull();
        (await db.SessionActivities.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Estado_no_muestra_la_actividad_de_otra_persona()
    {
        var (svc, db, _) = Build();
        db.SessionActivities.Add(new SessionActivity { Sid = Sid, UserId = OtherUserId, LastActivityAt = T0 });
        await db.SaveChangesAsync();

        var status = await svc.GetStatusAsync(Token(UserId), default);

        status.LastActivityAt.Should().BeNull();
    }
}
