using System.Security.Claims;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Security;
using Microsoft.EntityFrameworkCore;

namespace Flit.Api.Identity;

/// <summary>
/// Tiempos de inactividad de la sesión (ADR-0097, decisión C). Punto de configuración: hoy valores por defecto;
/// HU-11 lo reemplaza por la configuración global de FLIT sin tocar el latido ni el estado.
/// </summary>
public interface ISessionIdlePolicy
{
    int IdleTimeoutSec { get; }

    int WarnAfterSec { get; }
}

/// <summary>Valores por defecto de la Épica #14492: cierre a los 60 min y aviso a los 55.</summary>
public sealed class DefaultSessionIdlePolicy : ISessionIdlePolicy
{
    public int IdleTimeoutSec => 3600;

    public int WarnAfterSec => 3300;
}

public enum HeartbeatOutcome
{
    /// <summary>Se escribió <c>last_activity_at</c>.</summary>
    Recorded,

    /// <summary>Latido aceptado hace menos de un minuto: no se escribe, sin error.</summary>
    Throttled,

    /// <summary>El token no trae identificador de sesión (modo legacy): pendiente de decisión del Líder Técnico.</summary>
    NoSessionId,

    /// <summary>El sid enviado no es el del token, o la fila de ese sid es de otra persona.</summary>
    Forbidden,

    /// <summary>El token no identifica a un usuario.</summary>
    Unauthenticated,
}

public sealed record SessionStatus(DateTimeOffset ServerNow, DateTimeOffset? LastActivityAt, int IdleTimeoutSec, int WarnAfterSec);

/// <summary>
/// Épica #14492, HU #14830 (ADR-0097 B1): único punto que escribe <c>security.session_activity</c>. El identificador de
/// sesión sale SIEMPRE del token (<c>oi_au_id</c> en modo oidc); si el cliente envía uno, debe coincidir. Sin <c>oi_au_id</c>
/// (legacy, el JWT no trae <c>jti</c>) no se inventa uno.
/// </summary>
public sealed class SessionHeartbeatService(IIdentityDb db, ISessionIdlePolicy policy, TimeProvider clock)
{
    public const string SessionIdClaim = "oi_au_id";
    public static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(1);
    private const int MaxSidLength = 128; // security.session_activity.sid

    public async Task<HeartbeatOutcome> RecordAsync(ClaimsPrincipal user, string? requestedSid, CancellationToken ct)
    {
        if (ResolveUserId(user) is not { } userId)
            return HeartbeatOutcome.Unauthenticated;

        var sid = ResolveSid(user);
        if (sid is null)
            return HeartbeatOutcome.NoSessionId;

        if (!string.IsNullOrEmpty(requestedSid) && !string.Equals(requestedSid, sid, StringComparison.Ordinal))
            return HeartbeatOutcome.Forbidden;

        var now = clock.GetUtcNow();
        var row = await db.SessionActivities.FirstOrDefaultAsync(x => x.Sid == sid, ct).ConfigureAwait(false);
        if (row is null)
        {
            db.SessionActivities.Add(new SessionActivity { Sid = sid, UserId = userId, LastActivityAt = now });
        }
        else
        {
            if (row.UserId != userId)
                return HeartbeatOutcome.Forbidden;
            if (now - row.LastActivityAt < MinInterval)
                return HeartbeatOutcome.Throttled;
            row.LastActivityAt = now;
        }

        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            // Carrera por la unicidad del sid: otro latido del mismo sid llegó primero; cuenta como limitado.
            return HeartbeatOutcome.Throttled;
        }

        return HeartbeatOutcome.Recorded;
    }

    public async Task<SessionStatus> GetStatusAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        DateTimeOffset? last = null;
        if (ResolveSid(user) is { } sid && ResolveUserId(user) is { } userId)
        {
            last = await db.SessionActivities.AsNoTracking()
                .Where(x => x.Sid == sid && x.UserId == userId)
                .Select(x => (DateTimeOffset?)x.LastActivityAt)
                .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        }

        return new SessionStatus(clock.GetUtcNow(), last, policy.IdleTimeoutSec, policy.WarnAfterSec);
    }

    internal static string? ResolveSid(ClaimsPrincipal user)
    {
        var sid = user.FindFirst(SessionIdClaim)?.Value;
        return string.IsNullOrWhiteSpace(sid) || sid.Length > MaxSidLength ? null : sid;
    }

    internal static Guid? ResolveUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(raw, out var id) ? id : null;
    }
}
