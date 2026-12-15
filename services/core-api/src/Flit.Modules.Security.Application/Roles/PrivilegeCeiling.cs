using Flit.Modules.Security.Domain.Roles;

namespace Flit.Modules.Security.Application.Roles;

/// <summary>
/// HU #13441 AC3 — tope de escalada: el Admin de Compañía solo otorga permisos que él mismo posee, de módulos de
/// productos habilitados para su tenant, y nunca permisos de plataforma. Decisión del usuario: TODO el producto
/// <c>plataforma</c> es no delegable (no solo <c>banners.*</c>).
/// Orden de reporte: desconocido, plataforma, módulo no habilitado, no poseído (el primero que aplique decide el código).
/// </summary>
public static class PrivilegeCeiling
{
    /// <summary>Producto cuyos permisos no son delegables a una compañía.</summary>
    public const string PlatformProduct = "plataforma";

    /// <summary>
    /// Permisos que afectan a TODAS las empresas y solo puede tener el rol SuperAdmin (Super Admin FLIT): nunca un rol de empresa,
    /// ni un usuario por permiso individual. Épica #14644: la contingencia de proveedor RUNT.
    /// </summary>
    public static bool IsSuperAdminOnly(string? slug) =>
        string.Equals(slug, "runt_contingency.manage", StringComparison.OrdinalIgnoreCase)
        || string.Equals(slug, "identity_rounds.manage", StringComparison.OrdinalIgnoreCase) // configurador global de rondas de identidad
        || string.Equals(slug, "carga_documentos_ocr.manage", StringComparison.OrdinalIgnoreCase); // Épica #14676: OCR y zip de la carga masiva

    /// <summary>Permisos que solo gestiona FLIT: ninguna compañía puede ponerlos en un rol propio.</summary>
    public static bool IsPlatformOnly(string slug) =>
        IsSuperAdminOnly(slug)
        || slug.StartsWith("banners.", StringComparison.OrdinalIgnoreCase)
        || slug.StartsWith("superadmin.", StringComparison.OrdinalIgnoreCase);

    /// <summary>Lanza <see cref="PrivilegeCeilingException"/> si algún permiso pedido excede el techo.</summary>
    public static void Enforce(
        IReadOnlyList<Guid> requestedIds,
        IReadOnlyList<PermissionInfo> infos,
        IReadOnlyCollection<string> callerPermissions,
        IReadOnlySet<string> enabledProducts)
    {
        var known = infos.Select(i => i.Id).ToHashSet();
        var unknown = requestedIds.Where(id => !known.Contains(id)).Select(id => id.ToString()).ToList();
        if (unknown.Count > 0)
            throw new PrivilegeCeilingException(PrivilegeCeilingCodes.Unknown, unknown);

        var platform = infos
            .Where(i => IsPlatformOnly(i.Slug)
                || string.Equals(i.ProductCode, PlatformProduct, StringComparison.Ordinal))
            .Select(i => i.Slug)
            .ToList();
        if (platform.Count > 0)
            throw new PrivilegeCeilingException(PrivilegeCeilingCodes.PlatformOnly, platform);

        var notEnabled = infos.Where(i => !enabledProducts.Contains(i.ProductCode)).Select(i => i.Slug).ToList();
        if (notEnabled.Count > 0)
            throw new PrivilegeCeilingException(PrivilegeCeilingCodes.ModuleNotEnabled, notEnabled);

        var held = callerPermissions.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var notHeld = infos.Where(i => !held.Contains(i.Slug)).Select(i => i.Slug).ToList();
        if (notHeld.Count > 0)
            throw new PrivilegeCeilingException(PrivilegeCeilingCodes.NotHeld, notHeld);
    }
}
