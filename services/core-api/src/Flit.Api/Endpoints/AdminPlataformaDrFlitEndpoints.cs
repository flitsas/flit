using System.Security.Claims;
using Flit.Admin.Application.Plataforma.DrFlit;
using Flit.Api.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints;

/// <summary>
/// SuperAdmin — Plataforma → Asistente DR. FLIT.
/// <list type="bullet">
///   <item>Épica #14791 (HU #14924): <c>GET /productos</c> y <c>PUT /productos/{producto}</c>, un interruptor por
///   producto (<c>admin.dr_flit_settings_productos</c>). Siempre los 7 productos; sin fila: <c>uiEnabled</c> false y
///   <c>rowVersion</c>/<c>updatedAt</c>/<c>updatedBy</c> null. PUT con <c>rowVersion</c> null solo crea (409 si ya existe);
///   con valor, 409 si no coincide (contrato §8).</item>
///   <item>HU #14771: <c>GET/PUT /</c> (interruptor global de antes) queda como ALIAS de <c>tramites</c> mientras la
///   pantalla migra a la vista por producto. Misma regla de versión.</item>
/// </list>
/// Fuera de <c>/api/v1/dr-flit</c> a propósito: ese prefijo acepta los tokens de todos los productos de la suite.
/// </summary>
public static class AdminPlataformaDrFlitEndpoints
{
    public static IEndpointRouteBuilder MapAdminPlataformaDrFlitEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app
            .MapGroup("/api/v1/admin/plataforma/dr-flit")
            .RequireAuthorization(AdminAuthorization.SuperAdminPolicy)
            .WithTags("Admin · Plataforma · DR. FLIT");

