using System.Security.Claims;
using Flit.Api.Authorization;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Application.EnvioOtMasivo;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace Flit.Api.Endpoints.Tramites;

/// <summary>
/// Cambio masivo de trámites <c>asignado → entregado</c> (HU #14910): el operador pega el lote que arma FLITO, FLIT 2 hace
/// vista previa (solo lectura) y aplica en segundo plano ítem por ítem con la MISMA lógica de «Enviar al OT». FLITO nunca
/// llama a este API (concilia por el feed de sync). Todos los endpoints exigen <c>tramites.enviar-al-ot.masivo</c>.
/// El tenant sale del JWT (la ruta está en <c>RuntimeScopedRoutes</c>); un lote fuera del alcance es 404. Solo el Super Admin
/// (<c>TenantScope.IsAll</c>) puede armar lotes de varias compañías; X-Tenant-Id le es opcional.
/// </summary>
public static class EnvioOtMasivoEndpoints
{
    public const string Permiso = "tramites.enviar-al-ot.masivo";

    /// <summary>Sin tope de ítems (decisión de producto): 64 MB de cuerpo alcanzan para cientos de miles de líneas.</summary>
    internal const long MaxBodyBytes = 64L * 1024 * 1024;

    public static IEndpointRouteBuilder MapEnvioOtMasivoEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup("/api/v1/tramites/envio-ot-masivo")
            .RequireAuthorization()
            .RequireModulePermission(Permiso);

