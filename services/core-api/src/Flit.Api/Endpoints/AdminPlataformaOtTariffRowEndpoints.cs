using System.Security.Claims;
using Flit.Admin.Application.Plataforma.OtTariff;
using Flit.Api.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// HU #15294 — Super Admin consulta filas vigentes del tarifario OT y corrige TOTAL.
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
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        return app;
    }

    private static async Task<IResult> ListRowsAsync(
        Guid id,
        int year,
        [FromServices] ListOtTariffRowsHandler handler,
        CancellationToken cancellationToken)
    {
        var (list, error, notFound) = await handler.HandleAsync(id, year, cancellationToken).ConfigureAwait(false);
        if (notFound)
            return Results.NotFound(new ErrorResponse(error!));
        if (error is not null)
            return Results.Json(new ErrorResponse(error), statusCode: StatusCodes.Status422UnprocessableEntity);
        return Results.Ok(list);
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
        var (saved, error, notFound) = await handler
            .HandleAsync(id, year, rowId, request, ResolveUserId(httpContext.User), cancellationToken)
            .ConfigureAwait(false);
        if (notFound)
            return Results.NotFound(new ErrorResponse(error!));
        if (error == OtTariffRowErrors.ConflictoConcurrencia)
            return Results.Json(new ErrorResponse(error), statusCode: StatusCodes.Status409Conflict);
        if (error is not null)
            return Results.Json(new ErrorResponse(error), statusCode: StatusCodes.Status422UnprocessableEntity);
        return Results.Ok(saved);
    }

    private static Guid? ResolveUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirst("sub")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    private sealed record ErrorResponse(string Error);
}
