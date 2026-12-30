using System.Globalization;
using Flit.Admin.Application.Plataforma.OtTariff;
using Flit.Api.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// HU #15294 y #15317 — Super Admin consulta, crea, edita y retira filas del tarifario OT.
/// Lookup interno <c>IOtTariffQuoteLookup</c> para el motor F4a. Solo <c>SuperAdminPolicy</c>.
/// El gestor del trámite no tiene endpoint para escribir el TOTAL del organismo.
/// </summary>
public static class AdminPlataformaOtTariffRowEndpoints
{
    public static IEndpointRouteBuilder MapAdminPlataformaOtTariffRowEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var rows = app.MapGroup("/api/v1/admin/transit-offices/{id:guid}/tariffs/{year:int}")
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithTags("Admin · Plataforma · Cotización");

        rows.MapGet("", ListRowsAsync)
            .WithName("AdminTransitOfficeTariffRowsList")
            .Produces<OtTariffYearRowsResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        rows.MapPatch("/rows/{rowId:guid}", PatchTotalAsync)
            .WithName("AdminTransitOfficeTariffRowsPatchTotal")
            .Produces<OtTariffRowResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        rows.MapPost("/rows", CreateRowAsync)
            .WithName("AdminTransitOfficeTariffRowsCreate")
            .Produces<OtTariffRowResponse>(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        rows.MapPut("/rows/{rowId:guid}", UpdateRowAsync)
            .WithName("AdminTransitOfficeTariffRowsUpdate")
            .Produces<OtTariffRowResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        rows.MapDelete("/rows/{rowId:guid}", RetireRowAsync)
            .WithName("AdminTransitOfficeTariffRowsRetire")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        app.MapGet("/api/v1/admin/plataforma/ot-tariff-options", GetOptionsAsync)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithTags("Admin · Plataforma · Cotización")
            .WithName("AdminPlataformaOtTariffOptions")
            .Produces<OtTariffOptionsResponse>(StatusCodes.Status200OK);

        return app;
    }

    private static async Task<IResult> GetOptionsAsync(
        [FromServices] GetOtTariffOptionsHandler handler, CancellationToken cancellationToken) =>
        Results.Ok(await handler.HandleAsync(cancellationToken).ConfigureAwait(false));

    private static async Task<IResult> ListRowsAsync(
        Guid id,
        int year,
        [FromServices] ListOtTariffRowsHandler handler,
        CancellationToken cancellationToken)
    {
        var (list, error, notFound) = await handler.HandleAsync(id, year, cancellationToken).ConfigureAwait(false);
        return error is null ? Results.Ok(list) : Failure(error, notFound);
    }

    private static async Task<IResult> CreateRowAsync(
        Guid id,
        int year,
        OtTariffRowRequest request,
        HttpContext httpContext,
        [FromServices] CreateOtTariffRowHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CotizacionActor.TryResolve(httpContext.User, out var actorId))
            return CotizacionActor.Requerido();

        var (row, error, notFound) = await handler
            .HandleAsync(id, year, request, actorId, cancellationToken)
            .ConfigureAwait(false);
        return row is null
            ? Failure(error!, notFound)
            : Results.Created(
                string.Create(
                    CultureInfo.InvariantCulture, $"/api/v1/admin/transit-offices/{id}/tariffs/{year}/rows/{row.Id}"),
                row);
    }

    private static async Task<IResult> UpdateRowAsync(
        Guid id,
        int year,
        Guid rowId,
        OtTariffRowRequest request,
        HttpContext httpContext,
        [FromServices] UpdateOtTariffRowHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CotizacionActor.TryResolve(httpContext.User, out var actorId))
            return CotizacionActor.Requerido();

        var (row, error, notFound) = await handler
            .HandleAsync(id, year, rowId, request, actorId, cancellationToken)
            .ConfigureAwait(false);
        return error is null ? Results.Ok(row) : Failure(error, notFound);
    }

    private static async Task<IResult> RetireRowAsync(
        Guid id,
        int year,
        Guid rowId,
        long? rowVersion,
        HttpContext httpContext,
        [FromServices] RetireOtTariffRowHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CotizacionActor.TryResolve(httpContext.User, out var actorId))
            return CotizacionActor.Requerido();

        var (error, notFound) = await handler
            .HandleAsync(id, year, rowId, rowVersion, actorId, cancellationToken)
            .ConfigureAwait(false);
        return error is null ? Results.NoContent() : Failure(error, notFound);
    }

    private static async Task<IResult> PatchTotalAsync(
        Guid id,
        int year,
        Guid rowId,
        PatchOtTariffRowTotalRequest request,
        HttpContext httpContext,
        [FromServices] PatchOtTariffRowTotalHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CotizacionActor.TryResolve(httpContext.User, out var actorId))
            return CotizacionActor.Requerido();

        var (saved, error, notFound) = await handler
            .HandleAsync(id, year, rowId, request, actorId, cancellationToken)
            .ConfigureAwait(false);
        return error is null ? Results.Ok(saved) : Failure(error, notFound);
    }

    private static IResult Failure(string error, bool notFound) => Results.Json(
        new ErrorResponse(error),
        statusCode: notFound
            ? StatusCodes.Status404NotFound
            : error is OtTariffRowErrors.ConflictoConcurrencia
                or OtTariffRowErrors.GranoDuplicado
                or OtTariffRowErrors.TipoFlitDuplicado
                ? StatusCodes.Status409Conflict
                : StatusCodes.Status422UnprocessableEntity);

    private sealed record ErrorResponse(string Error);
}
