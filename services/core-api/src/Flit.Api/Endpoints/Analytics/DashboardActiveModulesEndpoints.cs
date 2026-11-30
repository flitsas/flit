using System.Security.Claims;
using Flit.Admin.Application.Companies.Settings.GetActiveModules;
using Flit.Admin.Application.Companies.Settings.GetComparendosMetrics;
using Flit.Api.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Flit.Api.Endpoints.Analytics;

/// <summary>
/// Módulos activos del dashboard para el usuario autenticado (HU #12251, Feature #12249).
/// A diferencia de GET /api/v1/admin/companies/{tenantId}/settings
/// (<see cref="AdminAuthorization.AdminCompanyPolicy"/>), este endpoint solo exige
/// autenticación (<c>RequireAuthorization()</c>, sin policy): cualquier rol de la compañía
/// necesita saber qué secciones del dashboard mostrar, no solo Admin/SuperAdmin.
/// Mismo modelo de resolución de tenant que las lecturas de <see cref="AnalyticsEndpoints"/>
/// (claim JWT <c>tenant_id</c>; SuperAdmin con <c>tenantId</c> explícito por query), con la
/// diferencia de que aquí NUNCA hay vista global: sin tenant concreto no hay flags de UNA
/// compañía que devolver, así que el SuperAdmin sin tenantId recibe 400 — mismo criterio que
/// ya aplican <c>ExportExcel</c>/<c>GetProcedureDetailsAsync</c>/<c>ExportExecutivePdfAsync</c>
/// dentro de <see cref="AnalyticsEndpoints"/>.
/// </summary>
public static partial class DashboardActiveModulesEndpoints
{
    public static IEndpointRouteBuilder MapDashboardActiveModulesEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app
            .MapGroup("/api/v1/analytics")
            .RequireAuthorization()
            .WithTags("Analytics · Dashboard");

