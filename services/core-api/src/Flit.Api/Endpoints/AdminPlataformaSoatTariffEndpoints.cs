using Flit.Admin.Application.Plataforma.Soat;
using Flit.Api.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// HU #15298 — Super Admin mantiene los tramos de cilindraje y las primas de renovación SOAT por clase, tramo y
/// año. Solo <c>SuperAdminPolicy</c>.
/// </summary>
public static class AdminPlataformaSoatTariffEndpoints
{
    public const string BandsPath = "/api/v1/admin/plataforma/soat-displacement-bands";

    public static IEndpointRouteBuilder MapAdminPlataformaSoatTariffEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var bands = app.MapGroup(BandsPath)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithTags("Admin · Plataforma · Cotización");

        bands.MapGet("", ListBandsAsync)
            .WithName("AdminPlataformaSoatBandsList")
            .Produces<SoatBandListResponse>(StatusCodes.Status200OK);

        bands.MapPost("", CreateBandAsync)
            .WithName("AdminPlataformaSoatBandsCreate")
            .Produces<SoatBandResponse>(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        bands.MapPut("/{id:guid}", UpdateBandAsync)
            .WithName("AdminPlataformaSoatBandsUpdate")
            .Produces<SoatBandResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        var tariffs = app.MapGroup("/api/v1/admin/plataforma/soat-renewal-tariffs/{year:int}")
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithTags("Admin · Plataforma · Cotización");

        tariffs.MapGet("", GetTariffsAsync)
            .WithName("AdminPlataformaSoatTariffsGet")
            .Produces<SoatTariffYearResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        tariffs.MapPut("", UpdateTariffsAsync)
            .WithName("AdminPlataformaSoatTariffsUpdate")
            .Produces<SoatTariffYearResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        return app;
    }

    private static async Task<IResult> ListBandsAsync(
        [FromServices] ListSoatBandsHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(await handler.HandleAsync(cancellationToken).ConfigureAwait(false));

    private static async Task<IResult> CreateBandAsync(
        CreateSoatBandRequest request,
        HttpContext httpContext,
        [FromServices] CreateSoatBandHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CotizacionActor.TryResolve(httpContext.User, out var actorId))
            return CotizacionActor.Requerido();

        var (band, error) = await handler.HandleAsync(request, actorId, cancellationToken).ConfigureAwait(false);
        return error is null ? Results.Created($"{BandsPath}/{band!.Id}", band) : MontosAnualesHttp.Rechazar(error);
    }

    private static async Task<IResult> UpdateBandAsync(
        Guid id,
        UpdateSoatBandRequest request,
        HttpContext httpContext,
        [FromServices] UpdateSoatBandHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CotizacionActor.TryResolve(httpContext.User, out var actorId))
            return CotizacionActor.Requerido();

        var (band, error) = await handler.HandleAsync(id, request, actorId, cancellationToken).ConfigureAwait(false);
        return error is null ? Results.Ok(band) : MontosAnualesHttp.Rechazar(error);
    }

    private static async Task<IResult> GetTariffsAsync(
        int year,
        [FromServices] GetSoatTariffYearHandler handler,
        CancellationToken cancellationToken)
    {
        var (result, error) = await handler.HandleAsync(year, cancellationToken).ConfigureAwait(false);
        return error is null ? Results.Ok(result) : MontosAnualesHttp.Rechazar(error);
    }

    private static async Task<IResult> UpdateTariffsAsync(
        int year,
        UpdateSoatTariffsRequest request,
        HttpContext httpContext,
        [FromServices] UpdateSoatTariffsHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CotizacionActor.TryResolve(httpContext.User, out var actorId))
            return CotizacionActor.Requerido();

        var (result, error) = await handler.HandleAsync(year, request, actorId, cancellationToken).ConfigureAwait(false);
        return error is null ? Results.Ok(result) : MontosAnualesHttp.Rechazar(error);
    }
}
