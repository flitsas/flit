using Flit.Admin.Application.Companies.Settings.GetComparendosMetrics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Flit.Api.Endpoints.Analytics;

/// <summary>
/// HU #14758 (Feature #14755, ADR-0094): listados de comparendos y de resoluciones de un NIT, el detalle de cada tarjeta del dashboard.
/// Mismas reglas de acceso que <c>GET /comparendos-metrics</c>: 403 a organismos de tránsito, <c>tenantId</c> obligatorio para el
/// SuperAdmin, 403 a quien pide otra empresa, 200 con <c>moduleEnabled:false</c> sin el producto y 503 <c>comparendos_unavailable</c>.
/// Un NIT inexistente, eliminado o de otra empresa responde 404 <c>nit_not_found</c>.
/// </summary>
public static partial class DashboardActiveModulesEndpoints
{
    /// <summary>Código estable del 404 cuando el NIT no existe para la empresa.</summary>
    public const string NitNotFoundCode = "nit_not_found";

    /// <summary>Código estable del 400 por fecha inválida o rango invertido en los filtros del listado.</summary>
    public const string InvalidFilterCode = "invalid_filter";

    private static RouteGroupBuilder MapComparendosNitListings(this RouteGroupBuilder group)
    {
        group.MapGet("/comparendos-metrics/{nitId:guid}/comparendos", GetComparendosOfNitAsync)
            .WithName("AnalyticsComparendosOfNit")
            .WithSummary("Comparendos de un NIT monitoreado de la empresa, paginados (solo con Gestión de Comparendos activo)")
            .Produces<ComparendosNitListingResponse<NitComparendoItem>>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status503ServiceUnavailable);

        group.MapGet("/comparendos-metrics/{nitId:guid}/resoluciones", GetResolutionsOfNitAsync)
            .WithName("AnalyticsResolutionsOfNit")
            .WithSummary("Resoluciones de un NIT monitoreado de la empresa, paginadas (solo con Gestión de Comparendos activo)")
            .Produces<ComparendosNitListingResponse<NitResolutionItem>>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status503ServiceUnavailable);

        return group;
    }

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Listado de comparendos por NIT no disponible: {Reason}")]
    private static partial void LogNitListingUnavailable(ILogger logger, string reason);

    private static Task<IResult> GetComparendosOfNitAsync(
        HttpContext httpContext,
        GetComparendosNitListingsHandler handler,
        ILogger<GetComparendosNitListingsHandler> logger,
        Guid nitId,
        CancellationToken ct,
        [FromQuery] Guid? tenantId = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? q = null,
        [FromQuery(Name = "from")] string? fromDate = null,
        [FromQuery(Name = "to")] string? toDate = null,
        [FromQuery] string[]? status = null,
        [FromQuery] string[]? office = null) =>
        ListNitAsync(httpContext, logger, tenantId, tenant => handler.ListComparendosAsync(tenant, nitId, page, pageSize, new ComparendosNitFilterQuery(q, fromDate, toDate, status, office), ct));

    private static Task<IResult> GetResolutionsOfNitAsync(
        HttpContext httpContext,
        GetComparendosNitListingsHandler handler,
        ILogger<GetComparendosNitListingsHandler> logger,
        Guid nitId,
        CancellationToken ct,
        [FromQuery] Guid? tenantId = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? q = null,
        [FromQuery(Name = "from")] string? fromDate = null,
        [FromQuery(Name = "to")] string? toDate = null,
        [FromQuery] string[]? status = null,
        [FromQuery] string[]? office = null) =>
        ListNitAsync(httpContext, logger, tenantId, tenant => handler.ListResolutionsAsync(tenant, nitId, page, pageSize, new ComparendosNitFilterQuery(q, fromDate, toDate, status, office), ct));

    private static async Task<IResult> ListNitAsync<T>(
        HttpContext httpContext,
        ILogger logger,
        Guid? tenantId,
        Func<Guid, Task<ComparendosNitListingResponse<T>>> list)
    {
        if (EsUsuarioDeOrganismo(httpContext.User))
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Forbidden",
                detail: "Los listados de comparendos por NIT no están disponibles para organismos de tránsito.");
        }

        if (!TryResolveConcreteTenant(httpContext.User, tenantId, out var tenant, out var error))
            return error!;

        try
        {
            return Results.Ok(await list(tenant).ConfigureAwait(false));
        }
        catch (ComparendosInvalidFilterException ex)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Filtro inválido",
                detail: ex.Message,
                extensions: new Dictionary<string, object?> { ["code"] = InvalidFilterCode });
        }
        catch (ComparendosNitNotFoundException)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "NIT no encontrado",
                detail: "El NIT no existe para esta empresa.",
                extensions: new Dictionary<string, object?> { ["code"] = NitNotFoundCode });
        }
        catch (ComparendosUnavailableException ex)
        {
            LogNitListingUnavailable(logger, ex.Message);
            return Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Comparendos no disponible",
                detail: "No se pudo consultar el detalle de comparendos. Intenta de nuevo en unos minutos.",
                extensions: new Dictionary<string, object?> { ["code"] = ComparendosUnavailableCode });
        }
    }
}
