using Flit.Iruc.Api.Seguridad;

namespace Flit.Iruc.Api.Catalogo;

/// <summary>
/// Precio pactado por cliente, solo Super Admin (HU #14845), bajo <c>/api/v1/iruc/catalogo/servicios/{codigo}/clientes/{tenantId}</c>:
/// <c>PUT precio-pactado</c> (fija o cambia; <c>plan</c> opcional), <c>DELETE precio-pactado?plan=</c> (lo retira),
/// <c>GET precio</c> (el precio que se le cobra: pactado si hay, si no el base o el del plan), <c>GET precios-pactados</c> y su
/// <c>historial</c>.
/// </summary>
internal static class PreciosPactadosEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var grupo = app.MapGroup(CatalogoEndpoints.Prefijo + "/servicios/{codigo}/clientes/{tenantId:guid}").RequireAuthorization(PoliticaSuperAdmin.Nombre);
        grupo.MapPut("/precio-pactado", async (string codigo, Guid tenantId, PactarPrecioSolicitud s, PreciosPactadosHandler h, HttpContext http, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.PactarAsync(codigo, tenantId, s, PoliticaSuperAdmin.Usuario(http.User), ct).ConfigureAwait(false))).WithName("PactarPrecioIruc");
        grupo.MapDelete("/precio-pactado", async (string codigo, Guid tenantId, string? plan, PreciosPactadosHandler h, HttpContext http, CancellationToken ct) =>
        {
            var r = await h.RetirarAsync(codigo, tenantId, plan, PoliticaSuperAdmin.Usuario(http.User), ct).ConfigureAwait(false);
            return r.Estado == EstadoOperacion.Ok ? Results.NoContent() : PreciosEndpoints.Resultado(r);
        }).WithName("RetirarPrecioPactadoIruc");
        grupo.MapGet("/precio", async (string codigo, Guid tenantId, string? plan, PreciosPactadosHandler h, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.ResolverAsync(codigo, tenantId, plan, ct).ConfigureAwait(false))).WithName("ResolverPrecioIruc");
        grupo.MapGet("/precios-pactados", async (string codigo, Guid tenantId, PreciosPactadosHandler h, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.ListarAsync(codigo, tenantId, ct).ConfigureAwait(false))).WithName("ListarPreciosPactadosIruc");
        grupo.MapGet("/precios-pactados/historial", async (string codigo, Guid tenantId, int? pagina, int? tamano, PreciosPactadosHandler h, CancellationToken ct) =>
            PreciosEndpoints.Resultado(await h.HistorialAsync(codigo, tenantId, pagina ?? 1, tamano ?? 20, ct).ConfigureAwait(false))).WithName("HistorialPreciosPactadosIruc");
    }
}
