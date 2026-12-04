using System.Globalization;
using Flit.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.Tokens;

namespace Flit.Api.Identity;

/// <summary>Motivos con que se corta una sesión (ADR-0097). Viajan en la respuesta 401 <c>SESSION_EXPIRED</c>.</summary>
public static class SessionCutoffReasons
{
    public const string PermissionsChanged = "PERMISSIONS_CHANGED";

    /// <summary>HU #14831: más de <c>idleTimeoutSec</c> sin actividad (reloj del servidor).</summary>
    public const string Idle = "IDLE";
}

/// <summary>Token rechazado porque se emitió antes de la marca de corte del usuario. No lleva datos del usuario.</summary>
public sealed class SessionCutoffException(string reason) : SecurityTokenException("La sesión se cerró.")
{
    public string Reason { get; } = reason;
}

/// <summary>Lee la marca de corte (<c>identity.users.session_valid_after</c>) de un usuario; nula = sin corte.</summary>
public interface ISessionCutoffReader
{
    /// <param name="bypassCache">Para el refresh de OIDC: se lee de la base sin la caché de 15 s.</param>
    Task<DateTimeOffset?> GetAsync(Guid userId, bool bypassCache, CancellationToken ct);
}

internal sealed class SessionCutoffReader(IIdentityDb db, IMemoryCache cache) : ISessionCutoffReader
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(15);

    private sealed record Cutoff(DateTimeOffset? Value);

    public async Task<DateTimeOffset?> GetAsync(Guid userId, bool bypassCache, CancellationToken ct)
    {
        var key = $"session-cutoff:{userId}";
        if (!bypassCache && cache.TryGetValue(key, out Cutoff? hit) && hit is not null)
            return hit.Value;

        var value = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.SessionValidAfter)
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        cache.Set(key, new Cutoff(value), Ttl);
        return value;
    }
}

/// <summary>
/// Épica #14492, HU #14826 (ADR-0097, decisión A1): un token cuyo <c>iat</c> es anterior a la marca de corte del usuario
/// (<c>session_valid_after</c>) deja de servir y la API responde 401 <c>SESSION_EXPIRED</c> con motivo
/// <c>PERMISSIONS_CHANGED</c>. Es opt-in: solo corre si el servicio registró <see cref="ISessionCutoffReader"/>
/// (core-api y core-identity); core-ict, que comparte esta librería, no lo registra y no cambia.
/// Sin marca (nula) o sin <c>iat</c>/<c>sub</c> de usuario (tokens de servicio) no se rechaza nada.
/// </summary>
internal static class SessionCutoffCheck
{
    public static async Task ValidateAsync(TokenValidatedContext context)
    {
        var services = context.HttpContext.RequestServices;
        if (services.GetService<ISessionCutoffReader>() is not { } reader)
            return;

        var principal = context.Principal;
        if (!Guid.TryParse(principal?.FindFirst("sub")?.Value, out var userId))
            return; // token de servicio u otro sin usuario

        if (!long.TryParse(principal?.FindFirst("iat")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var iat))
            return; // sin iat no hay con qué comparar; el emisor de la plataforma siempre lo trae

        var ct = context.HttpContext.RequestAborted;
        var cutoff = await reader.GetAsync(userId, bypassCache: false, ct).ConfigureAwait(false);
        // La caché de 15 s no puede dejar pasar un token que acaba de cortarse: si la lectura cacheada aún lo acepta,
        // se confirma en la base antes de dejarlo seguir.
        if (!IsBeforeCutoff(iat, cutoff))
            cutoff = await reader.GetAsync(userId, bypassCache: true, ct).ConfigureAwait(false);
        if (IsBeforeCutoff(iat, cutoff))
            context.Fail(new SessionCutoffException(SessionCutoffReasons.PermissionsChanged));
    }

    /// <summary>
    /// <c>iat</c> viene en segundos: la marca se trunca a segundos para que un login hecho en el mismo segundo del corte
    /// no se rechace por redondeo (a costa de que un token emitido en ese segundo, justo antes del corte, sobreviva).
    /// </summary>
    internal static bool IsBeforeCutoff(long iatSeconds, DateTimeOffset? cutoff) =>
        cutoff is { } c && iatSeconds < c.ToUnixTimeSeconds();
}
