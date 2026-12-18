using System.Security.Claims;
using Flit.Api.Authorization;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Platform.Sdk.Authentication;

namespace Flit.Iruc.Api.Seguridad;

/// <summary>
/// Decisión del 18/12/2026: el econtrato solo lo descargan el Super Admin de FLIT y el Admin de la compañía (de su propia
/// compañía). Es la comprobación reutilizable de los endpoints de descarga (HU #15178; el endpoint es otra HU).
/// </summary>
public static class PoliticaDescargaEcontrato
{
    public const string Nombre = "iruc.econtrato.descarga";

    public const string RolAdminCompania = "AdminCompany";

    /// <summary>Usuario (no servicio) que es Super Admin o Admin de compañía con compañía en el token.</summary>
    public static bool Cumple(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.Identity?.IsAuthenticated != true || PlatformPrincipal.IsService(user))
            return false;
        return PlatformPrincipal.IsSuperAdmin(user) || (EsAdminCompania(user) && Alcance.De(user).TenantId is not null);
    }

    /// <summary>Además de la política, la compañía del econtrato: el Super Admin ve cualquiera; el Admin, solo la suya.</summary>
    public static bool PuedeDescargar(ClaimsPrincipal user, Guid tenantDelEcontrato)
    {
        if (!Cumple(user))
            return false;
        return PlatformPrincipal.IsSuperAdmin(user) || Alcance.De(user).TenantId == tenantDelEcontrato;
    }

    private static bool EsAdminCompania(ClaimsPrincipal user) =>
        user.Claims.Any(c => (c.Type == AdminAuthorization.RoleClaimType || c.Type == "role_code")
            && string.Equals(c.Value, RolAdminCompania, StringComparison.OrdinalIgnoreCase));
}
