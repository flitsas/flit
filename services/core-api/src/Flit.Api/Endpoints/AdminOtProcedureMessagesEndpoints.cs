using System.Security.Claims;
using Flit.Admin.Domain.Companies.TransitOffices;
using Flit.Api.Authorization;
using Flit.Tramites.Application.UseCases.ProcedureMessages;
using Flit.Tramites.Domain.ProcedureMessages;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// Épica #14775 (HU 2.1, ADR-0091; HU #15074 hilos por canal, ADR-0102) — muro de mensajes por trámite en el módulo de
/// Organismo de Tránsito. Expone listado, publicación y edición sobre <c>/api/v1/admin/ot/client-procedures/{id}/messages</c>
/// con <c>?thread=</c> (<c>organismo-plataforma</c> por defecto, G2; o <c>gestor-organismo</c>).
/// Protegido por <see cref="AdminAuthorization.OtModulePolicy"/> (excluye <c>ot_caja</c>, gestores y
/// portal público) y <see cref="OtProcedureOutOfScopeFilter"/> (403 si el cliente está fuera del alcance OT).
/// </summary>
public static class AdminOtProcedureMessagesEndpoints
{
    public sealed record PublishMessageHttpRequest(string? Body);
    public sealed record EditMessageHttpRequest(string? Body);

    public static IEndpointRouteBuilder MapAdminOtProcedureMessagesEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app
            .MapGroup("/api/v1/admin/ot/client-procedures/{id:guid}/messages")
            .RequireAuthorization(AdminAuthorization.OtModulePolicy)
            .AddEndpointFilter<OtProcedureOutOfScopeFilter>()
            .WithTags("Admin · OT · Mensajes por trámite");

