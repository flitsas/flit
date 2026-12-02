using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Security;
using Microsoft.EntityFrameworkCore;

namespace Flit.Api.Identity;

/// <summary>Tiempos de inactividad de la sesión en segundos (ADR-0097, decisión C).</summary>
public sealed record SessionIdleTimes(int IdleTimeoutSec, int WarnAfterSec);

public interface ISessionIdlePolicy
{
    Task<SessionIdleTimes> GetAsync(CancellationToken ct);
}

public enum SessionPolicyUpdateOutcome
{
    Updated,
    NotPositiveIntegers,
    WarnNotLessThanIdle,
}

public sealed record SessionPolicyMinutes(int IdleTimeoutMinutes, int WarnAfterMinutes);

/// <summary>
/// HU #14834 (Épica #14492): lee y guarda en la configuración global de FLIT (<c>security.session_policy_settings</c>, fila
/// única) los minutos de cierre y de aviso. Sin fila rigen 60 y 55 min (3600 y 3300 s).
/// </summary>
public sealed class SessionIdlePolicyService(IIdentityDb db, TimeProvider clock) : ISessionIdlePolicy
{
    public const int DefaultIdleMinutes = 60;
    public const int DefaultWarnMinutes = 55;

    public async Task<SessionPolicyMinutes> GetMinutesAsync(CancellationToken ct)
    {
        var row = await db.SessionPolicySettings.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == SessionPolicySetting.SingletonId, ct).ConfigureAwait(false);
        return row is null
            ? new SessionPolicyMinutes(DefaultIdleMinutes, DefaultWarnMinutes)
            : new SessionPolicyMinutes(row.IdleTimeoutMinutes, row.WarnAfterMinutes);
    }

    public async Task<SessionIdleTimes> GetAsync(CancellationToken ct)
    {
        var m = await GetMinutesAsync(ct).ConfigureAwait(false);
        return new SessionIdleTimes(m.IdleTimeoutMinutes * 60, m.WarnAfterMinutes * 60);
    }

    /// <summary>Valida (enteros positivos y aviso &lt; cierre) y guarda; si no valida, no escribe nada.</summary>
    public async Task<SessionPolicyUpdateOutcome> UpdateAsync(int idleMinutes, int warnMinutes, Guid? updatedBy, CancellationToken ct)
    {
        if (idleMinutes <= 0 || warnMinutes <= 0 || idleMinutes > MaxMinutes || warnMinutes > MaxMinutes)
            return SessionPolicyUpdateOutcome.NotPositiveIntegers;
        if (warnMinutes >= idleMinutes)
            return SessionPolicyUpdateOutcome.WarnNotLessThanIdle;

        var row = await db.SessionPolicySettings
            .FirstOrDefaultAsync(x => x.Id == SessionPolicySetting.SingletonId, ct).ConfigureAwait(false);
        if (row is null)
        {
            row = new SessionPolicySetting();
            db.SessionPolicySettings.Add(row);
        }

        row.IdleTimeoutMinutes = idleMinutes;
        row.WarnAfterMinutes = warnMinutes;
        row.UpdatedAt = clock.GetUtcNow();
        row.UpdatedBy = updatedBy;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return SessionPolicyUpdateOutcome.Updated;
    }

    /// <summary>Tope de cordura (7 días) para que minutos*60 no desborde ni quede una sesión eterna por error de tipeo.</summary>
    public const int MaxMinutes = 10080;
}