        group.MapPost("/vista-previa", VistaPreviaAsync).WithName("EnvioOtMasivoVistaPrevia");
        group.MapPost("/lotes", CrearLoteAsync).WithName("EnvioOtMasivoCrearLote");
        group.MapGet("/lotes/{batchId:guid}", GetLoteAsync).WithName("EnvioOtMasivoGetLote");
        group.MapGet("/lotes/{batchId:guid}/items", ListItemsAsync).WithName("EnvioOtMasivoListItems");
        group.MapPost("/lotes/{batchId:guid}/reintentar", ReintentarAsync).WithName("EnvioOtMasivoReintentar");
        return app;
    }

    public sealed record TextoRequest(string? Texto);

    private static async Task<IResult> VistaPreviaAsync(
        HttpContext http, [FromServices] EnvioOtMasivoVistaPreviaHandler handler, CancellationToken ct)
    {
        var entrada = await LeerEntradaAsync(http, ct).ConfigureAwait(false);
        if (entrada.Error is not null)
            return entrada.Error;

        var r = await handler.HandleAsync(entrada.Alcance!, entrada.Lote!, ct).ConfigureAwait(false);
        var sa = entrada.Alcance!.EsSuperAdmin;
        return Results.Ok(new
        {
            lote = new { clave = r.Lote.Clave, destino = r.Lote.Destino, declarados = r.Lote.Declarados, lineas = r.Lote.Lineas.Count },
            resumen = r.Resumen,
            items = r.Items.Select(i => new
            {
                linea = i.Linea, procedureInstanceId = i.ProcedureInstanceId, radicado = i.Radicado,
                estadoActual = i.EstadoActual, veredicto = i.Veredicto, detalle = i.Detalle,
                // Solo el Super Admin ve la compañía de cada ítem; el usuario de compañía no recibe nada de otras.
                tenantId = sa ? i.TenantId : null,
                compania = sa && i.TenantId is { } t && r.Companias.TryGetValue(t, out var n) ? n : null,
            }),
        });
    }

    private static async Task<IResult> CrearLoteAsync(
        HttpContext http, [FromServices] EnvioOtMasivoCrearLoteHandler handler, CancellationToken ct)
    {
        var entrada = await LeerEntradaAsync(http, ct).ConfigureAwait(false);
        if (entrada.Error is not null)
            return entrada.Error;
        if (ResolveUserId(http.User) is not { } userId)
            return Problema(StatusCodes.Status400BadRequest, "usuario_no_resuelto", "No fue posible resolver el usuario del token.");

        // Escritura y familia se aplican ÍTEM POR ÍTEM dentro del alcance (no_encontrado), no con RejectIfAny…: un ítem ajeno
        // nunca tumba el lote entero.
        var r = await handler.HandleAsync(entrada.Alcance!, userId, entrada.Lote!, ct).ConfigureAwait(false);
        if (r.Creacion == EnvioOtMasivoCreacion.ClaveEnUso)
            return Problema(StatusCodes.Status409Conflict, EnvioOtMasivoLoteCreado.ClaveEnUsoCodigo,
                "La clave del lote ya está en uso.");

        var body = new { batchId = r.BatchId, clave = r.Clave, total = r.Total, listos = r.Listos, omitidos = r.Omitidos, estado = r.Estado };
        return r.Creacion == EnvioOtMasivoCreacion.Creado
            ? Results.Json(body, statusCode: StatusCodes.Status202Accepted)
            : Results.Ok(body);
    }

    private static async Task<IResult> GetLoteAsync(
        Guid batchId, HttpContext http, [FromServices] EnvioOtMasivoConsultaHandler handler, CancellationToken ct)
    {
        if (AlcanceDeLectura(http) is not { } tenantId)
            return SinTenant();
        var lote = await handler.GetAsync(tenantId.Filtro, batchId, ct).ConfigureAwait(false);
        return lote is null ? NoExiste() : Results.Ok(lote);
    }

    private static async Task<IResult> ListItemsAsync(
        Guid batchId, HttpContext http, [FromServices] EnvioOtMasivoConsultaHandler handler, CancellationToken ct,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, [FromQuery] string? resultado = null)
    {
        if (AlcanceDeLectura(http) is not { } tenantId)
            return SinTenant();
        var (pagina, error) = await handler.ListItemsAsync(tenantId.Filtro, batchId, resultado, page, pageSize, ct).ConfigureAwait(false);
        if (error is not null)
            return Problema(StatusCodes.Status400BadRequest, error, "resultado debe ser pendiente, entregado, entregado_advertencia, fallido u omitido.");
        return pagina is null ? NoExiste() : Results.Ok(pagina);
    }

    private static async Task<IResult> ReintentarAsync(
        Guid batchId, HttpContext http, [FromServices] EnvioOtMasivoReintentarHandler handler, CancellationToken ct)
    {
        if (AlcanceDeLectura(http) is not { } tenantId)
            return SinTenant();
        var r = await handler.HandleAsync(tenantId.Filtro, batchId, ct).ConfigureAwait(false);
        return r is null
            ? NoExiste()
            : Results.Json(new { batchId = r.BatchId, estado = r.Estado, reintentados = r.Reintentados }, statusCode: StatusCodes.Status202Accepted);
    }

    private sealed record Entrada(EnvioOtMasivoAlcance? Alcance, EnvioOtMasivoLoteParseado? Lote, IResult? Error);

    /// <summary>Filtro de tenant para leer lotes: null = Super Admin (cualquier lote); si no, la compañía del JWT.</summary>
    private sealed record LecturaAlcance(Guid? Filtro);

    private static LecturaAlcance? AlcanceDeLectura(HttpContext http)
    {
        var (tenantId, esSuperAdmin) = RequestTenantResolver.FromItems(http);
        if (esSuperAdmin)
            return new LecturaAlcance(null);
        return tenantId is { } t ? new LecturaAlcance(t) : null;
    }

    private static async Task<Entrada> LeerEntradaAsync(HttpContext http, CancellationToken ct)
    {
        var (tenantId, esSuperAdmin) = RequestTenantResolver.FromItems(http);
        // Usuario de compañía: su tenant del JWT. Super Admin: X-Tenant-Id es OPCIONAL (acota); sin él abarca varias compañías.
        if (!esSuperAdmin && tenantId is null)
            return new Entrada(null, null, SinTenant());

        // El tope se fija ANTES de leer el cuerpo (sin tope de ítems: el límite es de bytes, no de líneas).
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limite)
            limite.MaxRequestBodySize = MaxBodyBytes;

        TextoRequest? body;
        try
        {
            body = await http.Request.ReadFromJsonAsync<TextoRequest>(ct).ConfigureAwait(false);
        }
        catch (System.Text.Json.JsonException)
        {
            body = null;
        }

        var (lote, error) = EnvioOtMasivoLoteParser.Parse(body?.Texto);
        if (error is not null)
            return new Entrada(null, null, Results.Json(
                new { error = error.Error, detail = error.Detail, linea = error.Linea },
                statusCode: StatusCodes.Status400BadRequest));

        // Permiso de escritura (TenantScope.CanWrite) y «.read» por familia: se resuelven aquí y se aplican por ítem.
        var scope = RequestTenantResolver.ScopeFromItems(http);
        Func<Guid, bool>? puedeEscribir = scope is null || scope.IsAll ? null : scope.CanWrite;

        var ids = lote!.Lineas.Select(l => l.ProcedureInstanceId).ToList();
        IReadOnlySet<Guid>? noLegibles = null;
        var gate = http.RequestServices.GetService<IProcedureFamilyPermissionGate>();
        var lookup = http.RequestServices.GetService<IProcedureInstanceFamilyLookup>();
        if (gate is { IsActive: true } && lookup is not null)
        {
            IReadOnlyCollection<Guid>? tenantIds = esSuperAdmin ? (tenantId is { } a ? [a] : null) : [tenantId!.Value];
            var familias = await lookup.GetFamiliesAsync(ids, tenantIds, ct).ConfigureAwait(false);
            noLegibles = familias.Where(f => !gate.CanRead(f.Value)).Select(f => f.Key).ToHashSet();
        }

        return new Entrada(new EnvioOtMasivoAlcance(esSuperAdmin, tenantId, puedeEscribir, noLegibles), lote, null);
    }

    private static Guid? ResolveUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("sub") ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    private static IResult SinTenant() =>
        Problema(StatusCodes.Status400BadRequest, "tenant_requerido", "Indique la compañía (header X-Tenant-Id).");

    private static IResult NoExiste() =>
        Problema(StatusCodes.Status404NotFound, "lote_no_encontrado", "No existe ese lote de cambio masivo.");

    private static IResult Problema(int status, string error, string detail) =>
        Results.Json(new { error, detail }, statusCode: status);
}
