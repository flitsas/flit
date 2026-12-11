using Flit.Modules.Security.Application.PermissionOverrides;
using Flit.Modules.Security.Domain.PermissionOverrides;
using Flit.Modules.Security.Domain.Roles;

namespace Flit.Modules.Security.Application.Roles;

public sealed class SetRolePermissionsHandler(IRoleRepository repository, SessionCutoffCoordinator? sessionCutoff = null)
{
    public async Task<RoleDetail> HandleAsync(SetRolePermissionsCommand command, CancellationToken ct)
    {
        var role = await repository.GetByIdAsync(command.RoleId, ct);
        if (role is null)
            throw new RoleNotFoundException();

        // HU #14957: el nombre se valida ANTES de tocar nada.
        var newName = RoleNameRules.Resolve(role, command.Name);

        // HU #13664 AC1: «crear exige ver» por familia de trámite (detrás del flag de enforcement).
        var permissionIds = await FamilyPermissionGuard.ApplyAsync(
            repository, role.Permissions.Select(p => p.Slug), command.PermissionIds, ct);

        // Épica #14644: un permiso que afecta a todas las empresas (runt_contingency.manage) solo lo lleva el rol SuperAdmin.
        if (!string.Equals(role.Code, "SuperAdmin", StringComparison.OrdinalIgnoreCase) && permissionIds.Count > 0)
        {
            var superAdminOnly = (await repository.GetPermissionInfosAsync(permissionIds, ct))
                .Where(i => PrivilegeCeiling.IsSuperAdminOnly(i.Slug)).Select(i => i.Slug).ToList();
            if (superAdminOnly.Count > 0)
                throw new SuperAdminOnlyPermissionException(superAdminOnly);
        }

        // HU #13644: un rol de compañía no lleva permisos OT; no tendrían efecto (la política OtModule rechaza la ruta).
        if (string.Equals(role.TargetEntityType, "COMPANY", StringComparison.Ordinal)
            && !string.Equals(role.Code, "SuperAdmin", StringComparison.OrdinalIgnoreCase) && permissionIds.Count > 0)
        {
            var infos = await repository.GetPermissionInfosAsync(permissionIds, ct);
            if (infos.Any(i => OtPermissions.IsOt(i.Slug) || OtPermissions.IsOt(i.ModuleCode)))
                throw new OtPermissionNotApplicableToRoleException();
        }

        // HU #12964 (contrato v1 §4): un rol solo tiene permisos de módulos de su producto. SuperAdmin
        // queda exento por su bypass (§2.1). La base lo exige también (tr_role_permissions_same_product);
        // validarlo aquí devuelve un error claro en vez de la excepción del disparador.
        if (!string.Equals(role.Code, "SuperAdmin", StringComparison.OrdinalIgnoreCase) && permissionIds.Count > 0)
        {
            var products = await repository.GetPermissionProductCodesAsync(permissionIds, ct);
            if (products.Any(p => !string.Equals(p, role.ProductCode, StringComparison.Ordinal)))
                throw new RolePermissionProductMismatchException();
        }

        // HU #14827: personas del rol cuyo conjunto efectivo cambia (se pierde o se gana un permiso) pierden la sesión.
        var before = sessionCutoff is null ? null : await sessionCutoff.CaptureRoleUsersAsync(command.RoleId, ct);
        if (newName is null)
            await repository.SetPermissionsAsync(command.RoleId, permissionIds, ct);
        else
            await repository.SaveDetailsAndPermissionsAsync(command.RoleId, newName, role.Description, permissionIds, ct);
        if (sessionCutoff is not null && before is not null)
            await sessionCutoff.CutIfChangedAsync(before, await sessionCutoff.CaptureRoleUsersAsync(command.RoleId, ct), command.EditorUserId, ct);

        var updated = await repository.GetByIdAsync(command.RoleId, ct);
        return updated!;
    }
}
