using Flit.Admin.Application.Auditing.GetAdminAuditLog;
using Flit.Infrastructure.Documents.Tracking;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Flit.Api.Endpoints.SuperAdmin;

/// <summary>
/// HU #10679: consulta del rastro unificado de auditoría administrativa/seguridad
/// (config + usuarios/roles/permisos/autenticación, HU #10678), con alcance GLOBAL
/// (cross-tenant). Acceso EXCLUSIVO SuperAdmin — el grupo padre ya exige
/// <c>SuperAdminPolicy</c> (ver <see cref="SuperAdminEndpointExtensions"/>).
/// </summary>
internal static class SecurityAuditEndpoints
{
    internal static void Map(RouteGroupBuilder group)
    {
        // GET /api/v1/superadmin/audit — consulta paginada y filtrable del rastro de
        // auditoría (R1–R5 del requerimiento): por usuario (actor o afectado), por
        // compañía gestora u organismo de tránsito (tenantId + tenantType), por módulo,
        // operación, resultado y rango de fechas.
        group.MapGet("/audit", async (
            [FromServices] GetAdminAuditLogHandler handler,
            CancellationToken ct,
            [FromQuery] Guid? userId = null,
            [FromQuery] Guid? tenantId = null,
            [FromQuery] string? tenantType = null,
            [FromQuery] string? module = null,
            [FromQuery] string? operation = null,
            [FromQuery] string? result = null,
            [FromQuery] DateTimeOffset? dateFrom = null,
            [FromQuery] DateTimeOffset? dateTo = null,
            [FromQuery] int? page = null,
            [FromQuery] int? pageSize = null) =>
        {
            var query = new GetAdminAuditLogQuery(
                userId,
                tenantId,
                tenantType,
                module,
                operation,
                result,
                dateFrom,
                dateTo,
                page,
                pageSize);

            var response = await handler.HandleAsync(query, ct).ConfigureAwait(false);

            return Results.Ok(response);
        })
        .WithName("GetAdminAuditLog")
        .WithSummary("Consulta global del rastro de auditoría administrativa/seguridad (SuperAdmin)")
        .WithDescription("Retorna el rastro unificado de auditoría (config + operaciones "
            + "administrativas/seguridad sobre usuarios, roles, permisos y autenticación) "
            + "ordenado por changedAt descendente, paginado y filtrable por usuario "
            + "(actor o afectado), tenant, tenantType, módulo, operación, resultado y rango "
            + "de fechas. Alcance global (cross-tenant). Requiere rol SuperAdmin.")
        .Produces<GetAdminAuditLogResult>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden);

        // Feature B (Oleada 2) — PDF del historial de auditoría: MISMO grupo (SuperAdminPolicy), MISMO handler y MISMOS filtros que
        // GET /audit, todas las páginas (tope 5 000 → H-1), del más antiguo al más reciente. Sin page/pageSize.
        group.MapGet("/audit/pdf", async (
            [FromServices] GetAdminAuditLogHandler handler,
            [FromServices] ITrackingDocumentoPdfGenerator generator,
            [FromServices] Flit.Tramites.Domain.Repositories.IProcedureInstanceRepository nombres,
            [FromServices] ILoggerFactory loggerFactory,
            CancellationToken ct,
            [FromQuery] Guid? userId = null,
            [FromQuery] Guid? tenantId = null,
            [FromQuery] string? tenantType = null,
            [FromQuery] string? module = null,
            [FromQuery] string? operation = null,
            [FromQuery] string? result = null,
            [FromQuery] DateTimeOffset? dateFrom = null,
            [FromQuery] DateTimeOffset? dateTo = null) =>
        {
            const int Tamano = GetAdminAuditLogHandler.MaxPageSize;
            var nombre = userId is { } u ? AuditoriaUsuarioPdfMapper.NombreArchivo(u) : "auditoria-usuarios";
            return await TrackingDocumentoPdfEndpoints.LeerYArmarAsync(generator, async () =>
            {
                var todos = await TrackingDocumentoPdfEndpoints.LeerTodoAsync<AdminAuditLogEntryResponse>(async n =>
                {
                    var r = await handler.HandleAsync(
                        new GetAdminAuditLogQuery(userId, tenantId, tenantType, module, operation, result, dateFrom, dateTo, n, Tamano), ct)
                        .ConfigureAwait(false);
                    return (r.Data, r.TotalCount);
                }, Tamano).ConfigureAwait(false);
                if (todos is null)
                    return (null, TrackingDocumentoPdfEndpoints.Fallo(TrackingDocumentoPdfEndpoints.Mensajes.UsuarioFallo));
                todos.Reverse(); // la pantalla ordena ChangedAt DESC, Id DESC: al revés, del más antiguo al más reciente
                // MENOR 8h: la compañía u organismo filtrado por su nombre (nunca el id) y su tipo por lista blanca.
                string? tenantNombre = null;
                if (tenantId is { } t)
                    tenantNombre = (await nombres.GetTenantNamesAsync([t], ct).ConfigureAwait(false)).TryGetValue(t, out var n) ? n : null;
                return (AuditoriaUsuarioPdfMapper.Mapear(userId, todos,
                    AuditoriaUsuarioPdfMapper.Filtros(module, operation, result, dateFrom, dateTo, tenantNombre, tenantType)), null);
            }, nombre, TrackingDocumentoPdfEndpoints.Mensajes.UsuarioFallo, "auditoría del usuario",
                loggerFactory.CreateLogger("TrackingDocumentoPdf"), ct).ConfigureAwait(false);
        })
        .WithName("GetAdminAuditLogPdf")
        .WithSummary("PDF del historial de auditoría (mismos filtros que la consulta, todas las páginas)")
        .Produces(StatusCodes.Status200OK, contentType: "application/pdf")
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status500InternalServerError);
    }
}