        group.MapGet("/active-modules", GetActiveModulesAsync)
            .WithName("AnalyticsActiveModules")
            .WithSummary("Flags de módulos activos del dashboard (Trámites/Comparendos/Resoluciones)")
            .Produces<ActiveModulesResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        // HU #14762 (Feature #14760, ADR-0094): tarjetas de comparendos y resoluciones por NIT, solo con el producto activo.
        group.MapGet("/comparendos-metrics", GetComparendosMetricsAsync)
            .WithName("AnalyticsComparendosMetrics")
            .WithSummary("Métricas de comparendos y resoluciones por NIT de la empresa (solo con Gestión de Comparendos activo)")
            .Produces<ComparendosMetricsResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status503ServiceUnavailable);

        group.MapComparendosNitListings(); // HU #14758: detalle de cada tarjeta

        return app;
    }

    private static async Task<IResult> GetActiveModulesAsync(
        HttpContext httpContext,
        GetActiveModulesHandler handler,
        CancellationToken ct,
        [FromQuery] Guid? tenantId = null)
    {
        if (!TryResolveConcreteTenant(httpContext.User, tenantId, out var tenant, out var error))
            return error!;

        var result = await handler.HandleAsync(new GetActiveModulesQuery { TenantId = tenant }, ct);
        return Results.Ok(result);
    }

    /// <summary>Código estable del 503 cuando core-comparendos no respondió: el front oculta las tarjetas y deja el resto del dashboard.</summary>
    public const string ComparendosUnavailableCode = "comparendos_unavailable";

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Métricas de comparendos no disponibles: {Reason}")]
    private static partial void LogComparendosUnavailable(ILogger logger, string reason);

    private static async Task<IResult> GetComparendosMetricsAsync(
        HttpContext httpContext,
        GetComparendosMetricsHandler handler,
        ILogger<GetComparendosMetricsHandler> logger,
        CancellationToken ct,
        [FromQuery] Guid? tenantId = null)
    {
        // Las tarjetas son del dashboard Gestor/SuperAdmin; el OT tiene su propio dashboard (frontend: isOtUser). Se niega en backend.
        if (EsUsuarioDeOrganismo(httpContext.User))
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Forbidden",
                detail: "Las métricas de comparendos por NIT no están disponibles para organismos de tránsito.");
        }

        if (!TryResolveConcreteTenant(httpContext.User, tenantId, out var tenant, out var error))
            return error!;

        try
        {
            return Results.Ok(await handler.HandleAsync(tenant, ct));
        }
        catch (ComparendosUnavailableException ex)
        {
            // Error controlado: solo estas tarjetas se quedan sin datos; no se loguea la empresa ni el detalle de la respuesta.
            LogComparendosUnavailable(logger, ex.Message);
            return Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Comparendos no disponible",
                detail: "No se pudieron consultar las métricas de comparendos. Intenta de nuevo en unos minutos.",
                extensions: new Dictionary<string, object?> { ["code"] = ComparendosUnavailableCode });
        }
    }

    /// <summary>
    /// Misma señal que <c>isOtUser</c> del frontend (decide <c>OtDashboard</c> vs <c>GestorDashboard</c>): rol <c>ot_admin</c> o
    /// claim <c>entity_type</c> = TRANSIT_OFFICE (cubre Operador OT, Gestor OT y cualquier otro rol del organismo). SuperAdmin nunca.
    /// </summary>
    private static bool EsUsuarioDeOrganismo(ClaimsPrincipal user)
    {
        if (user.IsInRole(AdminAuthorization.SuperAdminRole))
            return false;

        return user.Claims.Any(c =>
            (c.Type == AdminAuthorization.RoleClaimType && string.Equals(c.Value, AdminAuthorization.OtAdminRole, StringComparison.OrdinalIgnoreCase))
            || (c.Type == AdminAuthorization.EntityTypeClaimType && string.Equals(c.Value, AdminAuthorization.TransitOfficeEntityType, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Mismo patrón que <c>AnalyticsEndpoints.TryResolveEffectiveTenant</c> (lectura del claim vía
    /// <see cref="RequestTenantResolver.TryResolveTenantId"/>, HU #12320), sin vista global: el SuperAdmin sin <c>tenantId</c> recibe 400 en vez de un
    /// centinela "todas las compañías" (no aplica aquí, los flags son de UN tenant).
    /// Tenant Admin/otro rol pidiendo un tenant ajeno → 403 (AC4).
    /// </summary>
    private static bool TryResolveConcreteTenant(
        ClaimsPrincipal user, Guid? tenantIdQuery, out Guid tenant, out IResult? error)
    {
        tenant = Guid.Empty;
        error = null;

        var isSuperAdmin = user.IsInRole(AdminAuthorization.SuperAdminRole);

        if (tenantIdQuery is { } requested && requested != Guid.Empty)
        {
            // Tenant explícito: SuperAdmin puede acceder a cualquiera; otros solo al propio.
            if (isSuperAdmin) { tenant = requested; return true; }

            if (RequestTenantResolver.TryResolveTenantId(user, out var claimTenant) && requested == claimTenant)
            {
                tenant = claimTenant;
                return true;
            }

            error = Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Forbidden",
                detail: "No está autorizado para consultar los módulos activos de otro tenant.");
            return false;
        }

        if (isSuperAdmin)
        {
            // Sin vista global aquí: el SuperAdmin debe elegir compañía.
            error = Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Bad Request",
                detail: "Este endpoint requiere especificar un tenantId: el SuperAdmin debe indicar la compañía.");
            return false;
        }

        // Usuario normal → usa el tenant del JWT.
        if (RequestTenantResolver.TryResolveTenantId(user, out var userTenant)) { tenant = userTenant; return true; }

        error = Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Bad Request",
            detail: "Falta el tenant: el token no incluye tenant_id y no se indicó tenantId.");
        return false;
    }
}
