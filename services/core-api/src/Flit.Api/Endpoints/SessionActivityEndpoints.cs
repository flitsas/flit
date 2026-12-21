using Flit.Api.Identity;

namespace Flit.Api.Endpoints;

/// <summary>
/// Épica #14492, HU #14830 (ADR-0097 B1). Latido y estado de la sesión del usuario autenticado. Solo el latido escribe
/// <c>last_activity_at</c>; el estado y el resto de la API no lo tocan. No usa X-Tenant-Id: todo sale del token.
/// </summary>
public static class SessionActivityEndpoints
{
    public static IEndpointRouteBuilder MapSessionActivityEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup("/api/v1/me/session").RequireAuthorization();

        group.MapPost("/heartbeat", HeartbeatAsync)
            .WithName("PostSessionHeartbeat")
            .WithSummary("Registra actividad real de la sesión (máx. 1 por minuto por sid)")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status409Conflict);

        group.MapGet("/status", StatusAsync)
            .WithName("GetSessionStatus")
            .WithSummary("Estado de la sesión: hora del servidor, última actividad y tiempos de inactividad")
            .Produces<SessionStatusResponse>()
            .Produces(StatusCodes.Status401Unauthorized);

        return app;
    }

    private static async Task<IResult> HeartbeatAsync(
        HttpContext http,
        SessionHeartbeatService service,
        CancellationToken ct,
        SessionHeartbeatRequest? request = null)
    {
        var outcome = await service.RecordAsync(http.User, request?.Sid, ct).ConfigureAwait(false);
        return outcome switch
        {
            HeartbeatOutcome.Recorded or HeartbeatOutcome.Throttled => Results.NoContent(),
            HeartbeatOutcome.Unauthenticated => Results.Unauthorized(),
            HeartbeatOutcome.Forbidden => Results.Problem(statusCode: 403, title: "Forbidden", detail: "El identificador de sesión no corresponde a este token."),
            _ => Results.Problem(
                statusCode: 409,
                title: "Conflict",
                detail: "Este token no trae identificador de sesión.",
                extensions: new Dictionary<string, object?> { ["code"] = "SESSION_ID_UNAVAILABLE" }),
        };
    }

    private static async Task<IResult> StatusAsync(HttpContext http, SessionHeartbeatService service, CancellationToken ct)
    {
        if (SessionHeartbeatService.ResolveUserId(http.User) is null)
            return Results.Unauthorized();

        var s = await service.GetStatusAsync(http.User, ct).ConfigureAwait(false);
        return Results.Ok(new SessionStatusResponse(s.ServerNow, s.LastActivityAt, s.IdleTimeoutSec, s.WarnAfterSec));
    }
}

/// <summary>Body opcional del latido: si trae <c>sid</c> debe ser el del token.</summary>
public sealed record SessionHeartbeatRequest(string? Sid);

public sealed record SessionStatusResponse(DateTimeOffset ServerNow, DateTimeOffset? LastActivityAt, int IdleTimeoutSec, int WarnAfterSec);
