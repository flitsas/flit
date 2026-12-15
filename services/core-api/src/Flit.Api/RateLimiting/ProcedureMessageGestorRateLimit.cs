using System.Security.Claims;
using System.Threading.RateLimiting;

namespace Flit.Api.RateLimiting;

/// <summary>
/// Épica #14775 (HU #15073, D-sec-1 / SP-18) — policy <c>muro-mensajes-gestor</c> del <c>POST /api/v1/tramites/instances/{id}/messages</c>:
/// ventana fija de 1 minuto POR USUARIO (<c>sub</c> del JWT), tope <see cref="ConfigKey"/> (por defecto
/// <see cref="DefaultPostsPerUserPerMinute"/>), <c>QueueLimit = 0</c>. Al exceder ⇒ 429 sin cuerpo y no se crea fila ni despacho.
/// <para>
/// No usa <c>AddRateLimiter</c>/<c>RequireRateLimiting</c>: ese middleware corre ANTES de <c>UseAuthentication</c> en este host,
/// así que no conoce el <c>sub</c> y todas las peticiones caerían en una sola partición. Es el mismo motivo y el mismo patrón
/// que <see cref="BulkInvitationDryRunLimiter"/>: un filtro de endpoint con el usuario ya autenticado. El contador es por
/// réplica (en memoria): con N réplicas el tope efectivo es N×10, aceptable como freno anti-abuso (diseño §6).
/// </para>
/// <para>
/// CR-2 / SF-2 (riesgo aceptado en ADR-0102 §Riesgos aceptados): el filtro consume el permiso ANTES de que el handler
/// autorice, así que un POST que termina en 403 o 404 (otro tenant, trámite inexistente, hilo no visible) también gasta cupo.
/// Solo afecta al propio usuario autenticado (la partición es su <c>sub</c>). Tampoco hay tope horario ni partición por trámite.
/// </para>
/// </summary>
public static class ProcedureMessageGestorRateLimit
{
    public const string PolicyName = "muro-mensajes-gestor";

    public const string ConfigKey = "ProcedureMessages:GestorPostsPerUserPerMinute";

    public const int DefaultPostsPerUserPerMinute = 10;

    public static IServiceCollection AddProcedureMessageGestorRateLimiter(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddSingleton<ProcedureMessageGestorRateLimiter>();
    }

    /// <summary>Aplica la policy <see cref="PolicyName"/> a la ruta (filtro tras la autenticación).</summary>
    public static RouteHandlerBuilder RequireProcedureMessageGestorRateLimit(this RouteHandlerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddEndpointFilter<ProcedureMessageGestorRateLimitFilter>();
    }
}

/// <summary>Limitador en memoria por usuario de la policy <see cref="ProcedureMessageGestorRateLimit.PolicyName"/>.</summary>
public sealed class ProcedureMessageGestorRateLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter;

    public ProcedureMessageGestorRateLimiter(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var permitLimit = Math.Max(1, configuration.GetValue(
            ProcedureMessageGestorRateLimit.ConfigKey,
            ProcedureMessageGestorRateLimit.DefaultPostsPerUserPerMinute));
        _limiter = PartitionedRateLimiter.Create<string, string>(userKey =>
            RateLimitPartition.GetFixedWindowLimiter(
                userKey,
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitLimit,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true,
                }));
    }

    /// <summary>Consume un permiso del usuario; <c>false</c> = excedió el tope (responder 429).</summary>
    public bool TryAcquire(string userKey)
    {
        using var lease = _limiter.AttemptAcquire(userKey);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}

/// <summary>Filtro del POST del gestor: 429 sin cuerpo antes de tocar el handler.</summary>
internal sealed class ProcedureMessageGestorRateLimitFilter(ProcedureMessageGestorRateLimiter limiter) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var user = context.HttpContext.User;
        var key = user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonimo";
        if (!limiter.TryAcquire(key))
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);

        return await next(context).ConfigureAwait(false);
    }
}