        group.MapGet("", ListAsync)
            .WithName("AdminOtListProcedureMessages")
            .WithSummary("Lista el muro cronológico de mensajes de un trámite recibido por el OT")
            .Produces<ProcedureMessageThreadResult>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);

        group.MapPost("", PublishAsync)
            .WithName("AdminOtPublishProcedureMessage")
            .WithSummary("Publica un mensaje en el muro del trámite y registra el despacho de correo a la contraparte")
            .Produces<ProcedureMessageItem>(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        group.MapPatch("/{messageId:guid}", EditAsync)
            .WithName("AdminOtEditProcedureMessage")
            .WithSummary("Edita un mensaje propio en el muro del trámite conservando su historial inmutable")
            .Produces<ProcedureMessageItem>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        return app;
    }

    private static async Task<IResult> ListAsync(
        Guid id,
        [FromQuery] Guid? transitOfficeId,
        [FromQuery] string? thread,
        HttpContext httpContext,
        ITransitOfficeCatalog transitOfficeCatalog,
        ListProcedureMessagesHandler handler,
        CancellationToken cancellationToken)
    {
        if (!TryBuildCaller(httpContext.User, transitOfficeId, transitOfficeCatalog, out var caller, out var error))
            return error!;

        var hilo = ProcedureMessageHttpResults.ThreadOrDefault(thread, ProcedureMessageThread.OrganismoPlataforma);
        if (!IsRouteThread(hilo))
            return ProcedureMessageHttpResults.NotFound();

        var result = await handler.HandleAsync(id, hilo, caller!, cancellationToken).ConfigureAwait(false);
        if (result.Value is { } value)
        {
            // Ruta OT (también el SA en el hub): solo organismo-plataforma y gestor-organismo (contrato §1, R5).
            result = ProcedureMessageOperationResult<ProcedureMessageThreadResult>.Ok(value with
            {
                AvailableThreads = value.AvailableThreads.Where(c => IsRouteThread(c.Thread)).ToList(),
            });
        }

        return ProcedureMessageHttpResults.ToListResult(result);
    }

    private static async Task<IResult> PublishAsync(
        Guid id,
        [FromQuery] Guid? transitOfficeId,
        [FromQuery] string? thread,
        [FromBody] PublishMessageHttpRequest? body,
        HttpContext httpContext,
        ITransitOfficeCatalog transitOfficeCatalog,
        PublishProcedureMessageHandler handler,
        CancellationToken cancellationToken)
    {
        if (!TryBuildCaller(httpContext.User, transitOfficeId, transitOfficeCatalog, out var caller, out var error))
            return error!;

        var hilo = ProcedureMessageHttpResults.ThreadOrDefault(thread, ProcedureMessageThread.OrganismoPlataforma);
        if (!IsRouteThread(hilo))
            return ProcedureMessageHttpResults.NotFound();

        var result = await handler.HandleAsync(id, hilo, body?.Body, caller!, cancellationToken).ConfigureAwait(false);
        return ProcedureMessageHttpResults.ToPublishResult(
            result,
            msg => $"/api/v1/admin/ot/client-procedures/{id}/messages/{msg.Id}");
    }

    private static async Task<IResult> EditAsync(
        Guid id,
        Guid messageId,
        [FromQuery] Guid? transitOfficeId,
        [FromQuery] string? thread,
        [FromBody] EditMessageHttpRequest? body,
        HttpContext httpContext,
        ITransitOfficeCatalog transitOfficeCatalog,
        EditProcedureMessageHandler handler,
        CancellationToken cancellationToken)
    {
        if (!TryBuildCaller(httpContext.User, transitOfficeId, transitOfficeCatalog, out var caller, out var error))
            return error!;

        var hilo = ProcedureMessageHttpResults.ThreadOrDefault(thread, ProcedureMessageThread.OrganismoPlataforma);
        if (!IsRouteThread(hilo))
            return ProcedureMessageHttpResults.NotFound();

        var result = await handler.HandleAsync(id, hilo, messageId, body?.Body, caller!, cancellationToken).ConfigureAwait(false);
        return ProcedureMessageHttpResults.ToEditResult(result);
    }

    /// <summary>Hilos de la ruta OT: <c>organismo-plataforma</c> y <c>gestor-organismo</c> (G5; el SA del hub tampoco ve <c>gestor-plataforma</c> aquí).</summary>
    private static bool IsRouteThread(string thread) =>
        string.Equals(thread, ProcedureMessageThread.OrganismoPlataforma, StringComparison.Ordinal)
        || string.Equals(thread, ProcedureMessageThread.GestorOrganismo, StringComparison.Ordinal);

    private static bool TryBuildCaller(
        ClaimsPrincipal user,
        Guid? transitOfficeId,
        ITransitOfficeCatalog transitOfficeCatalog,
        out ProcedureMessageCaller? caller,
        out IResult? error)
    {
        caller = null;
        error = null;

        var sub = user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(sub, out var userId))
        {
            error = Results.Unauthorized();
            return false;
        }

        var isSuperAdmin = user.IsInRole(AdminAuthorization.SuperAdminRole);
        Guid? otTenantId = RequestTenantResolver.ResolveTenantIdOrNull(user);
        Guid? scopedOfficeId = null;

        if (!isSuperAdmin && !otTenantId.HasValue)
        {
            error = Results.Json(
                new { error = "Token inválido: falta claim tenant_id" },
                statusCode: StatusCodes.Status401Unauthorized);
            return false;
        }

        if (isSuperAdmin && transitOfficeId is Guid requestedOffice && requestedOffice != Guid.Empty)
        {
            if (!transitOfficeCatalog.Exists(requestedOffice))
            {
                error = Results.BadRequest(new { error = "transitOfficeId no existe en el catálogo OT." });
                return false;
            }
            scopedOfficeId = requestedOffice;
        }

        var displayName = user.FindFirstValue("name")
            ?? user.FindFirstValue(ClaimTypes.Name)
            ?? (isSuperAdmin ? "Super Administrador" : "Organismo de Tránsito");

        caller = isSuperAdmin
            ? ProcedureMessageCaller.ForSuperAdmin(userId, displayName, scopedOfficeId)
            : ProcedureMessageCaller.ForOt(userId, displayName, otTenantId);

        return true;
    }
}
