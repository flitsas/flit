using System.Security.Claims;
using Flit.Api.Authorization;
using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Tramites.ValueObjects;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Flit.Api.Endpoints.Tramites;

internal static class PreflightEndpoints
{
    internal static IEndpointRouteBuilder MapTramitesPreflightEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/tramites");

        group.MapPost("/instances/{id:guid}/preflight", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            HttpContext http,
            RunPreflightHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error, existingProcedureInstanceId, vehicleState) = await handler.HandleAsync(id, tenantId.Value, ct);
            return error switch
            {
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found."),
                "not_draft" => Results.Problem(statusCode: 409, title: "Conflict", detail: "Solo se puede correr preflight en borrador o con subsanación activa."),
                // CF-01 (HU #10876) — duplicidad de trámite EN PROCESO por familia (VIN en Matrícula
                // Inicial, placa en Traspaso). El id del trámite existente viaja en las extensions
                // RFC7807 para que el frontend pueda ofrecer "continuar el trámite existente".
                "DUPLICATE_ACTIVE_PROCEDURE" => Results.Problem(
                    statusCode: 409,
                    title: "DUPLICATE_ACTIVE_PROCEDURE",
                    detail: "Ya existe un trámite en proceso para este VIN/placa.",
                    extensions: new Dictionary<string, object?> { ["procedureInstanceId"] = existingProcedureInstanceId }),
                // CF-03 (HU #10877) — precondición registral "vehículo ya matriculado" (doble fuente
                // RUNT/FLIT), bloqueo DURO no subsanable. vehicleStatus/procedureType viajan en las
                // extensions RFC7807 (contrato cerrado en la Feature #10862).
                // Forzar matrícula: el 422 agrega canForce/transitOfficeName/registrationDate.
                VehicleStatePolicy.ErrorCode => VehicleStateProblem.Crear(
                    vehicleState, CompanyTenantAccess.IsSuperAdmin(http.User)),
                // Cambio de carrocería sobre un vehículo que el RUNT no reporta con ninguna: no hay
                // atributo que sustituir. Bloqueo DURO, no subsanable — lo que corresponde es otro
                // tipo de trámite, no completar este.
                VehicleBodyTypePolicy.ErrorCode => Results.Problem(
                    statusCode: 422,
                    title: VehicleBodyTypePolicy.ErrorCode,
                    detail: "El vehículo no tiene carrocería registrada en el RUNT: no es posible radicar un cambio de carrocería.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["procedureType"] = VehicleBodyTypePolicy.ProcedureTypeCambioCarroceria,
                    }),
                _ => Results.Ok(result),
            };
        }).WithName("RunProcedureInstancePreflight");

        // Forzar matrícula (paridad FLIT 1) — SOLO el Admin FLIT (SuperAdmin), en todos los ambientes.
        // Marca el trámite de Matrícula Inicial cuyo vehículo YA figura matriculado (RUNT ACTIVO o APROBADO
        // en FLIT), deja constancia en la bitácora (quién y cuándo) y re-corre el preflight, que a partir de
        // la marca no aplica el bloqueo CF-03 ni al preflight ni al radicar, SOLO para este trámite.
        //   200 → { id, forzada: true, preflight }   (idempotente)
        //   403 → FORZAR_MATRICULA_SOLO_SUPERADMIN   (cualquier otro rol)
        //   422 → FORZAR_MATRICULA_NO_APLICA         (no es matrícula, no hay bloqueo o no es forzable)
        group.MapPost("/instances/{id:guid}/forzar-matricula", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            HttpContext http,
            ForzarMatriculaHandler handler,
            CancellationToken ct) =>
        {
            if (VehicleStateProblem.ForbiddenIfNotSuperAdmin(http.User) is { } forbidden)
                return forbidden;

            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var rawUser = http.User.FindFirstValue("sub") ?? http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            Guid? userId = Guid.TryParse(rawUser, out var parsed) ? parsed : null;

            var (result, error, existingProcedureInstanceId, vehicleState) =
                await handler.HandleAsync(id, tenantId.Value, userId, ct);

            return error switch
            {
                null => Results.Ok(result),
                "not_found" => Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found."),
                "not_draft" => Results.Problem(statusCode: 409, title: "Conflict", detail: "Solo se puede forzar la matrícula en borrador o con subsanación activa."),
                "DUPLICATE_ACTIVE_PROCEDURE" => Results.Problem(
                    statusCode: 409,
                    title: "DUPLICATE_ACTIVE_PROCEDURE",
                    detail: "Ya existe un trámite en proceso para este VIN/placa.",
                    extensions: new Dictionary<string, object?> { ["procedureInstanceId"] = existingProcedureInstanceId }),
                MatriculaForzada.NoAplicaErrorCode => Results.Problem(
                    statusCode: 422,
                    title: MatriculaForzada.NoAplicaErrorCode,
                    detail: "No hay una matrícula previa que forzar: el trámite no es de matrícula inicial, el vehículo no figura matriculado o el estado del vehículo no se pudo confirmar.",
                    extensions: new Dictionary<string, object?> { ["vehicleStatus"] = vehicleState?.VehicleStatus }),
                _ => Results.Problem(statusCode: 422, title: error, detail: "No fue posible forzar la matrícula."),
            };
        }).WithName("ForzarMatriculaProcedureInstance");

        group.MapGet("/instances/{id:guid}/preflight", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            GetPreflightHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var (result, error) = await handler.HandleAsync(id, tenantId.Value, ct);
            return error is "not_found"
                ? Results.Problem(statusCode: 404, title: "Not Found", detail: "Procedure instance not found.")
                : Results.Ok(result); // result puede ser null (sin preflight aún).
        }).WithName("GetProcedureInstancePreflight");

        // HU #10478 — proveedor primario de consulta resuelto para el tenant (por tipo). El wizard lo
        // usa para adaptar la UI (p. ej. ocultar el tipo de documento del propietario cuando el
        // proveedor de placa es Kyverum RUNT, que lo resuelve solo).
        group.MapGet("/consultation-config", async (
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            GetConsultationConfigHandler handler,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            var result = await handler.HandleAsync(tenantId.Value, ct);
            return Results.Ok(result);
        }).WithName("GetTramitesConsultationConfig");

        return app;
    }
}
