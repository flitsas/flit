using System.Globalization;
using Flit.Admin.Application.Plataforma.OtTariff;
using Flit.Api.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// HU #15316 — Super Admin mantiene los cobros adicionales de un organismo y año. Son avisos: no suman
/// en el total. Solo <c>SuperAdminPolicy</c>.
/// </summary>
public static class AdminPlataformaOtAdditionalChargeEndpoints
{
    public static IEndpointRouteBuilder MapAdminPlataformaOtAdditionalChargeEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var charges = app.MapGroup("/api/v1/admin/transit-offices/{id:guid}/tariffs/{year:int}/additional-charges")
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithTags("Admin · Plataforma · Cotización");

        charges.MapGet("", ListAsync)
            .WithName("AdminTransitOfficeAdditionalChargesList")
            .Produces<OtAdditionalChargeListResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        charges.MapPost("", CreateAsync)
            .WithName("AdminTransitOfficeAdditionalChargesCreate")
            .Produces<OtAdditionalChargeResponse>(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        charges.MapPut("/{chargeId:guid}", UpdateAsync)
            .WithName("AdminTransitOfficeAdditionalChargesUpdate")
            .Produces<OtAdditionalChargeResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        charges.MapDelete("/{chargeId:guid}", RetireAsync)
            .WithName("AdminTransitOfficeAdditionalChargesRetire")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        return app;
    }

    private static async Task<IResult> ListAsync(
        Guid id,
        int year,
        [FromServices] ListOtAdditionalChargesHandler handler,
        CancellationToken cancellationToken)
    {
        var (list, error, notFound) = await handler.HandleAsync(id, year, cancellationToken).ConfigureAwait(false);
        return error is null ? Results.Ok(list) : Failure(error, notFound);
    }

    private static async Task<IResult> CreateAsync(
        Guid id,
        int year,
        OtAdditionalChargeRequest request,
        HttpContext httpContext,
        [FromServices] CreateOtAdditionalChargeHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CotizacionActor.TryResolve(httpContext.User, out var actorId))
            return CotizacionActor.Requerido();

        var (charge, error, notFound) = await handler
            .HandleAsync(id, year, request, actorId, cancellationToken)
            .ConfigureAwait(false);
        return charge is null
            ? Failure(error!, notFound)
            : Results.Created(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"/api/v1/admin/transit-offices/{id}/tariffs/{year}/additional-charges/{charge.Id}"),
                charge);
    }

    private static async Task<IResult> UpdateAsync(
        Guid id,
        int year,
        Guid chargeId,
        OtAdditionalChargeRequest request,
        HttpContext httpContext,
        [FromServices] UpdateOtAdditionalChargeHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CotizacionActor.TryResolve(httpContext.User, out var actorId))
            return CotizacionActor.Requerido();

        var (charge, error, notFound) = await handler
            .HandleAsync(id, year, chargeId, request, actorId, cancellationToken)
            .ConfigureAwait(false);
        return error is null ? Results.Ok(charge) : Failure(error, notFound);
    }

    private static async Task<IResult> RetireAsync(
        Guid id,
        int year,
        Guid chargeId,
        long? rowVersion,
        HttpContext httpContext,
        [FromServices] RetireOtAdditionalChargeHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CotizacionActor.TryResolve(httpContext.User, out var actorId))
            return CotizacionActor.Requerido();

        var (error, notFound) = await handler
            .HandleAsync(id, year, chargeId, rowVersion, actorId, cancellationToken)
            .ConfigureAwait(false);
        return error is null ? Results.NoContent() : Failure(error, notFound);
    }

    private static IResult Failure(string error, bool notFound) => Results.Json(
        new ErrorResponse(error),
        statusCode: notFound
            ? StatusCodes.Status404NotFound
            : error is OtAdditionalChargeErrors.CobroDuplicado or OtAdditionalChargeErrors.ConflictoConcurrencia
                ? StatusCodes.Status409Conflict
                : StatusCodes.Status422UnprocessableEntity);

    private sealed record ErrorResponse(string Error);
}
