using Flit.Infrastructure.Documents.Tracking;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace Flit.Api.Endpoints.Tramites;

/// <summary>
/// Épica #14781 — PDF individual del tracking del trámite (gestor, cliente y Super Admin). Sin permiso nuevo:
/// hereda <c>TenantEnforcementMiddleware</c> y <c>FamilyReadEnforcementMiddleware</c> como el resto de <c>/instances*</c>.
/// </summary>
internal static class TrackingPdfEndpoints
{
    internal static IEndpointRouteBuilder MapTramitesTrackingPdfEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/tramites");

        group.MapGet("/instances/{id:guid}/tracking/pdf", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            GetTrackingPdfContentHandler handler,
            ITrackingPdfGenerator generator,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            if (tenantId is null || tenantId == Guid.Empty)
                return Results.Problem(statusCode: 400, title: "Bad Request", detail: "Falta header X-Tenant-Id");

            (TrackingPdfContent? content, string? error) lectura;
            try
            {
                lectura = await handler.HandleAsync(id, tenantId.Value, ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                return TrackingPdfResults.FalloGeneracion();
            }

            return lectura.error switch
            {
                GetTrackingPdfContentHandler.NoEncontrado => TrackingPdfResults.FueraDeAlcance(),
                GetTrackingPdfContentHandler.FueraDeAlcance => TrackingPdfResults.FueraDeAlcance(StatusCodes.Status403Forbidden),
                GetTrackingPdfContentHandler.DemasiadosMovimientos => TrackingPdfResults.FalloGeneracion(),
                _ => TrackingPdfResults.Archivo(
                    generator, lectura.content!, "tracking", loggerFactory.CreateLogger("TrackingPdf")),
            };
        })
        .WithName("GetProcedureInstanceTrackingPdf")
        .Produces(StatusCodes.Status200OK, contentType: "application/pdf");

        return app;
    }
}
