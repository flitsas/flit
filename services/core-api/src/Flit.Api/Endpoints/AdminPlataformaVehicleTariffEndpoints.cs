using Flit.Admin.Application.Plataforma.VehicleTariff;
using Flit.Api.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// HU #15289 — Super Admin mantiene el catálogo canónico de clases de tarifario y los mapeos
/// RUNT / organismo. Prefijo <c>/api/v1/admin/plataforma</c>. Solo <c>SuperAdminPolicy</c>.
/// </summary>
public static class AdminPlataformaVehicleTariffEndpoints
{
    public const string ClassesPath = "/api/v1/admin/plataforma/vehicle-tariff-classes";
    public const string RuntMapsPath = "/api/v1/admin/plataforma/runt-vehicle-class-maps";

    public static IEndpointRouteBuilder MapAdminPlataformaVehicleTariffEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var classes = app.MapGroup(ClassesPath)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithTags("Admin · Plataforma · Cotización");

        classes.MapGet("", ListClassesAsync)
            .WithName("AdminPlataformaVehicleTariffClassesList")
            .Produces<IReadOnlyList<VehicleTariffClassResponse>>(StatusCodes.Status200OK);

        classes.MapPost("", CreateClassAsync)
            .WithName("AdminPlataformaVehicleTariffClassesCreate")
            .Produces<VehicleTariffClassResponse>(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        classes.MapPatch("/{id:guid}", UpdateClassAsync)
            .WithName("AdminPlataformaVehicleTariffClassesUpdate")
            .Produces<VehicleTariffClassResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        var runt = app.MapGroup(RuntMapsPath)
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithTags("Admin · Plataforma · Cotización");

        runt.MapGet("", ListRuntMapsAsync)
            .WithName("AdminPlataformaRuntVehicleClassMapsList")
            .Produces<IReadOnlyList<RuntVehicleClassMapResponse>>(StatusCodes.Status200OK);

        runt.MapPut("", UpsertRuntMapsAsync)
            .WithName("AdminPlataformaRuntVehicleClassMapsUpsert")
            .Produces<IReadOnlyList<RuntVehicleClassMapResponse>>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        var office = app.MapGroup("/api/v1/admin/transit-offices/{id:guid}/vehicle-class-maps")
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithTags("Admin · Plataforma · Cotización");

        office.MapGet("", ListOfficeMapsAsync)
            .WithName("AdminTransitOfficeVehicleClassMapsList")
            .Produces<IReadOnlyList<TransitOfficeVehicleClassMapResponse>>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        office.MapPut("", UpsertOfficeMapsAsync)
            .WithName("AdminTransitOfficeVehicleClassMapsUpsert")
            .Produces<IReadOnlyList<TransitOfficeVehicleClassMapResponse>>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status422UnprocessableEntity);

        return app;
    }

    private static async Task<IResult> ListClassesAsync(
        [FromServices] ListVehicleTariffClassesHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(await handler.HandleAsync(cancellationToken).ConfigureAwait(false));

    private static async Task<IResult> CreateClassAsync(
        CreateVehicleTariffClassRequest request,
        HttpContext httpContext,
        [FromServices] CreateVehicleTariffClassHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CotizacionActor.TryResolve(httpContext.User, out var actorId))
            return CotizacionActor.Requerido();

        var (created, error) = await handler
            .HandleAsync(request, actorId, cancellationToken)
            .ConfigureAwait(false);
        if (error == VehicleTariffErrors.CodigoDuplicado)
            return Results.Json(new ErrorResponse(error), statusCode: StatusCodes.Status409Conflict);
        if (error is not null)
            return Results.Json(new ErrorResponse(error), statusCode: StatusCodes.Status422UnprocessableEntity);
        return Results.Created($"{ClassesPath}/{created!.Id}", created);
    }

    private static async Task<IResult> UpdateClassAsync(
        Guid id,
        UpdateVehicleTariffClassRequest request,
        HttpContext httpContext,
        [FromServices] UpdateVehicleTariffClassHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CotizacionActor.TryResolve(httpContext.User, out var actorId))
            return CotizacionActor.Requerido();

        var (updated, error, notFound) = await handler
            .HandleAsync(id, request, actorId, cancellationToken)
            .ConfigureAwait(false);
        if (notFound)
            return Results.NotFound(new ErrorResponse(error!));
        if (error is not null)
            return Results.Json(new ErrorResponse(error), statusCode: StatusCodes.Status422UnprocessableEntity);
        return Results.Ok(updated);
    }

    private static async Task<IResult> ListRuntMapsAsync(
        [FromServices] ListRuntVehicleClassMapsHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(await handler.HandleAsync(cancellationToken).ConfigureAwait(false));

    private static async Task<IResult> UpsertRuntMapsAsync(
        RuntVehicleClassMapRequest[]? request,
        HttpContext httpContext,
        [FromServices] UpsertRuntVehicleClassMapsHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CotizacionActor.TryResolve(httpContext.User, out var actorId))
            return CotizacionActor.Requerido();

        var (maps, error, notFound) = await handler
            .HandleAsync(request, actorId, cancellationToken)
            .ConfigureAwait(false);
        if (notFound)
            return Results.NotFound(new ErrorResponse(error!));
        if (error == VehicleTariffErrors.MapaDuplicado)
            return Results.Json(new ErrorResponse(error), statusCode: StatusCodes.Status409Conflict);
        if (error is not null)
            return Results.Json(new ErrorResponse(error), statusCode: StatusCodes.Status422UnprocessableEntity);
        return Results.Ok(maps);
    }

    private static async Task<IResult> ListOfficeMapsAsync(
        Guid id,
        [FromServices] ListTransitOfficeVehicleClassMapsHandler handler,
        CancellationToken cancellationToken)
    {
        var (maps, notFound) = await handler.HandleAsync(id, cancellationToken).ConfigureAwait(false);
        return notFound
            ? Results.NotFound(new ErrorResponse(VehicleTariffErrors.OrganismoNoEncontrado))
            : Results.Ok(maps);
    }

    private static async Task<IResult> UpsertOfficeMapsAsync(
        Guid id,
        TransitOfficeVehicleClassMapRequest[]? request,
        HttpContext httpContext,
        [FromServices] UpsertTransitOfficeVehicleClassMapsHandler handler,
        CancellationToken cancellationToken)
    {
        if (!CotizacionActor.TryResolve(httpContext.User, out var actorId))
            return CotizacionActor.Requerido();

        var (maps, error, notFound) = await handler
            .HandleAsync(id, request, actorId, cancellationToken)
            .ConfigureAwait(false);
        if (notFound)
            return Results.NotFound(new ErrorResponse(error!));
        if (error == VehicleTariffErrors.MapaDuplicado)
            return Results.Json(new ErrorResponse(error), statusCode: StatusCodes.Status409Conflict);
        if (error is not null)
            return Results.Json(new ErrorResponse(error), statusCode: StatusCodes.Status422UnprocessableEntity);
        return Results.Ok(maps);
    }

    private sealed record ErrorResponse(string Error);
}
