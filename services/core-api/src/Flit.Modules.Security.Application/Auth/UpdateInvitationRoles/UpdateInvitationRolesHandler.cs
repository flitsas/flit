using Flit.Modules.Security.Application.Auth.BulkInvitation;
using Flit.Modules.Security.Domain.Auth;

namespace Flit.Modules.Security.Application.Auth.UpdateInvitationRoles;

/// <summary>
/// Quién edita y por qué ruta. Cuando es <c>null</c> el endpoint ya validó los roles con su propia política
/// (ruta de hijas, <c>IGroupHeadInvitationRolePolicy</c>).
/// </summary>
public sealed record InvitationRoleEditor(
    Guid UserId,
    Guid TenantId,
    IReadOnlyCollection<string> RoleCodes,
    InvitationChannel Channel);

/// <summary>HU #14955: reemplaza los roles de una invitación pendiente.</summary>
public sealed record UpdateInvitationRolesCommand(
    Guid InvitationId,
    Guid? ScopeTenantId,
    IReadOnlyList<Guid> RoleIds,
    Guid UpdatedBy,
    InvitationRoleEditor? Editor);

public sealed record UpdateInvitationRolesResult(Guid InvitationId, IReadOnlyList<Guid> RoleIds);

/// <summary>El rol no es asignable por quien edita (mismo motivo estable que al invitar). La API responde 422.</summary>
public sealed class InvitationRoleNotAllowedException(string reason)
    : Exception($"Rol no asignable en la invitación: {reason}")
{
    public string Reason { get; } = reason;
}

/// <summary>
/// HU #14955 — corrige los roles de una invitación PENDIENTE sin tocar token, <c>LastSentAt</c> ni estado.
/// Reutiliza <see cref="IInvitationScopePolicy"/> (misma regla que invitar: SuperAdmin no asignable, tipo de entidad,
/// roles de administrador solo para administradores, alcance OT) y <c>RoleExistsInTenantAsync</c>.
/// </summary>
public sealed class UpdateInvitationRolesHandler(
    IInvitationRepository invitationRepository,
    IInvitationScopePolicy scopePolicy)
{
    public async Task<UpdateInvitationRolesResult> HandleAsync(
        UpdateInvitationRolesCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var roleIds = command.RoleIds?.Distinct().ToList() ?? [];
        if (roleIds.Count == 0)
            throw new NoRolesSelectedException();

        var invitation = await invitationRepository
            .FindForEditAsync(command.InvitationId, command.ScopeTenantId, cancellationToken)
            .ConfigureAwait(false);
        if (invitation is null)
            throw new InvitationNotFoundException();

        if (invitation.Status != "pending")
            throw new InvitationNotPendingException();

        if (command.Editor is { } editor)
        {
            var decision = await scopePolicy.ResolveAsync(
                new InvitationScopeContext(
                    editor.UserId, editor.TenantId, editor.RoleCodes, invitation.TenantId, editor.Channel),
                cancellationToken).ConfigureAwait(false);

            if (!decision.Allowed)
                throw new InvitationRoleNotAllowedException(decision.DenyReason ?? InvitationScopeReasons.InviterNotAuthorized);

            foreach (var roleId in roleIds)
            {
                var option = decision.Roles.FirstOrDefault(r => r.Id == roleId);
                if (option is null)
                    throw new InvitationRoleNotAllowedException(InvitationScopeReasons.RoleNotFound);
                if (!option.Assignable)
                    throw new InvitationRoleNotAllowedException(option.DenyReason ?? InvitationScopeReasons.RoleNotFound);
            }
        }

        foreach (var roleId in roleIds)
        {
            if (!await invitationRepository
                    .RoleExistsInTenantAsync(invitation.TenantId, roleId, cancellationToken)
                    .ConfigureAwait(false))
                throw new Flit.Modules.Security.Domain.Auth.RoleNotFoundException();
        }

        // El estado se vuelve a comprobar DENTRO de la transacción (carrera con «aceptar invitación»).
        var replaced = await invitationRepository
            .ReplaceRolesAsync(invitation.InvitationId, roleIds, command.UpdatedBy, cancellationToken)
            .ConfigureAwait(false);
        if (!replaced)
            throw new InvitationNotPendingException();

        return new UpdateInvitationRolesResult(invitation.InvitationId, roleIds);
    }
}
