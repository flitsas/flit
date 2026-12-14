using System.Security.Claims;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Platform.Sdk.Authentication;

namespace Flit.Iruc.Api.Seguridad;

/// <summary>
/// Quien consulta, ve su historial y sus reportes: un usuario (no un token de servicio) con compañía en su token, o el Super
/// Admin de FLIT. Cada endpoint limita después los datos a la compañía del token (<see cref="Alcance"/>).
/// </summary>
public static class PoliticaUsuarioIruc
{
    public const string Nombre = "iruc.usuario";

    public static bool Cumple(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.Identity?.IsAuthenticated == true && !PlatformPrincipal.IsService(user) && Alcance.De(user).Valido;
    }
}
