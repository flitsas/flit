using Flit.Admin.Application.Plataforma.CompanyTariff;
using Flit.Api.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// HU #15292 — Super Admin crea la cabecera de año tarifario vacía y marca impuesto o
/// semaforización por organismo × año. Solo <c>SuperAdminPolicy</c>.
/// </summary>
public static class AdminPlataformaCompanyTariffYearEndpoints
{
    public const string YearsPath = "/api/v1/admin/plataforma/company-tariff-years";

    public static IEndpointRouteBuilder MapAdminPlataformaCompanyTariffYearEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var years = app.MapGroup(YearsPath)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithTags("Admin · Plataforma · Cotización");

        years.MapGet("", ListYearsAsync)
            .WithName("AdminPlataformaCompanyTariffYearsList")
            .Produces<CompanyTariffYearListResponse>(StatusCodes.Status200OK);

        years.MapPost("", CreateYearAsync)
            .WithName("AdminPlataformaCompanyTariffYearsCreate")
            .Produces<CompanyTariffYearResponse>(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        var settings = app.MapGroup("/api/v1/admin/transit-offices/{id:guid}/tariffs/{year:int}/settings")
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithTags("Admin · Plataforma · Cotización");

        settings.MapPut("", UpsertSettingsAsync)
            .WithName("AdminTransitOfficeTariffYearSettingsUpsert")
            .Produces<TransitOfficeYearSettingsResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        return app;
    }

    private static async Task<IResult> ListYearsAsync(
        [FromServices] ListCompanyTariffYearsHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(await handler.HandleAsync(cancellationToken).ConfigureAwait(false));

    private static async Task<IResult> CreateYearAsync(
        CreateCompanyTariffYearRequest request,
        HttpContext httpContext,
        [FromServices] CreateCompanyTariffYearHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CotizacionActor.TryResolve(httpContext.User, out var actorId))
            return CotizacionActor.Requerido();

        var (created, error) = await handler
            .HandleAsync(request, actorId, cancellationToken)
            .ConfigureAwait(false);
        if (error == CompanyTariffYearErrors.AnioDuplicado)
            return Results.Json(new ErrorResponse(error), statusCode: StatusCodes.Status409Conflict);
        if (error is not null)
            return Results.Json(new ErrorResponse(error), statusCode: StatusCodes.Status422UnprocessableEntity);
        return Results.Created($"{YearsPath}/{created!.Year}", created);
    }

    private static async Task<IResult> UpsertSettingsAsync(
        Guid id,
        int year,
        UpdateTransitOfficeYearSettingsRequest request,
        HttpContext httpContext,
        [FromServices] UpsertTransitOfficeYearSettingsHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CotizacionActor.TryResolve(httpContext.User, out var actorId))
            return CotizacionActor.Requerido();

        var (saved, error, notFound) = await handler
            .HandleAsync(id, year, request, actorId, cancellationToken)
            .ConfigureAwait(false);
        if (notFound)
            return Results.NotFound(new ErrorResponse(error!));
        if (error == CompanyTariffYearErrors.ConflictoConcurrencia)
            return Results.Json(new ErrorResponse(error), statusCode: StatusCodes.Status409Conflict);
        if (error is not null)
            return Results.Json(new ErrorResponse(error), statusCode: StatusCodes.Status422UnprocessableEntity);
        return Results.Ok(saved);
    }

    private sealed record ErrorResponse(string Error);
}
