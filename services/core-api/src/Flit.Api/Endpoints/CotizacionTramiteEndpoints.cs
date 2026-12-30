using Flit.Tramites.Application.UseCases.Cotizacion;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// HU #15304 a #15306 — cotización de un trámite (contrato F4b §4). La empresa de un usuario de compañía sale de su
/// token; una cabeza de red no cotiza trámites de sus hijas (<c>TenantWriteGuard</c>).
/// </summary>
/// <example><c>POST /api/v1/tramites/instances/{id}/quote { "currentQuoteId": null }</c></example>
public static class CotizacionTramiteEndpoints
{
    private const string ErrorEmpresaRequerida = "tenant_requerido";

    public static IEndpointRouteBuilder MapCotizacionTramiteEndpoints(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/api/v1/tramites/instances/{id:guid}").RequireAuthorization();
        grupo.AddEndpointFilter(async (contexto, siguiente) =>
        {
            contexto.HttpContext.Response.Headers.CacheControl = "no-store";
            return await siguiente(contexto);
        });

        grupo.MapGet("/quote", async (
            Guid id, [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId, GetCotizacionTramiteHandler handler, CancellationToken ct) =>
        {
            if (tenantId is not { } empresa || empresa == Guid.Empty)
                return Error(ErrorEmpresaRequerida);

            var (cotizacion, error) = await handler.HandleAsync(id, empresa, ct);
            return error is null ? Results.Ok(cotizacion) : Error(error);
        }).WithName("GetProcedureInstanceQuote");

        grupo.MapPost("/quote", async (
            Guid id,
            [FromHeader(Name = "X-Tenant-Id")] Guid? tenantId,
            CotizarTramiteRequest? request,
            CotizarTramiteHandler handler,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (tenantId is not { } empresa || empresa == Guid.Empty)
                return Error(ErrorEmpresaRequerida);
            if (!CotizacionActor.TryResolve(http.User, out var actorId))
                return CotizacionActor.Requerido();

            var resultado = await handler.HandleAsync(id, empresa, actorId, request?.CurrentQuoteId, ct);
            if (resultado.Error is null)
                return Results.Ok(resultado.Cotizacion);
            if (resultado.ReintentarEnSegundos is not { } segundos)
                return Error(resultado.Error);

            http.Response.Headers.RetryAfter = segundos.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return Results.Json(
                new { error = resultado.Error, retryAfterSeconds = segundos }, statusCode: StatusCodes.Status429TooManyRequests);
        }).WithName("PostProcedureInstanceQuote");

        return app;
    }

    private static IResult Error(string codigo) => Results.Json(new { error = codigo }, statusCode: codigo switch
    {
        ErrorEmpresaRequerida => StatusCodes.Status400BadRequest,
        CotizacionErrores.TramiteNoEncontrado or CotizacionErrores.CotizacionNoEncontrada => StatusCodes.Status404NotFound,
        CotizacionErrores.CotizacionSoloBorrador or CotizacionErrores.ConflictoConcurrencia or CotizacionErrores.CotizacionEnCurso =>
            StatusCodes.Status409Conflict,
        CotizacionErrores.CotizacionNoAplica or CotizacionErrores.VehiculoNoConsultable or CotizacionErrores.VehiculoNoEncontrado
            or CotizacionFueraDeRangoException.Codigo => StatusCodes.Status422UnprocessableEntity,
        CotizacionErrores.RuntNoDisponible or CotizacionErrores.CotizacionNoHabilitada => StatusCodes.Status503ServiceUnavailable,
        _ => throw new ArgumentOutOfRangeException(nameof(codigo)),
    });
}
