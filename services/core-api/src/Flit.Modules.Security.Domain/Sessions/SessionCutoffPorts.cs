namespace Flit.Modules.Security.Domain.Sessions;

/// <summary>Permisos efectivos (slugs) por usuario en un instante. Un usuario ausente equivale a conjunto vacío.</summary>
public sealed record EffectivePermissionsSnapshot(IReadOnlyDictionary<Guid, IReadOnlySet<string>> ByUser)
{
    public static EffectivePermissionsSnapshot Empty { get; } = new(new Dictionary<Guid, IReadOnlySet<string>>());

    public IReadOnlySet<string> Of(Guid userId) =>
        ByUser.TryGetValue(userId, out var set) ? set : new HashSet<string>(StringComparer.Ordinal);
}

/// <summary>
/// Épica #14492, HU #14827 (ADR-0097, A1): lee los permisos efectivos (rol + allow − deny, mismo
/// <c>EffectivePermissionsCalculator</c> del token) de personas concretas o de todas las que tienen un rol.
/// </summary>
public interface IEffectivePermissionsReader
{
    /// <summary>Permisos efectivos de los usuarios en el tenant indicado.</summary>
    Task<EffectivePermissionsSnapshot> ForUsersAsync(Guid tenantId, IReadOnlyCollection<Guid> userIds, CancellationToken ct);

    /// <summary>Permisos efectivos de todas las personas con asignación activa a <paramref name="roleId"/> (en cualquier tenant).</summary>
    Task<EffectivePermissionsSnapshot> ForRoleUsersAsync(Guid roleId, CancellationToken ct);
}

/// <summary>Fija <c>identity.users.session_valid_after = now()</c> en una sola sentencia (<c>WHERE id IN</c>).</summary>
public interface IUserSessionCutoff
{
    /// <returns>Filas actualizadas.</returns>
    Task<int> CutAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct);
}
