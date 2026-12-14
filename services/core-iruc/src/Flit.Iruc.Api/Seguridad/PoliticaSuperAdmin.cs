using System.Security.Claims;
using Flit.Platform.Sdk.Authentication;

namespace Flit.Iruc.Api.Seguridad;

/// <summary>
/// La administración del catálogo (servicios, proveedores, precios) es solo del Super Admin de FLIT: un usuario autenticado,
/// no un token de servicio, con el rol SuperAdmin.
/// </summary>
public static class PoliticaSuperAdmin
{
    public const string Nombre = "iruc.superadmin";

    public static bool Cumple(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.Identity?.IsAuthenticated == true
            && !PlatformPrincipal.IsService(user)
            && PlatformPrincipal.IsSuperAdmin(user);
    }

    /// <summary>Quién hizo el cambio, para la auditoría: el <c>sub</c> del token (nunca vacío si pasó la política).</summary>
    public static string Usuario(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.FindFirstValue("sub") ?? throw new InvalidOperationException("El token no trae sub.");
    }
}
