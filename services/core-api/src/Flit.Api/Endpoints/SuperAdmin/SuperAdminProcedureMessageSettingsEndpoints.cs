using System.Security.Claims;
using Flit.Admin.Application.ProcedureMessages;
using Flit.Admin.Domain.ProcedureMessages;

namespace Flit.Api.Endpoints.SuperAdmin;

/// <summary>
/// SuperAdmin — Configuración general del muro de mensajes por trámite (Épica #14775, HU 1.2).
/// Montado bajo <c>/api/v1/superadmin</c> con <c>SuperAdminPolicy</c>.
/// </summary>
internal static class SuperAdminProcedureMessageSettingsEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/procedure-message-settings", GetAsync)
            .WithName("SuperAdminGetProcedureMessageSettings")
            .WithSummary("Consulta correos Super Admin, límite de caracteres y correos por organismo del muro de mensajes")
            .Produces<ProcedureMessageSettingsSnapshot>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        group.MapPut("/procedure-message-settings", UpdateAsync)
            .WithName("SuperAdminUpdateProcedureMessageSettings")
            .WithSummary("Actualiza la configuración general del muro de mensajes por trámite")
            .Produces<ProcedureMessageSettingsSnapshot>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
    }

    private static async Task<IResult> GetAsync(
        GetProcedureMessageSettingsHandler handler,
        CancellationToken ct)
    {
        var snapshot = await handler.HandleAsync(ct).ConfigureAwait(false);
        return Results.Ok(snapshot);
    }

    private static async Task<IResult> UpdateAsync(
        UpdateProcedureMessageSettingsHttpRequest body,
        HttpContext httpContext,
        ClaimsPrincipal user,
        UpdateProcedureMessageSettingsHandler handler,
        CancellationToken ct)
    {
        var actorId = ResolveUserId(user);
        if (actorId is null)
            return Results.Json(new { error = "actor_not_resolved" }, statusCode: StatusCodes.Status403Forbidden);

        var officeUpdates = (body.TransitOffices ?? [])
            .Select(o => new TransitOfficeRecipientUpdate(o.TransitOfficeId, o.Emails ?? []))
            .ToList();

        var result = await handler.HandleAsync(
            new UpdateProcedureMessageSettingsRequest(
                SuperAdminEmails: body.SuperAdminEmails ?? [],
                MaxCharacters: body.MaxCharacters,
                TransitOffices: officeUpdates,
                ActorUserId: actorId.Value,
                RowVersion: body.RowVersion,
                ClientIp: httpContext.Connection.RemoteIpAddress?.ToString(),
                UserAgent: httpContext.Request.Headers.UserAgent.ToString()),
            ct).ConfigureAwait(false);

        return result.Status switch
        {
            UpdateProcedureMessageSettingsStatus.Ok => Results.Ok(result.Snapshot),
            UpdateProcedureMessageSettingsStatus.Conflict => Results.Conflict(new
            {
                error = "row_version_conflict",
                detail = result.Errors.Count > 0 ? result.Errors[0] : "Conflicto de concurrencia.",
            }),
            UpdateProcedureMessageSettingsStatus.ValidationError => Results.Problem(
                title: "Configuración inválida",
                detail: string.Join(" ", result.Errors),
                statusCode: StatusCodes.Status422UnprocessableEntity,
                extensions: new Dictionary<string, object?> { ["errors"] = result.Errors }),
            _ => Results.BadRequest(),
        };
    }

    private static Guid? ResolveUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id) && id != Guid.Empty ? id : null;
    }
}

public sealed record UpdateProcedureMessageSettingsHttpRequest(
    IReadOnlyList<string>? SuperAdminEmails,
    int MaxCharacters,
    IReadOnlyList<UpdateTransitOfficeRecipientsHttpItem>? TransitOffices,
    long? RowVersion = null);

public sealed record UpdateTransitOfficeRecipientsHttpItem(
    Guid TransitOfficeId,
    IReadOnlyList<string>? Emails);
