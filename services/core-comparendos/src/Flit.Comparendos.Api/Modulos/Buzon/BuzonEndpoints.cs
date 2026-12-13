using Flit.Comparendos.Api.Plataforma;

namespace Flit.Comparendos.Api.Modulos.Buzon;

/// <summary>
/// Épica #14915 · F0: rutas congeladas (ver <see cref="CorreosOrganismoDto"/> y demás en ContratoBuzon.cs). Dueña:
/// s5-asociacion-adjunto; hasta que las implemente responden 501. La de respuesta desde correo usa ServicioDp (s1).
/// </summary>
public static class BuzonEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/comparendos/{id:guid}/correos-organismo", Pendiente).RequireAuthorization(AutorizacionExtensions.PoliticaUsuario);
        api.MapPost("/comparendos/{id:guid}/correos-organismo/{correoId:guid}/desasociar", Pendiente)
            .RequirePermiso(Permisos.DpResponder);
        api.MapPost("/comparendos/{id:guid}/dp/respuesta-desde-correo", Pendiente).RequirePermiso(Permisos.DpResponder);
        var sa = api.MapGroup("/buzon").RequireAuthorization(AutorizacionExtensions.PoliticaSuperAdmin);
        sa.MapGet("/sin-asociar", Pendiente);
        sa.MapPost("/correos/{correoId:guid}/asignar", Pendiente);
        sa.MapPost("/correos/{correoId:guid}/descartar", Pendiente);
    }

    private static IResult Pendiente() => Results.StatusCode(StatusCodes.Status501NotImplemented);
}
