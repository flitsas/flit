using Flit.Modules.Security.Domain.Sessions;

namespace Flit.Modules.Security.Application.PermissionOverrides;

/// <summary>
/// HU #14827 (ADR-0097, A1): corta la sesión de las personas cuyo conjunto de permisos efectivos cambió (se pierde o se
/// gana alguno) o cuyo rol cambió. El corte es una marca en <c>session_valid_after</c>: una persona sin sesión la recibe
/// igual y el cambio aplica en su próximo login. Quien edita nunca se corta. Una sola sentencia por operación.
/// </summary>
public sealed class SessionCutoffCoordinator(IEffectivePermissionsReader reader, IUserSessionCutoff cutoff)
{
    public Task<EffectivePermissionsSnapshot> CaptureUserAsync(Guid tenantId, Guid userId, CancellationToken ct) =>
        reader.ForUsersAsync(tenantId, [userId], ct);

    public Task<EffectivePermissionsSnapshot> CaptureRoleUsersAsync(Guid roleId, CancellationToken ct) =>
        reader.ForRoleUsersAsync(roleId, ct);

    /// <summary>Corta a quien tenga un conjunto distinto antes y después. Devuelve los usuarios cortados.</summary>
    public async Task<IReadOnlyList<Guid>> CutIfChangedAsync(
        EffectivePermissionsSnapshot before, EffectivePermissionsSnapshot after, Guid? editorUserId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var changed = before.ByUser.Keys.Union(after.ByUser.Keys)
            .Where(id => id != editorUserId && !before.Of(id).SetEquals(after.Of(id)))
            .ToList();
        return await CutAsync(changed, editorUserId, ct).ConfigureAwait(false);
    }

    /// <summary>Corta sin comparar (cambio de rol): excluye a quien edita.</summary>
    public async Task<IReadOnlyList<Guid>> CutAsync(IEnumerable<Guid> userIds, Guid? editorUserId, CancellationToken ct)
    {
        var ids = userIds.Where(id => id != editorUserId).Distinct().ToList();
        if (ids.Count > 0)
        {
            await cutoff.CutAsync(ids, ct).ConfigureAwait(false);
        }

        return ids;
    }
}
