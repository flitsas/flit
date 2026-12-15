using System.Security.Claims;
using Flit.Tramites.Application.UseCases.ProcedureMessages;
using Flit.Tramites.Domain.ProcedureMessages;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints.SuperAdmin;

/// <summary>
/// Épica #14775 (HU 2.1, ADR-0091; HU #15078 hilos por canal, ADR-0102) — muro espejo de mensajes por trámite para SuperAdmin
/// en Operación (<c>/api/v1/superadmin/tramites/instances/{id}/messages</c>) con <c>?thread=</c>: <c>organismo-plataforma</c>
/// por defecto (G2) y <c>gestor-plataforma</c> en lectura y escritura; <c>gestor-organismo</c> solo lectura (403 <c>hilo_solo_lectura</c>).
/// Hereda <c>SuperAdminPolicy</c> del grupo <c>/api/v1/superadmin</c>, garantizando <c>403 Forbidden</c>
/// para gestores (<c>AdminCompany</c>, <c>Radicador</c>, jefes de red) y usuarios OT.
/// </summary>
public static class SuperAdminProcedureMessagesEndpoints
{
    public sealed record PublishMessageHttpRequest(string? Body);
    public sealed record EditMessageHttpRequest(string? Body);

    public static void Map(RouteGroupBuilder superAdminGroup)
    {
        var group = superAdminGroup
            .MapGroup("/tramites/instances/{id:guid}/messages")
            .WithTags("SuperAdmin · Mensajes por trámite");

        group.MapGet("", ListAsync)
            .WithName("SuperAdminListProcedureMessages")
            .WithSummary("Lista el muro cronológico de mensajes de un trámite desde Operación (solo SuperAdmin)")
            .Produces<ProcedureMessageThreadResult>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPost("", PublishAsync)
            .WithName("SuperAdminPublishProcedureMessage")
            .WithSummary("Publica un mensaje como SuperAdmin en el muro del trámite y programa correo al OT")
            .Produces<ProcedureMessageItem>(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        group.MapPatch("/{messageId:guid}", EditAsync)
            .WithName("SuperAdminEditProcedureMessage")
            .WithSummary("Edita un mensaje propio del SuperAdmin en el muro del trámite conservando historial")
            .Produces<ProcedureMessageItem>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status422UnprocessableEntity);
    }

    private static async Task<IResult> ListAsync(
        Guid id,
        [FromQuery] string? thread,
        HttpContext httpContext,
        ListProcedureMessagesHandler handler,
        CancellationToken cancellationToken)
    {
        if (!TryBuildSuperAdminCaller(httpContext.User, out var caller))
            return Results.Unauthorized();

        var result = await handler.HandleAsync(id, ProcedureMessageHttpResults.ThreadOrDefault(thread, ProcedureMessageThread.OrganismoPlataforma), caller!, cancellationToken).ConfigureAwait(false);
        return ProcedureMessageHttpResults.ToListResult(result);
    }

    private static async Task<IResult> PublishAsync(
        Guid id,
        [FromQuery] string? thread,
        [FromBody] PublishMessageHttpRequest? body,
        HttpContext httpContext,
        PublishProcedureMessageHandler handler,
        CancellationToken cancellationToken)
    {
        if (!TryBuildSuperAdminCaller(httpContext.User, out var caller))
            return Results.Unauthorized();

        var result = await handler.HandleAsync(id, ProcedureMessageHttpResults.ThreadOrDefault(thread, ProcedureMessageThread.OrganismoPlataforma), body?.Body, caller!, cancellationToken).ConfigureAwait(false);
        return ProcedureMessageHttpResults.ToPublishResult(
            result,
            msg => $"/api/v1/superadmin/tramites/instances/{id}/messages/{msg.Id}");
    }

    private static async Task<IResult> EditAsync(
        Guid id,
        Guid messageId,
        [FromQuery] string? thread,
        [FromBody] EditMessageHttpRequest? body,
        HttpContext httpContext,
        EditProcedureMessageHandler handler,
        CancellationToken cancellationToken)
    {
        if (!TryBuildSuperAdminCaller(httpContext.User, out var caller))
            return Results.Unauthorized();

        var result = await handler.HandleAsync(id, ProcedureMessageHttpResults.ThreadOrDefault(thread, ProcedureMessageThread.OrganismoPlataforma), messageId, body?.Body, caller!, cancellationToken).ConfigureAwait(false);
        return ProcedureMessageHttpResults.ToEditResult(result);
    }

    private static bool TryBuildSuperAdminCaller(ClaimsPrincipal user, out ProcedureMessageCaller? caller)
    {
        caller = null;
        var sub = user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(sub, out var userId))
            return false;

        var displayName = user.FindFirstValue("name")
            ?? user.FindFirstValue(ClaimTypes.Name)
            ?? "Super Administrador";

        caller = ProcedureMessageCaller.ForSuperAdmin(userId, displayName);

        return true;
    }
}
