using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Security;
using Microsoft.EntityFrameworkCore;

namespace Flit.Identity.Api.Grpc;

/// <summary>HU #14872 H-01b: lectura de <c>security.product_role_suspensions</c> para invalidar tokens emitidos antes de suspender.</summary>
internal sealed class CorteSesionProductoQuery(IIdentityDb db)
{
    public async Task<DateTimeOffset?> SuspensionAsync(Guid tenantId, Guid userId, string productCode, CancellationToken ct) =>
        await db.Set<ProductRoleSuspensionEntity>().AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.UserId == userId && s.ProductCode == productCode)
            .Select(s => (DateTimeOffset?)s.SuspendedAt)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
}