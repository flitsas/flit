using Flit.Flotas.Api.Plataforma;

namespace Flit.Flotas.Api.Modulos.Flota;

/// <summary>
/// <c>GET /sesion</c>: lo que la app necesita al abrir — usuario, compañía, roles y permisos de Flotas. Todo sale del token. Una
/// sesión = una compañía: no hay parámetro de compañía.
/// </summary>
internal static class SesionEndpoints
{
    public static void Map(RouteGroupBuilder api) =>
        api.MapGet("/sesion", (UsuarioActual usuario) => Results.Ok(new
        {
            usuario = new { id = usuario.Id, email = usuario.Email },
            empresa = new { id = usuario.EmpresaPropia(), nombre = usuario.EmpresaNombre },
            roles = usuario.Roles,
            permisos = usuario.PermisosDelProducto,
            esSuperAdmin = usuario.EsSuperAdmin,
        })).RequireAuthorization(AutorizacionExtensions.PoliticaUsuario).WithName("ObtenerSesionFlotas");
}
