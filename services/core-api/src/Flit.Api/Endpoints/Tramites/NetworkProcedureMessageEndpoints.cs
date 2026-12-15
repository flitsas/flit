using System.Security.Claims;
using Flit.Api.Authorization;
using Flit.Api.Endpoints.Auditing;
using Flit.Tramites.Application.Auditing;
using Flit.Tramites.Application.UseCases.ProcedureMessages;
using Flit.Tramites.Domain.ProcedureMessages;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints.Tramites;

/// <summary>
/// Épica #14775 — HU #15079 (B2, D-cabeza): la cabeza de red lee en SOLO LECTURA los hilos del gestor de un trámite de una
/// compañía hija (R4 del contrato), bajo el MISMO grupo <c>/api/v1/tramites/network</c> (policy de cabeza
/// <see cref="GroupHeadReadFilter"/> + auditoría <see cref="NetworkAccessAuditFilter"/> heredadas).
/// <list type="bullet">
///   <item><c>GET /instances/{id}/messages?thread=</c> — <c>gestor-organismo</c> (por defecto) o <c>gestor-plataforma</c>;
///   <c>organismo-plataforma</c> o un hilo inválido ⇒ 404 (G3). No existe POST ni PATCH bajo <c>/network</c>.</item>
///   <item>Acceso = el de <c>GET /network/instances/{id}</c>: alcance + familia (<see cref="ProcedureMessageTramiteAccess.ForRedAsync"/>).</item>
///   <item>Cada lectura que resuelve el dueño publica un desenlace <c>network.messages.list</c> para la auditoría de red.</item>
/// </list>
/// Uso de ejemplo: <c>GET /api/v1/tramites/network/instances/{idDeHija}/messages?thread=gestor-plataforma</c> con token de la
/// cabeza ⇒ 200 con <c>readOnly: true</c>.
/// </summary>
internal static class NetworkProcedureMessageEndpoints
{
    internal static RouteGroupBuilder MapNetworkProcedureMessages(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        group.MapGet("/instances/{id:guid}/messages", ListAsync)
            .RequirePermission(NetworkAttachmentEndpoints.ReadPermission)
            .WithName("NetworkListProcedureMessages")
            .WithSummary("Lista en solo lectura un hilo del gestor del muro de un trámite de la red")
            .Produces<ProcedureMessageThreadResult>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        return group;
    }

    private static async Task<IResult> ListAsync(
        Guid id,
        [FromQuery] string? thread,
        HttpContext http,
        ProcedureMessageTramiteAccess access,
        ListProcedureMessagesHandler handler,
        CancellationToken ct)
    {
        var user = http.User;
        var sub = user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(sub, out var userId))
            return Results.Unauthorized();

        var scope = RequestTenantResolver.ScopeFromItems(http);
        var outcome = await access.ForRedAsync(id, scope, ct).ConfigureAwait(false);
        switch (outcome.Error)
        {
            case null:
                break;
            case ProcedureMessageTramiteAccess.NotFound:
                return ProcedureMessageHttpResults.NotFound();
            case ProcedureMessageTramiteAccess.FamilyForbidden:
                Publish(http, id, outcome.ProcedureTenantId, NetworkAccessVocabulary.Results.Forbidden);
                return ProcedureMessageHttpResults.Forbidden(
                    ProcedureMessageTramiteAccess.FamilyForbidden,
                    "No tienes permiso para ver trámites de esta familia.");
            default:
                return Results.Json(new { error = outcome.Error }, statusCode: StatusCodes.Status403Forbidden);
        }

        var caller = ProcedureMessageCaller.ForRed(userId, scope!);
        var hilo = ProcedureMessageHttpResults.ThreadOrDefault(thread, ProcedureMessageThread.GestorOrganismo);
        var result = await handler.HandleAsync(id, hilo, caller, ct).ConfigureAwait(false);

        Publish(
            http,
            id,
            outcome.ProcedureTenantId,
            result.Status == ProcedureMessageOperationStatus.Ok
                ? NetworkAccessVocabulary.Results.Ok
                : NetworkAccessVocabulary.Results.NotFound);
        return ProcedureMessageHttpResults.ToListResult(result);
    }

    /// <summary>Un desenlace por petición (HU #12361): solo cuando se conoce el dueño del trámite.</summary>
    private static void Publish(HttpContext http, Guid procedureId, Guid? owner, string result)
    {
        if (owner is not { } tenantId)
            return;

        NetworkAccessAuditContext.Publish(http, new NetworkAccessOutcome(
            NetworkAccessVocabulary.Resources.MessagesList,
            result,
            [tenantId],
            ProcedureId: procedureId,
            ProcedureTenantId: tenantId));
    }
}
