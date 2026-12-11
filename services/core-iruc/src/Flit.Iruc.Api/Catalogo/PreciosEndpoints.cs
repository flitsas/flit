using Flit.Iruc.Api.Seguridad;

namespace Flit.Iruc.Api.Catalogo;

/// <summary>
/// Precios del catálogo, solo Super Admin (HU #14844). <c>GET /servicios/{codigo}/precios</c> (base y planes),
/// <c>PUT /servicios/{codigo}/precio-base</c>, <c>POST /servicios/{codigo}/planes</c>,
/// <c>PUT /servicios/{codigo}/planes/{plan}/precio</c> y <c>GET /servicios/{codigo}/precios/historial</c> (paginado).
/// Cada cambio queda con usuario (el <c>sub</c> del token), fecha y valor anterior.
/// </summary>
internal static class PreciosEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var grupo = app.MapGroup(CatalogoEndpoints.Prefijo + "/servicios/{codigo}").RequireAuthorization(PoliticaSuperAdmin.Nombre);
        grupo.MapGet("/precios", async (string codigo, PreciosHandler h, CancellationToken ct) =>
            Resultado(await h.ConsultarAsync(codigo, ct).ConfigureAwait(false))).WithName("ConsultarPreciosIruc");
        grupo.MapPut("/precio-base", async (string codigo, FijarPrecioSolicitud s, PreciosHandler h, HttpContext http, CancellationToken ct) =>
            Resultado(await h.FijarPrecioBaseAsync(codigo, s, PoliticaSuperAdmin.Usuario(http.User), ct).ConfigureAwait(false))).WithName("FijarPrecioBaseIruc");
        grupo.MapPost("/planes", async (string codigo, CrearPlanSolicitud s, PreciosHandler h, HttpContext http, CancellationToken ct) =>
        {
            var r = await h.CrearPlanAsync(codigo, s, PoliticaSuperAdmin.Usuario(http.User), ct).ConfigureAwait(false);
            return r.Estado == EstadoOperacion.Ok ? Results.Json(r.Valor, statusCode: StatusCodes.Status201Created) : Resultado(r);
        }).WithName("CrearPlanIruc");
        grupo.MapPut("/planes/{plan}/precio", async (string codigo, string plan, FijarPrecioSolicitud s, PreciosHandler h, HttpContext http, CancellationToken ct) =>
            Resultado(await h.CambiarPrecioPlanAsync(codigo, plan, s, PoliticaSuperAdmin.Usuario(http.User), ct).ConfigureAwait(false))).WithName("CambiarPrecioPlanIruc");
        grupo.MapGet("/precios/historial", async (string codigo, int? pagina, int? tamano, PreciosHandler h, CancellationToken ct) =>
            Resultado(await h.HistorialAsync(codigo, pagina ?? 1, tamano ?? 20, ct).ConfigureAwait(false))).WithName("HistorialPreciosIruc");
    }

    internal static IResult Resultado<T>(ResultadoOperacion<T> r) => r.Estado switch
    {
        EstadoOperacion.Ok => Results.Ok(r.Valor),
        EstadoOperacion.NoEncontrado => Results.ValidationProblem(Copiar(r.Errores), statusCode: StatusCodes.Status404NotFound, title: "No existe."),
        EstadoOperacion.Conflicto => Results.ValidationProblem(Copiar(r.Errores), statusCode: StatusCodes.Status409Conflict, title: "Conflicto."),
        EstadoOperacion.Prohibido => Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Sin acceso a esos datos."),
        _ => Results.ValidationProblem(Copiar(r.Errores), title: "Revise los datos."),
    };

    internal static Dictionary<string, string[]> Copiar(IReadOnlyDictionary<string, string[]> errores) =>
        errores.ToDictionary(e => e.Key, e => e.Value);
}
