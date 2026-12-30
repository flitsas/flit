using Flit.Api.Authorization;
using Flit.Tramites.Application.UseCases.Cotizacion;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints.Tramites;

/// <summary>
/// HU #15312 — conciliación con la factura del organismo (contrato F7 §4.1). Todo el grupo exige Super Admin: el 403 sale
/// antes de buscar el trámite y no dice si existe (SG-10).
/// </summary>
/// <example><c>POST …/{id}/quote/reconciliations { "quoteId": "…", "currentReconciliationId": null, "invoiceAmountCop": 350000 }</c></example>
public static class ConciliacionCotizacionEndpoints
{
    private const string ErrorEmpresaRequerida = "tenant_requerido";

    public static IEndpointRouteBuilder MapConciliacionCotizacionEndpoints(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/api/v1/tramites/instances/{id:guid}/quote")
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy);
        grupo.AddEndpointFilter(async (contexto, siguiente) =>
        {
            contexto.HttpContext.Response.Headers.CacheControl = "no-store";
            return await siguiente(contexto);
        });

        grupo.MapGet("/reconciliations", async (
            Guid id, [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId, ListarConciliacionesHandler handler, CancellationToken ct) =>
        {
            if (tenantId is not { } empresa || empresa == Guid.Empty)
                return Error(ErrorEmpresaRequerida);

            var (historial, error) = await handler.HandleAsync(id, empresa, ct);
            return error is null ? Results.Ok(historial) : Error(error);
        }).WithName("GetProcedureInstanceQuoteReconciliations");

        grupo.MapPost("/reconciliations", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            ConciliarCotizacionRequest? request,
            ConciliarCotizacionHandler handler,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (tenantId is not { } empresa || empresa == Guid.Empty)
                return Error(ErrorEmpresaRequerida);
            if (!CotizacionActor.TryResolve(http.User, out var actorId))
                return CotizacionActor.Requerido();

            var (historial, error) = await handler.HandleAsync(id, empresa, actorId, request, ct);
            return error is null ? Results.Json(historial, statusCode: StatusCodes.Status201Created) : Error(error);
        }).WithName("PostProcedureInstanceQuoteReconciliation");

        return app;
    }

    private static IResult Error(string codigo) => Results.Json(new { error = codigo }, statusCode: codigo switch
    {
        ErrorEmpresaRequerida => StatusCodes.Status400BadRequest,
        CotizacionErrores.TramiteNoEncontrado => StatusCodes.Status404NotFound,
        ConciliacionErrores.SoloAprobado or CotizacionErrores.ConflictoConcurrencia => StatusCodes.Status409Conflict,
        ConciliacionErrores.MontoInvalido or ConciliacionErrores.CotizacionAusente or ConciliacionErrores.OrganismoNoDisponible =>
            StatusCodes.Status422UnprocessableEntity,
        _ => throw new ArgumentOutOfRangeException(nameof(codigo)),
    });
}
