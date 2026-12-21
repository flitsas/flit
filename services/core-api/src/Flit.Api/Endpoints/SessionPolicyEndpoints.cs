using Flit.Api.Authorization;
using Flit.Api.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// Épica #14492, HU #14834 (ADR-0097 C). Minutos de inactividad y de aviso: configuración GLOBAL de FLIT, bajo
/// Plataforma y exclusiva del SuperAdmin FLIT (mismo permiso que el resto de la configuración de plataforma).
/// </summary>
public static class SessionPolicyEndpoints
{
    public static IEndpointRouteBuilder MapSessionPolicyEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup("/api/v1/admin/plataforma/sesion")
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithTags("Admin · Plataforma · Sesión");

        group.MapGet("/", GetAsync)
            .WithName("AdminPlataformaSesionGet")
            .Produces<SessionPolicyResponse>();

        group.MapPut("/", PutAsync)
            .WithName("AdminPlataformaSesionPut")
            .Produces<SessionPolicyResponse>()
            .Produces(StatusCodes.Status400BadRequest);

        return app;
    }

    private static async Task<IResult> GetAsync([FromServices] SessionIdlePolicyService service, CancellationToken ct)
    {
        var m = await service.GetMinutesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new SessionPolicyResponse(m.IdleTimeoutMinutes, m.WarnAfterMinutes));
    }

    private static async Task<IResult> PutAsync(
        [FromBody] SessionPolicyRequest request,
        HttpContext http,
        [FromServices] SessionIdlePolicyService service,
        CancellationToken ct)
    {
        var outcome = await service
            .UpdateAsync(request.IdleTimeoutMinutes, request.WarnAfterMinutes, SessionHeartbeatService.ResolveUserId(http.User), ct)
            .ConfigureAwait(false);

        return outcome switch
        {
            SessionPolicyUpdateOutcome.Updated => Results.Ok(new SessionPolicyResponse(request.IdleTimeoutMinutes, request.WarnAfterMinutes)),
            SessionPolicyUpdateOutcome.WarnNotLessThanIdle => Results.BadRequest(new
            {
                error = "aviso_mayor_o_igual_que_cierre",
                message = "Los minutos de aviso deben ser menores que los minutos de inactividad.",
            }),
            _ => Results.BadRequest(new
            {
                error = "minutos_invalidos",
                message = $"Los minutos deben ser enteros positivos (máximo {SessionIdlePolicyService.MaxMinutes}).",
            }),
        };
    }
}

public sealed record SessionPolicyRequest(int IdleTimeoutMinutes, int WarnAfterMinutes);

public sealed record SessionPolicyResponse(int IdleTimeoutMinutes, int WarnAfterMinutes);
