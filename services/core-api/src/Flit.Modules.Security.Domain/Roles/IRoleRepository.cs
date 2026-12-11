namespace Flit.Modules.Security.Domain.Roles;

public interface IRoleRepository
{
    Task<bool> CodeExistsAsync(string targetEntityType, string code, CancellationToken ct);
    Task<Guid> CreateAsync(CreateRoleData data, CancellationToken ct);
    Task<RoleDetail?> GetByIdAsync(Guid id, CancellationToken ct);
    Task<bool> HasActiveUsersAsync(Guid id, CancellationToken ct);
    Task SoftDeleteAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<RoleSummary>> ListByTargetEntityTypeAsync(string targetEntityType, CancellationToken ct);
    Task SetPermissionsAsync(Guid roleId, IReadOnlyList<Guid> permissionIds, CancellationToken ct);

    /// <summary>Activa/desactiva un rol del catálogo global (HU #10505). Gobernanza SuperAdmin (HU #10508).</summary>
    Task SetActiveAsync(Guid roleId, bool isActive, CancellationToken ct);

    /// <summary>
    /// Productos (<c>security.modules.product_code</c>) de los módulos a los que pertenecen esos permisos
    /// (HU #12964). Un rol solo puede tener permisos de su producto.
    /// </summary>
    Task<IReadOnlyList<string>> GetPermissionProductCodesAsync(IReadOnlyList<Guid> permissionIds, CancellationToken ct);

    // ── HU #13441: roles propios de un tenant (Admin de Compañía) ─────────────────────────────────

    /// <summary>
    /// Roles que ve un tenant para un tipo de entidad: los globales (<c>tenant_id</c> NULL) y los propios.
    /// Nunca los de otro tenant.
    /// </summary>
    Task<IReadOnlyList<RoleSummary>> ListVisibleToTenantAsync(Guid tenantId, string targetEntityType, CancellationToken ct);

    /// <summary>Detalle del rol si es global o propio del tenant; <c>null</c> si no existe o es de otro tenant.</summary>
    Task<RoleDetail?> GetVisibleToTenantAsync(Guid tenantId, Guid roleId, CancellationToken ct);

    /// <summary>
    /// <c>true</c> si el code ya está tomado para el tenant: lo usa un rol global vigente (cualquier tipo de entidad)
    /// o un rol propio vigente del tenant (HU #13440 AC2).
    /// </summary>
    Task<bool> CodeTakenForTenantAsync(Guid tenantId, string code, CancellationToken ct);

    /// <summary>
    /// HU #13653: codes vigentes (en minúsculas) que empiezan por <paramref name="prefix"/> y chocarían con un rol nuevo
    /// en el ámbito real de unicidad de <c>security.roles</c>. Con <paramref name="tenantId"/>: los globales (cualquier tipo
    /// de entidad) y los propios del tenant. Sin tenant (rol global): los globales del mismo tipo de entidad y los de
    /// cualquier tenant (el disparador <c>tr_roles_tenant_code_not_global</c> los compara). Los borrados no cuentan.
    /// </summary>
    Task<IReadOnlyList<string>> FindTakenCodesAsync(Guid? tenantId, string targetEntityType, string prefix, CancellationToken ct);

    /// <summary>Cambia nombre y descripción de un rol propio del tenant.</summary>
    Task UpdateDetailsAsync(Guid roleId, string name, string? description, CancellationToken ct);

    /// <summary>
    /// HU #14957: guarda nombre/descripción Y permisos del rol en UNA transacción (todo o nada). Con
    /// <paramref name="name"/> <c>null</c> no se toca el detalle (solo permisos).
    /// </summary>
    Task SaveDetailsAndPermissionsAsync(
        Guid roleId, string? name, string? description, IReadOnlyList<Guid> permissionIds, CancellationToken ct);

    /// <summary>Slug y producto de cada permiso pedido (los que no existen, no vuelven).</summary>
    Task<IReadOnlyList<PermissionInfo>> GetPermissionInfosAsync(IReadOnlyList<Guid> permissionIds, CancellationToken ct);

    /// <summary>Productos encendidos para el tenant; <c>plataforma</c> siempre cuenta (fail-closed para el resto).</summary>
    Task<IReadOnlySet<string>> GetEnabledProductCodesAsync(Guid tenantId, CancellationToken ct);

    /// <summary>
    /// Permisos activos que el tenant puede ofrecer al armar un rol propio (los de módulos de productos encendidos),
    /// sin filtrar por lo que posea el caller (eso lo hace el handler).
    /// </summary>
    Task<IReadOnlyList<PermissionInfo>> ListGrantablePermissionsAsync(IReadOnlyCollection<string> productCodes, CancellationToken ct);
}

/// <summary>
/// Un permiso con el producto de su módulo (HU #13441). HU #13666: <paramref name="ModuleName"/> es el nombre legible del
/// módulo (el mismo del Panel SA), para que la compañía no vea códigos internos al armar un rol.
/// </summary>
public sealed record PermissionInfo(Guid Id, string Slug, string Name, string ModuleCode, string ProductCode, string ModuleName = "");

public sealed record CreateRoleData(
    string TargetEntityType,
    string Code,
    string Name,
    string? Description,
    string ProductCode = "tramites",
    Guid? TenantId = null);

public sealed record RoleDetail(
    Guid Id,
    string TargetEntityType,
    string Code,
    string Name,
    string? Description,
    bool IsSystem,
    bool IsActive,
    IReadOnlyList<PermissionSlug> Permissions,
    string ProductCode = "tramites",
    Guid? TenantId = null);

public sealed record PermissionSlug(Guid Id, string Slug, string Name);

public sealed record RoleSummary(
    Guid Id,
    string TargetEntityType,
    string Code,
    string Name,
    string? Description,
    bool IsSystem,
    bool IsActive,
    int PermissionCount,
    DateTimeOffset CreatedAt,
    string ProductCode = "tramites",
    Guid? TenantId = null);
