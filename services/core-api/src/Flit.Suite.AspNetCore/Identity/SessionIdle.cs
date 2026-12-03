using System.Security.Claims;
using Flit.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Flit.Api.Identity;

/// <summary>Tiempos de inactividad de la sesión en segundos (ADR-0097, decisión C).</summary>
public sealed record SessionIdleTimes(int IdleTimeoutSec, int WarnAfterSec);

/// <summary>
/// Tiempos de inactividad de la sesión (ADR-0097, decisión C). Única definición: la configuración real vive en base de
/// datos (HU #14834), por eso es asíncrona.
/// </summary>
public interface ISessionIdlePolicy
{
    Task<SessionIdleTimes> GetAsync(CancellationToken ct);
}

/// <summary>Valores por defecto de la Épica #14492: cierre a los 60 min y aviso a los 55. Solo respaldo si no hay otro registro.</summary>
public sealed class DefaultSessionIdlePolicy : ISessionIdlePolicy
{
    public Task<SessionIdleTimes> GetAsync(CancellationToken ct) => Task.FromResult(new SessionIdleTimes(3600, 3300));
}

/// <summary>Lee <c>security.session_activity.last_activity_at</c> de una sesión; nulo = sin latido registrado.</summary>
public interface ISessionActivityReader
{
    Task<DateTimeOffset?> GetLastActivityAsync(string sid, Guid userId, bool bypassCache, CancellationToken ct);
}

/// <summary>
/// HU #14831 (ADR-0097 B/Cambios operacionales): lectura con caché de 15 s y poda de filas de más de un día.
/// La poda corre en este mismo ciclo (al consultar la base), como máximo una vez cada 10 minutos por proceso.
/// </summary>
public sealed class SessionActivityReader(IIdentityDb db, IMemoryCache cache, TimeProvider clock) : ISessionActivityReader
{
    internal static readonly TimeSpan Ttl = TimeSpan.FromSeconds(15);
    internal static readonly TimeSpan Retention = TimeSpan.FromDays(1);
    internal static readonly TimeSpan PruneEvery = TimeSpan.FromMinutes(10);
    private const int PruneBatch = 500;

    private static long _lastPruneTicks;

    private sealed record Entry(DateTimeOffset? Value);

    public async Task<DateTimeOffset?> GetLastActivityAsync(string sid, Guid userId, bool bypassCache, CancellationToken ct)
    {
        var key = $"session-activity:{userId}:{sid}";
        if (!bypassCache && cache.TryGetValue(key, out Entry? hit) && hit is not null)
            return hit.Value;

        var value = await db.SessionActivities.AsNoTracking()
            .Where(x => x.Sid == sid && x.UserId == userId)
            .Select(x => (DateTimeOffset?)x.LastActivityAt)
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        cache.Set(key, new Entry(value), Ttl);

        await TryPruneAsync(ct).ConfigureAwait(false);
        return value;
    }

    private async Task TryPruneAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var last = Interlocked.Read(ref _lastPruneTicks);
        if (last != 0 && now.UtcTicks - last < PruneEvery.Ticks)
            return;
        if (Interlocked.CompareExchange(ref _lastPruneTicks, now.UtcTicks, last) != last)
            return; // otro hilo ya la lanzó

        try
        {
            await PruneAsync(now, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // La poda es de mantenimiento: un fallo no debe tumbar la petición; se reintenta en el siguiente ciclo.
        }
    }

    /// <summary>Elimina las filas con <c>last_activity_at</c> de más de un día respecto de <paramref name="now"/>. Devuelve cuántas.</summary>
    public async Task<int> PruneAsync(DateTimeOffset now, CancellationToken ct)
    {
        var limit = now - Retention;
        var total = 0;
        while (true)
        {
            var batch = await db.SessionActivities
                .Where(x => x.LastActivityAt < limit).Take(PruneBatch).ToListAsync(ct).ConfigureAwait(false);
            if (batch.Count == 0)
                return total;
            db.SessionActivities.RemoveRange(batch);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            total += batch.Count;
        }
    }
}

/// <summary>
/// HU #14831: corte por inactividad. Opt-in: solo corre si el servicio registró <see cref="ISessionActivityReader"/> e
/// <see cref="ISessionIdlePolicy"/> (core-api). Sin <c>oi_au_id</c> la sesión legacy se ubica por <c>sub</c> + <c>iat</c>.
/// Sin latido, el reloj parte de la emisión del token. El reloj es el del servidor; el cliente no influye.
/// </summary>
internal static class SessionIdleCheck
{
    public static async Task ValidateAsync(TokenValidatedContext context)
    {
        var services = context.HttpContext.RequestServices;
        if (services.GetService<ISessionActivityReader>() is not { } reader || services.GetService<ISessionIdlePolicy>() is not { } policy)
            return;

        var principal = context.Principal;
        if (!Guid.TryParse(principal?.FindFirst("sub")?.Value, out var userId))
            return;

        var sid = SessionIds.FromPrincipal(principal);
        if (sid is null)
            return;

        var clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        var ct = context.HttpContext.RequestAborted;
        var idleTimeoutSec = (await policy.GetAsync(ct).ConfigureAwait(false)).IdleTimeoutSec;
        var last = Activity(await reader.GetLastActivityAsync(sid, userId, bypassCache: false, ct).ConfigureAwait(false), principal);
        if (!IsIdle(last, clock.GetUtcNow(), idleTimeoutSec))
            return;

        // Antes de cortar se confirma sin caché: un latido reciente no puede quedar tapado por una lectura de hasta 15 s.
        last = Activity(await reader.GetLastActivityAsync(sid, userId, bypassCache: true, ct).ConfigureAwait(false), principal);
        if (IsIdle(last, clock.GetUtcNow(), idleTimeoutSec))
            context.Fail(new SessionCutoffException(SessionCutoffReasons.Idle));
    }

    /// <summary>Sin fila de latido, la actividad es el instante en que se emitió el token.</summary>
    private static DateTimeOffset? Activity(DateTimeOffset? row, ClaimsPrincipal? principal) =>
        row ?? SessionIds.IssuedAt(principal);

    internal static bool IsIdle(DateTimeOffset? last, DateTimeOffset now, int idleTimeoutSec) =>
        last is { } l && now - l > TimeSpan.FromSeconds(idleTimeoutSec);
}
