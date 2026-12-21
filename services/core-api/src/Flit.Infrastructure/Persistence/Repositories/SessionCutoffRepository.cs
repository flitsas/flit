using Flit.Modules.Security.Domain.PermissionOverrides;
using Flit.Modules.Security.Domain.Sessions;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// HU #14827 (ADR-0097, A1): permisos efectivos de personas concretas (mismo <see cref="EffectivePermissionsCalculator"/>
/// y mismas fuentes que el token: roles activos + allow/deny del tenant, allow filtrado por productos habilitados;
/// el SuperAdmin no admite overrides) y marca de corte <c>session_valid_after</c> en una sola sentencia.
/// </summary>
internal sealed class SessionCutoffRepository(FlitDbContext db) : IEffectivePermissionsReader, IUserSessionCutoff
{
    private const string PlatformProduct = "plataforma";
    private const string SuperAdminRole = "SuperAdmin";

    public async Task<EffectivePermissionsSnapshot> ForUsersAsync(
        Guid tenantId, IReadOnlyCollection<Guid> userIds, CancellationToken ct)
    {
        if (userIds.Count == 0)
        {
            return EffectivePermissionsSnapshot.Empty;
        }

        var ids = userIds.Distinct().ToList();
        var rows = await (
            from a in db.UserRoleAssignments.AsNoTracking()
            join r in db.Roles.AsNoTracking() on a.RoleId equals r.Id
            join g in db.RoleGrants.AsNoTracking() on r.Id equals g.RoleId
            join p in db.RbacActions.AsNoTracking() on g.PermissionId equals p.Id
            where a.TenantId == tenantId && ids.Contains(a.UserId) && a.DeletedAt == null
                  && r.IsActive && r.DeletedAt == null && p.IsActive && p.DeletedAt == null
            select new { a.UserId, p.Slug }).Distinct().ToListAsync(ct).ConfigureAwait(false);
        var superAdmins = await (
            from a in db.UserRoleAssignments.AsNoTracking()
            join r in db.Roles.AsNoTracking() on a.RoleId equals r.Id
            where a.TenantId == tenantId && ids.Contains(a.UserId) && a.DeletedAt == null && r.Code == SuperAdminRole
            select a.UserId).Distinct().ToListAsync(ct).ConfigureAwait(false);

        var overrides = await TenantRlsScope.ExecuteAsync(
            db.Database,
            tenantId,
            async () => await (
                from o in db.UserPermissionOverrides.AsNoTracking()
                join p in db.RbacActions.AsNoTracking() on o.PermissionId equals p.Id
                where o.TenantId == tenantId && ids.Contains(o.UserId) && o.DeletedAt == null && p.IsActive && p.DeletedAt == null
                select new { o.UserId, p.Slug, o.ProductCode, o.Effect }).ToListAsync(ct).ConfigureAwait(false),
            ct).ConfigureAwait(false);

        IReadOnlySet<string> enabled = overrides.Any(o => o.Effect == PermissionEffects.Allow && o.ProductCode != PlatformProduct)
            ? await EnabledProductsAsync(tenantId, ct).ConfigureAwait(false)
            : new HashSet<string>(StringComparer.Ordinal);

        var result = new Dictionary<Guid, IReadOnlySet<string>>();
        foreach (var id in ids)
        {
            var roleSlugs = rows.Where(x => x.UserId == id).Select(x => x.Slug).ToList();
            var userOverrides = superAdmins.Contains(id)
                ? []
                : overrides.Where(o => o.UserId == id)
                    .Select(o => new EffectivePermissionOverride(o.Slug, o.ProductCode, o.Effect)).ToList();
            var effective = EffectivePermissionsCalculator.Compute(
                roleSlugs, userOverrides, p => p == PlatformProduct || enabled.Contains(p));
            result[id] = effective.ToHashSet(StringComparer.Ordinal);
        }

        return new EffectivePermissionsSnapshot(result);
    }

    public async Task<EffectivePermissionsSnapshot> ForRoleUsersAsync(Guid roleId, CancellationToken ct)
    {
        var assigned = await db.UserRoleAssignments.AsNoTracking()
            .Where(a => a.RoleId == roleId && a.DeletedAt == null)
            .Select(a => new { a.TenantId, a.UserId })
            .Distinct().ToListAsync(ct).ConfigureAwait(false);

        var all = new Dictionary<Guid, IReadOnlySet<string>>();
        foreach (var tenant in assigned.GroupBy(a => a.TenantId))
        {
            var snap = await ForUsersAsync(tenant.Key, tenant.Select(t => t.UserId).ToList(), ct).ConfigureAwait(false);
            foreach (var (userId, slugs) in snap.ByUser)
            {
                all[userId] = slugs;
            }
        }

        return new EffectivePermissionsSnapshot(all);
    }

    public Task<int> CutAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct)
    {
        if (userIds.Count == 0)
        {
            return Task.FromResult(0);
        }

        var ids = userIds.Distinct().ToList();
        var now = DateTimeOffset.UtcNow;
        return db.Users.Where(u => ids.Contains(u.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.SessionValidAfter, now), ct);
    }

    // Productos encendidos para la empresa y todos sus ancestros (ADR-0057, igual que EffectivePermissionOverrideReader).
    private async Task<IReadOnlySet<string>> EnabledProductsAsync(Guid tenantId, CancellationToken ct)
    {
        if (!db.Database.IsRelational())
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        var codes = await db.Database.SqlQuery<string>($"""
            WITH RECURSIVE chain AS (
                SELECT id, parent_tenant_id, 1 AS depth FROM identity.tenants WHERE id = {tenantId}
                UNION ALL
                SELECT t.id, t.parent_tenant_id, c.depth + 1
                FROM identity.tenants t JOIN chain c ON t.id = c.parent_tenant_id
                WHERE c.depth < 8
            )
            SELECT tp.product_code AS "Value"
            FROM platform.tenant_products tp JOIN chain c ON c.id = tp.tenant_id
            WHERE tp.enabled
            GROUP BY tp.product_code
            HAVING count(*) = (SELECT count(*) FROM chain)
            """).ToListAsync(ct).ConfigureAwait(false);
        return codes.ToHashSet(StringComparer.Ordinal);
    }
}
