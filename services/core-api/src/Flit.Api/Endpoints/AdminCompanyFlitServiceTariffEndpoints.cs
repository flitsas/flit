using Flit.Admin.Application.Plataforma.FlitService;
using Flit.Api.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// HU #15297 — Super Admin mantiene el servicio FLIT por compañía, tipo y año. La compañía es la de la ruta;
/// <c>X-Tenant-Id</c> no interviene. Solo <c>SuperAdminPolicy</c>.
/// </summary>
public static class AdminCompanyFlitServiceTariffEndpoints
{
    public static IEndpointRouteBuilder MapAdminCompanyFlitServiceTariffEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup("/api/v1/admin/companies/{tenantId:guid}/flit-service-tariffs/{year:int}")
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithTags("Admin · Plataforma · Cotización");

        group.MapGet("", GetAsync)
            .WithName("AdminCompanyFlitServiceTariffsGet")
            .Produces<FlitServiceTariffYearResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        group.MapPut("", UpdateAsync)
            .WithName("AdminCompanyFlitServiceTariffsUpdate")
            .Produces<FlitServiceTariffYearResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        return app;
    }

    private static async Task<IResult> GetAsync(
        Guid tenantId,
        int year,
        [FromServices] GetFlitServiceTariffYearHandler handler,
        CancellationToken cancellationToken)
    {
        var (result, error) = await handler.HandleAsync(tenantId, year, cancellationToken).ConfigureAwait(false);
        return error is null ? Results.Ok(result) : MontosAnualesHttp.Rechazar(error);
    }

    private static async Task<IResult> UpdateAsync(
        Guid tenantId,
        int year,
        UpdateFlitServiceTariffsRequest request,
        HttpContext httpContext,
        [FromServices] UpdateFlitServiceTariffsHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CotizacionActor.TryResolve(httpContext.User, out var actorId))
            return CotizacionActor.Requerido();

        var (result, error) = await handler
            .HandleAsync(tenantId, year, request, actorId, cancellationToken)
            .ConfigureAwait(false);
        return error is null ? Results.Ok(result) : MontosAnualesHttp.Rechazar(error);
    }
}