        group.MapGet("/productos", ListProductsAsync)
            .WithName("AdminPlataformaDrFlitListProducts")
            .WithSummary("Lista el interruptor de DR. FLIT de cada producto de la suite")
            .Produces<IReadOnlyList<DrFlitProductSettingsResponse>>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        group.MapPut("/productos/{producto}", UpdateProductAsync)
            .WithName("AdminPlataformaDrFlitUpdateProduct")
            .WithSummary("Enciende o apaga DR. FLIT en un producto")
            .Produces<DrFlitProductSettingsResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);

        group.MapGet("/", GetLegacyAsync)
            .WithName("AdminPlataformaDrFlitGetSettings")
            .WithSummary("Interruptor de DR. FLIT en Trámites (alias de /productos/tramites)")
            .Produces<DrFlitPlatformSettingsResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden);

        group.MapPut("/", UpdateLegacyAsync)
            .WithName("AdminPlataformaDrFlitUpdateSettings")
            .WithSummary("Enciende o apaga DR. FLIT en Trámites (alias de /productos/tramites)")
            .Produces<DrFlitPlatformSettingsResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status409Conflict);

        return app;
    }

    private static async Task<IResult> ListProductsAsync(
        [FromServices] IDrFlitProductSettingsService service,
        CancellationToken ct)
    {
        var items = await service.ListAsync(ct).ConfigureAwait(false);
        return Results.Ok(items.Select(ToResponse).ToList());
    }

    private static async Task<IResult> UpdateProductAsync(
        string producto,
        [FromBody] UpdateDrFlitProductSettingsBodyRequest? request,
        ClaimsPrincipal user,
        [FromServices] IDrFlitProductSettingsService service,
        CancellationToken ct)
    {
        if (!DrFlitProducts.IsKnown(producto))
            return Results.NotFound(new { error = "unknown_product" });

        var (status, view, error) = await UpdateAsync(producto, request?.UiEnabled, request?.RowVersion, user, service, ct)
            .ConfigureAwait(false);
        return error ?? Map(status, () => ToResponse(view!));
    }

    private static async Task<IResult> GetLegacyAsync(
        [FromServices] IDrFlitProductSettingsService service,
        CancellationToken ct)
    {
        var items = await service.ListAsync(ct).ConfigureAwait(false);
        var tramites = items.Single(i => i.Producto == DrFlitProducts.Tramites);
        return Results.Ok(ToLegacyResponse(tramites));
    }

    private static async Task<IResult> UpdateLegacyAsync(
        [FromBody] UpdateDrFlitPlatformSettingsBodyRequest? request,
        ClaimsPrincipal user,
        [FromServices] IDrFlitProductSettingsService service,
        CancellationToken ct)
    {
        var (status, view, error) = await UpdateAsync(
                DrFlitProducts.Tramites, request?.UiEnabled, request?.RowVersion, user, service, ct)
            .ConfigureAwait(false);
        return error ?? Map(status, () => ToLegacyResponse(view!));
    }

    private static async Task<(DrFlitProductSettingsWriteStatus Status, DrFlitProductSettingsView? View, IResult? Error)> UpdateAsync(
        string product,
        bool? uiEnabled,
        long? rowVersion,
        ClaimsPrincipal user,
        IDrFlitProductSettingsService service,
        CancellationToken ct)
    {
        // Sin actor identificable no se persiste el cambio: se perdería quién lo hizo en la auditoría.
        var userId = ResolveUserId(user);
        if (userId is null)
            return (default, null, Results.Json(new { error = "actor_not_resolved" }, statusCode: StatusCodes.Status403Forbidden));
        if (uiEnabled is not { } enabled)
            return (default, null, Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Bad Request", detail: "Falta uiEnabled."));

        // HU #14924 AC4 / contrato §8 — rowVersion null solo crea la fila; si ya existe, 409 (nunca pisa a otro SuperAdmin).
        var (status, view) = await service.UpdateAsync(product, enabled, rowVersion, userId.Value, ct)
            .ConfigureAwait(false);
        return (status, view, null);
    }

    private static IResult Map(DrFlitProductSettingsWriteStatus status, Func<object> ok) => status switch
    {
        DrFlitProductSettingsWriteStatus.Ok => Results.Ok(ok()),
        DrFlitProductSettingsWriteStatus.Conflict => Conflict(),
        DrFlitProductSettingsWriteStatus.UnknownProduct => Results.NotFound(new { error = "unknown_product" }),
        _ => Results.BadRequest(),
    };

    private static IResult Conflict() => Results.Conflict(new { error = "row_version_conflict" });

    private static DrFlitProductSettingsResponse ToResponse(DrFlitProductSettingsView view) =>
        new(view.Producto, view.UiEnabled, view.RowVersion, view.UpdatedAt, view.UpdatedBy);

    private static DrFlitPlatformSettingsResponse ToLegacyResponse(DrFlitProductSettingsView view) =>
        new(view.UiEnabled, view.RowVersion, view.UpdatedAt, view.UpdatedBy);

    private static Guid? ResolveUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id) ? id : null;
    }
}

/// <summary>Ítem de <c>GET /api/v1/admin/plataforma/dr-flit/productos</c> y respuesta del PUT por producto.</summary>
public sealed record DrFlitProductSettingsResponse(
    string Producto,
    bool UiEnabled,
    long? RowVersion,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBy);

/// <summary>Cuerpo de <c>PUT /api/v1/admin/plataforma/dr-flit/productos/{producto}</c>. <c>rowVersion</c> null = crear.</summary>
public sealed record UpdateDrFlitProductSettingsBodyRequest(bool? UiEnabled, long? RowVersion);

/// <summary>Respuesta GET/PUT <c>/api/v1/admin/plataforma/dr-flit</c> (alias de Trámites, HU #14771).</summary>
public sealed record DrFlitPlatformSettingsResponse(
    bool UiEnabled,
    long? RowVersion,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBy);

/// <summary>Cuerpo PUT <c>/api/v1/admin/plataforma/dr-flit</c> (alias de Trámites).</summary>
public sealed record UpdateDrFlitPlatformSettingsBodyRequest(bool? UiEnabled, long? RowVersion);
