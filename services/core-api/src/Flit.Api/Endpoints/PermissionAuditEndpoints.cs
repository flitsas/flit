using System.Security.Claims;
using Flit.Api.Authorization;
using Flit.Infrastructure.Documents.Tracking;
using Flit.Modules.Security.Application.PermissionOverrides;
using Flit.Modules.Security.Domain.PermissionOverrides;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// HU #13647 (Feature #13101 F-B, Épica #12753) — consulta de la auditoría de permisos individuales.
/// Super Admin: todo (tenantId opcional); los demás: solo su tenant del JWT (otro tenant = 403). Fechas en UTC ISO-8601.
/// </summary>
internal static class PermissionAuditEndpoints
{
    internal static void Map(RouteGroupBuilder group)
    {
        MapPantalla(group);
        MapPdf(group);
    }

    private static void MapPantalla(RouteGroupBuilder group) =>
        group.MapGet("/permission-audit", async (
            ClaimsPrincipal caller, [FromQuery] Guid? userId, [FromQuery] Guid? tenantId, [FromQuery] Guid? actorId,
            [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, [FromQuery] int? page, [FromQuery] int? pageSize,
            QueryPermissionAuditHandler handler, CancellationToken ct) =>
        {
            if (!RequestTenantResolver.TryResolveTenantId(caller, out var callerTenant))
            {
                return Results.Unauthorized();
            }

            try
            {
                var result = await handler.HandleAsync(
                    callerTenant, RequestTenantResolver.IsSuperAdmin(caller), tenantId, userId, actorId, from, to, page, pageSize, ct)
                    .ConfigureAwait(false);
                return Results.Ok(new
                {
                    items = result.Items.Select(r => new
                    {
                        r.Id,
                        r.TenantId,
                        r.TenantName,
                        r.ActorUserId,
                        r.ActorName,
                        r.ActorEmail,
                        r.TargetUserId,
                        r.TargetName,
                        r.TargetEmail,
                        r.ProductCode,
                        r.ModuleCode,
                        r.PermissionSlug,
                        r.PermissionName,
                        r.ModuleName,
                        r.Action,
                        r.Outcome,
                        r.ReasonCode,
                        r.ValueBefore,
                        r.ValueAfter,
                        r.BatchId,
                        CreatedAt = r.CreatedAt.UtcDateTime,
                    }),
                    total = result.Total,
                    page = result.Page,
                    pageSize = result.PageSize,
                });
            }
            catch (PermissionAuditScopeException ex)
            {
                return Results.Json(new { code = "OUT_OF_SCOPE", message = ex.Message }, statusCode: StatusCodes.Status403Forbidden);
            }
        })
        .RequireAuthorization(AdminAuthorization.PermissionOverridesAdminPolicy).WithName("ListPermissionAudit");

    /// <summary>
    /// Feature B (Oleada 2) — PDF de la auditoría: MISMO grupo, MISMA política, MISMO alcance (tenant del JWT; otro tenant → el
    /// MISMO 403 OUT_OF_SCOPE) y MISMOS filtros que /permission-audit; todas las páginas (tope 5 000 → H-1), del más antiguo al
    /// más reciente. Lee los registros del handler: la proyección JSON de la pantalla no cambia.
    /// </summary>
    private static void MapPdf(RouteGroupBuilder group) =>
        group.MapGet("/permission-audit/pdf", async (
            ClaimsPrincipal caller, [FromQuery] Guid? userId, [FromQuery] Guid? tenantId, [FromQuery] Guid? actorId,
            [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to,
            QueryPermissionAuditHandler handler, [Microsoft.AspNetCore.Mvc.FromServices] ITrackingDocumentoPdfGenerator generator, ILoggerFactory loggerFactory, CancellationToken ct) =>
        {
            if (!RequestTenantResolver.TryResolveTenantId(caller, out var callerTenant))
            {
                return Results.Unauthorized();
            }

            var superAdmin = RequestTenantResolver.IsSuperAdmin(caller);
            const int Tamano = QueryPermissionAuditHandler.MaxPageSize;
            return await TrackingDocumentoPdfEndpoints.LeerYArmarAsync(generator, async () =>
            {
                List<PermissionAuditRecord>? todos;
                try
                {
                    todos = await TrackingDocumentoPdfEndpoints.LeerTodoAsync<PermissionAuditRecord>(async n =>
                    {
                        var r = await handler.HandleAsync(callerTenant, superAdmin, tenantId, userId, actorId, from, to, n, Tamano, ct)
                            .ConfigureAwait(false);
                        return (r.Items, r.Total);
                    }, Tamano).ConfigureAwait(false);
                }
                catch (PermissionAuditScopeException ex)
                {
                    return (null, Results.Json(new { code = "OUT_OF_SCOPE", message = ex.Message }, statusCode: StatusCodes.Status403Forbidden));
                }

                if (todos is null)
                    return (null, TrackingDocumentoPdfEndpoints.Fallo(TrackingDocumentoPdfEndpoints.Mensajes.PermisosFallo));
                todos.Reverse(); // la pantalla ordena CreatedAt DESC, Id DESC
                return (AuditoriaPermisosPdfMapper.Mapear(todos, superAdmin, Filtros(todos, userId, actorId, tenantId, from, to)), null);
            }, AuditoriaPermisosPdfMapper.NombreArchivo(userId), TrackingDocumentoPdfEndpoints.Mensajes.PermisosFallo,
                "auditoría de permisos", loggerFactory.CreateLogger("TrackingDocumentoPdf"), ct).ConfigureAwait(false);
        })
        .RequireAuthorization(AdminAuthorization.PermissionOverridesAdminPolicy).WithName("ListPermissionAuditPdf")
        .Produces(StatusCodes.Status200OK, contentType: "application/pdf")
        // MENOR 8j (solo OpenAPI): el 403 de la política y el H-1 (ProblemDetails) del contrato.
        .Produces(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status500InternalServerError);

    /// <summary>Filtros activos en la ficha, por nombre (tomado de los propios registros ya filtrados); sin nombre, «Filtrado».</summary>
    private static List<CampoFicha> Filtros(
        IReadOnlyList<PermissionAuditRecord> r, Guid? userId, Guid? actorId, Guid? tenantId, DateTimeOffset? from, DateTimeOffset? to)
    {
        var f = new List<CampoFicha>();
        if (userId is { } u)
            f.Add(new CampoFicha("Usuario", r.Where(x => x.TargetUserId == u).Select(x => AuditoriaPermisosPdfMapper.Persona(x.TargetName, x.TargetEmail)).FirstOrDefault() ?? "Filtrado"));
        if (actorId is { } a)
            f.Add(new CampoFicha("Administrador", r.Where(x => x.ActorUserId == a).Select(x => AuditoriaPermisosPdfMapper.Persona(x.ActorName, x.ActorEmail)).FirstOrDefault() ?? "Filtrado"));
        if (tenantId is { } t)
            f.Add(new CampoFicha("Compañía", r.Where(x => x.TenantId == t).Select(x => x.TenantName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "Filtrada"));
        if (from is { } d)
            f.Add(new CampoFicha("Desde", Flit.Infrastructure.Documents.FlitDocumentDate.Format(d)));
        if (to is { } h)
            f.Add(new CampoFicha("Hasta", Flit.Infrastructure.Documents.FlitDocumentDate.Format(h)));
        return f;
    }
}
