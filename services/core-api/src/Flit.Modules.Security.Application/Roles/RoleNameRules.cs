using Flit.Modules.Security.Application.Products;
using Flit.Modules.Security.Domain.Roles;

namespace Flit.Modules.Security.Application.Roles;

/// <summary>
/// HU #14957 — reglas del nombre al guardar nombre y permisos en una sola operación.
/// <c>name</c> ausente = no se renombra (retrocompatible). Nombre repetido se permite; el <c>code</c> no cambia.
/// </summary>
internal static class RoleNameRules
{
    internal const int MaxLength = 100;

    /// <summary>
    /// Devuelve el nombre a guardar, o <c>null</c> si no hay renombrado (ausente o igual al actual).
    /// Lanza <see cref="RoleNameEmptyException"/>, <see cref="RoleNameTooLongException"/> o
    /// <see cref="RoleSystemRenameException"/> sin haber escrito nada.
    /// </summary>
    internal static string? Resolve(RoleDetail role, string? requestedName)
    {
        if (requestedName is null)
            return null;

        var name = requestedName.Trim();
        if (name.Length == 0)
            throw new RoleNameEmptyException();
        if (name.Length > MaxLength)
            throw new RoleNameTooLongException();

        if (string.Equals(name, role.Name, StringComparison.Ordinal))
            return null;

        var isSystem = role.IsSystem
            || string.Equals(role.Code, "SuperAdmin", StringComparison.OrdinalIgnoreCase)
            || ProductRoleCodes.IsProductAdmin(role.Code);
        if (isSystem)
            throw new RoleSystemRenameException();

        return name;
    }
}
