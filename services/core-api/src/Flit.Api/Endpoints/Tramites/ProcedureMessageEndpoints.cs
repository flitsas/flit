using System.Security.Claims;
using Flit.Api.Authorization;
using Flit.Api.RateLimiting;
using Flit.Tramites.Application.UseCases.ProcedureMessages;
using Flit.Tramites.Domain.ProcedureMessages;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints.Tramites;

/// <summary>
/// Épica #14775 — HU #15073 (A2, hilo <c>gestor-organismo</c>) y #15078 (B1, hilo <c>gestor-plataforma</c>): muro del
/// trámite para la empresa gestora (R1–R3 del contrato), ADR-0102.
/// <list type="bullet">
///   <item><c>GET|POST /api/v1/tramites/instances/{id}/messages?thread=</c> y <c>PATCH …/{messageId}?thread=</c>;
///   <c>thread</c> por defecto <c>gestor-organismo</c>. Un hilo fuera del enum o no visible ⇒ 404.</item>
///   <item>Acceso = el de <c>GET /api/v1/tramites/instances/{id}</c> (D-quien): tenant del JWT impuesto por
///   <c>TenantEnforcementMiddleware</c> en <c>X-Tenant-Id</c>, <c>FamilyReadEnforcementMiddleware</c> y
///   <see cref="ProcedureMessageTramiteAccess"/> como segunda capa. El parámetro de ruta se llama <c>id</c> para que
///   <c>TenantWriteGuardMiddleware</c> rechace a la cabeza de red que escribe sobre una hija (403 <c>network_write_forbidden</c>).</item>
///   <item>Super Admin ⇒ 403 <c>acceso_denegado</c> (N11): nunca publica con lado GESTOR. El POST lleva la policy
///   <see cref="ProcedureMessageGestorRateLimit.PolicyName"/> (429 sin cuerpo).</item>
/// </list>
/// Uso de ejemplo: <c>POST /api/v1/tramites/instances/{id}/messages?thread=gestor-plataforma { "body": "…" }</c> ⇒ 201.
/// </summary>
internal static class ProcedureMessageEndpoints
{
    public sealed record ProcedureMessageBodyHttpRequest(string? Body);

    internal static IEndpointRouteBuilder MapTramitesProcedureMessageEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup("/api/v1/tramites/instances/{id:guid}")
            .RequireAuthorization()
            .WithTags("Trámites · Mensajes por trámite");

        group.MapGet("/messages", ListAsync)
            .WithName("TramitesListProcedureMessages")
            .WithSummary("Lista un hilo del muro del trámite para la empresa gestora (gestor-organismo o gestor-plataforma)")
            .Produces<ProcedureMessageThreadResult>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPost("/messages", PublishAsync)
            .RequireProcedureMessageGestorRateLimit()
            .WithName("TramitesPublishProcedureMessage")
            .WithSummary("Publica un mensaje de la empresa gestora en un hilo del muro y registra el despacho de correo")
            .Produces<ProcedureMessageItem>(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity)
            .Produces(StatusCodes.Status429TooManyRequests);

        group.MapPatch("/messages/{messageId:guid}", EditAsync)
            .WithName("TramitesEditProcedureMessage")
            .WithSummary("Edita un mensaje propio de la empresa gestora conservando su historial")
            .Produces<ProcedureMessageItem>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        return app;
    }

    private static async Task<IResult> ListAsync(
        Guid id,
        [FromQuery] string? thread,
        [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
        HttpContext http,
        ProcedureMessageTramiteAccess access,
        ListProcedureMessagesHandler handler,
        CancellationToken ct)
    {
        var (caller, error) = await AuthorizeAsync(id, tenantId, http, access, ct).ConfigureAwait(false);
        if (error is not null)
            return error;

        var result = await handler.HandleAsync(id, ThreadOrDefault(thread), caller!, ct).ConfigureAwait(false);
        return ProcedureMessageHttpResults.ToListResult(result);
    }

    private static async Task<IResult> PublishAsync(
        Guid id,
        [FromQuery] string? thread,
        [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
        [FromBody] ProcedureMessageBodyHttpRequest? body,
        HttpContext http,
        ProcedureMessageTramiteAccess access,
        PublishProcedureMessageHandler handler,
        CancellationToken ct)
    {
        var (caller, error) = await AuthorizeAsync(id, tenantId, http, access, ct).ConfigureAwait(false);
        if (error is not null)
            return error;

        var result = await handler.HandleAsync(id, ThreadOrDefault(thread), body?.Body, caller!, ct).ConfigureAwait(false);
        return ProcedureMessageHttpResults.ToPublishResult(
            result,
            msg => $"/api/v1/tramites/instances/{id}/messages/{msg.Id}");
    }

    private static async Task<IResult> EditAsync(
        Guid id,
        Guid messageId,
        [FromQuery] string? thread,
        [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
        [FromBody] ProcedureMessageBodyHttpRequest? body,
        HttpContext http,
        ProcedureMessageTramiteAccess access,
        EditProcedureMessageHandler handler,
        CancellationToken ct)
    {
        var (caller, error) = await AuthorizeAsync(id, tenantId, http, access, ct).ConfigureAwait(false);
        if (error is not null)
            return error;

        var result = await handler.HandleAsync(id, ThreadOrDefault(thread), messageId, body?.Body, caller!, ct).ConfigureAwait(false);
        return ProcedureMessageHttpResults.ToEditResult(result);
    }

    private static string ThreadOrDefault(string? thread) =>
        ProcedureMessageHttpResults.ThreadOrDefault(thread, ProcedureMessageThread.GestorOrganismo);

    /// <summary>
    /// Identidad y acceso del gestor: <c>sub</c> del JWT, Super Admin ⇒ 403, tenant del middleware y la misma regla de acceso
    /// que el detalle del trámite. El lado del autor (GESTOR) lo fija esta ruta, nunca el cuerpo (SP-8).
    /// </summary>
    private static async Task<(ProcedureMessageCaller? Caller, IResult? Error)> AuthorizeAsync(
        Guid id,
        Guid? tenantId,
        HttpContext http,
        ProcedureMessageTramiteAccess access,
        CancellationToken ct)
    {
        var user = http.User;
        var sub = user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(sub, out var userId))
            return (null, Results.Unauthorized());

        if (RequestTenantResolver.IsSuperAdmin(user))
        {
            return (null, ProcedureMessageHttpResults.Forbidden(
                ProcedureMessageErrorCodes.Forbidden,
                "La plataforma usa sus propias rutas del muro; no publica como empresa gestora."));
        }

        if (tenantId is not { } tenant || tenant == Guid.Empty)
            return (null, Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id"));

        var outcome = await access.ForGestorAsync(id, tenant, ct).ConfigureAwait(false);
        switch (outcome.Error)
        {
            case null:
                break;
            case ProcedureMessageTramiteAccess.FamilyForbidden:
                return (null, ProcedureMessageHttpResults.Forbidden(
                    ProcedureMessageTramiteAccess.FamilyForbidden,
                    "No tienes permiso para ver trámites de esta familia."));
            default:
                return (null, ProcedureMessageHttpResults.NotFound());
        }

        var displayName = user.FindFirstValue("name") ?? user.FindFirstValue(ClaimTypes.Name) ?? string.Empty;
        return (ProcedureMessageCaller.ForGestor(userId, displayName, tenant), null);
    }
}
