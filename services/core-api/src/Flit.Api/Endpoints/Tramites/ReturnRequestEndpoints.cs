using System.Security.Claims;
using Flit.Api.Authorization;
using Flit.Tramites.Application.UseCases.ReturnRequests;
using Flit.Tramites.Domain.Tramites.Estados;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Flit.Api.Endpoints.Tramites;

/// <summary>
/// Flujo «devolver estado» de un trámite (HU #15121–#15123, Feature "devolver estado"):
/// <list type="bullet">
/// <item>El organismo solicita la devolución en <c>POST /api/v1/admin/ot/client-procedures/{id}/devolucion-estado</c>
/// (<see cref="AdminOtEndpoints"/>): la empresa dueña del trámite no puede radicarla.</item>
/// <item>GET: consulta el estado de la solicitud (ruta tenant-scoped).</item>
/// <item>POST super-admin: decide (aprueba o rechaza).</item>
/// </list>
/// </summary>
internal static class ReturnRequestEndpoints
{
    // Permiso de super admin para decidir la devolución (HU #15123).
    // Debe registrarse en la tabla de permisos con el slug "tramites.devolucion.decidir".
    private const string DecidirPermission = "tramites.devolucion.decidir";

    internal static IEndpointRouteBuilder MapReturnRequestEndpoints(this IEndpointRouteBuilder app)
    {
        // ── Consulta tenant-scoped ───────────────────────────────────
        // Bajo /instances para que TenantEnforcementMiddleware (Prefix) cubra la ruta (HU #12320 AC3).
        var orgGroup = app
            .MapGroup("/api/v1/tramites/instances")
            .WithTags("Trámites · Devolución de estado")
            .RequireAuthorization();

        // GET /api/v1/tramites/instances/{id}/devolucion-estado
        orgGroup.MapGet("/{id:guid}/devolucion-estado", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            GetReturnRequestHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id.");

            var (result, notFound) = await handler.HandleAsync(
                new GetReturnRequestQuery(id, tenantId.Value), ct);

            if (notFound)
                return Results.Problem(statusCode: 404, title: "Not Found", detail: "Trámite no encontrado.");
            if (result is null)
                return Results.NoContent(); // El trámite existe pero no hay solicitud todavía

            return Results.Ok(result);
        })
        .WithName("TramiteGetReturnRequest")
        .WithSummary("Consulta el estado de la solicitud de devolución de un trámite")
        .Produces(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status404NotFound);

        // ── Endpoint del super admin ──────────────────────────────────────────────────
        var adminGroup = app
            .MapGroup("/api/v1/admin/tramites")
            .WithTags("Trámites · Devolución de estado")
            .RequireAuthorization();

        // POST /api/v1/admin/tramites/{procedureId}/devolucion-estado/decision
        // procedureId (no id): queda fuera del inventario CanWrite de NetworkWriteRejection;
        // la autorización real es RequirePermission(tramites.devolucion.decidir).
        adminGroup.MapPost("/{procedureId:guid}/devolucion-estado/decision", async (
            Guid procedureId,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            DecisionBody? body,
            HttpContext http,
            DecideReturnRequestHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id.");
            if (string.IsNullOrWhiteSpace(body?.Decision))
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta el campo 'decision' (aprobar|rechazar).");

            var userId = ResolveUserId(http.User);
            var userName = ResolveName(http.User);

            var (result, error, errorDetail) = await handler.HandleAsync(new DecideReturnRequestCommand(
                procedureId,
                tenantId.Value,
                body.Decision,
                body.Observaciones,
                userId,
                userName), ct);

            return error switch
            {
                null => Results.Ok(result),
                TramiteEstadoErrores.NoEncontrado => Results.Problem(
                    statusCode: 404, title: "Not Found", detail: "Trámite no encontrado."),
                DecideReturnRequestHandler.SolicitudNoEncontrada => Results.Problem(
                    statusCode: 404, title: error, detail: errorDetail),
                DecideReturnRequestHandler.SolicitudNoEsPendiente => Results.Problem(
                    statusCode: 409, title: error, detail: errorDetail),
                DecideReturnRequestHandler.RuntYaConfirmado => Results.Problem(
                    statusCode: 409, title: error, detail: errorDetail),
                DecideReturnRequestHandler.ConsultaRuntFallida => Results.Problem(
                    statusCode: 503, title: error, detail: errorDetail),
                _ => Results.Problem(statusCode: 422, title: error, detail: errorDetail),
            };
        })
        .RequirePermission(DecidirPermission)
        .WithName("AdminTramiteDecideReturnRequest")
        .WithSummary("Super admin: aprueba o rechaza la solicitud de devolución de estado")
        .Produces(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound)
        .Produces(StatusCodes.Status409Conflict)
        .Produces(StatusCodes.Status422UnprocessableEntity)
        .Produces(StatusCodes.Status503ServiceUnavailable);

        return app;
    }

    private static Guid? ResolveUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    private static string ResolveName(ClaimsPrincipal user) =>
        user.FindFirstValue("name")
        ?? user.FindFirstValue(ClaimTypes.Name)
        ?? user.FindFirstValue("email")
        ?? "usuario";
}

/// <summary>Body del POST del organismo (grupo OT): observaciones de la solicitud.</summary>
internal sealed record ReturnRequestBody(string? Observaciones);

/// <summary>Body del POST super admin: decisión y observaciones.</summary>
internal sealed record DecisionBody(string? Decision, string? Observaciones);
