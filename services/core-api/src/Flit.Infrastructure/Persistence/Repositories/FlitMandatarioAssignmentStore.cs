using System.Text.Json;
using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// HU #15263 — asignaciones del Mandatario de FLIT. La escritura va con candado por compañía y su auditoría en la misma
/// transacción, con el contexto RLS de la compañía.
/// </summary>
internal sealed class FlitMandatarioAssignmentStore(FlitDbContext context) : IFlitMandatarioAssignmentStore
{
    private const string EntityName = "flit_mandatary_assignment";
    private const string ActiveIndex = "uq_flit_mandatary_assignments_company";

    public Task<FlitMandateSignerCompanyName?> FindCompanyAsync(
        Guid companyTenantId, CancellationToken cancellationToken = default) =>
        CrossTenantRead.ExecuteAsync(
            context,
            () => context.Tenants.AsNoTracking()
                .Where(t => t.Id == companyTenantId && t.IsActive && t.TenantType != "FLIT")
                .Select(t => new FlitMandateSignerCompanyName(t.Id, t.LegalName))
                .FirstOrDefaultAsync(cancellationToken),
            cancellationToken);

    public async Task<FlitMandatarioAssignment?> FindActiveByCompanyAsync(
        Guid companyTenantId, CancellationToken cancellationToken = default) =>
        await ReadAsync(a => a.CompanyTenantId == companyTenantId, cancellationToken).ConfigureAwait(false)
            is [var row, ..] ? row : null;

    public Task<IReadOnlyList<FlitMandatarioAssignment>> ListBySignerAsync(
        Guid mandateSignerId, CancellationToken cancellationToken = default) =>
        ReadAsync(a => a.MandateSignerId == mandateSignerId, cancellationToken);

    public Task<IReadOnlyList<FlitMandatarioAssignment>> ListActiveAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(a => a.IsActive, cancellationToken);

    private Task<IReadOnlyList<FlitMandatarioAssignment>> ReadAsync(
        System.Linq.Expressions.Expression<Func<FlitMandataryAssignment, bool>> filter,
        CancellationToken cancellationToken) =>
        CrossTenantRead.ExecuteAsync<IReadOnlyList<FlitMandatarioAssignment>>(
            context,
            async () =>
            {
                var rows = await (
                        from a in context.FlitMandataryAssignments.AsNoTracking().Where(filter)
                        where a.IsActive
                        join t in context.Tenants.AsNoTracking() on a.CompanyTenantId equals t.Id
                        join s in context.MandateSigners.AsNoTracking() on a.MandateSignerId equals s.Id
                        orderby t.LegalName
                        select new { a.CompanyTenantId, t.LegalName, a.MandateSignerId, s.FullName, a.AssignedAt })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                return
                [
                    .. rows.Select(r => new FlitMandatarioAssignment(
                        r.CompanyTenantId, r.LegalName, r.MandateSignerId, r.FullName, r.AssignedAt)),
                ];
            },
            cancellationToken);

    public async Task<bool> ReplaceAsync(
        Guid companyTenantId,
        Guid? expectedSignerId,
        Guid? newSignerId,
        Guid? actorId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (!context.Database.IsRelational())
            {
                return await PersistAsync(companyTenantId, expectedSignerId, newSignerId, actorId, cancellationToken)
                    .ConfigureAwait(false);
            }

            var strategy = context.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                context.ChangeTracker.Clear();
                var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await using (transaction.ConfigureAwait(false))
                {
                    await context.Database.ExecuteSqlInterpolatedAsync(
                        $"SELECT set_config('app.current_tenant_id', {companyTenantId.ToString()}, true)",
                        cancellationToken).ConfigureAwait(false);
                    await context.Database.ExecuteSqlInterpolatedAsync(
                        $"SELECT pg_advisory_xact_lock(hashtextextended({EntityName + companyTenantId}, 0))",
                        cancellationToken).ConfigureAwait(false);
                    var saved = await PersistAsync(
                        companyTenantId, expectedSignerId, newSignerId, actorId, cancellationToken)
                        .ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    return saved;
                }
            }).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
                ConstraintName: ActiveIndex,
            })
        {
            return false;
        }
    }

    private async Task<bool> PersistAsync(
        Guid companyTenantId,
        Guid? expectedSignerId,
        Guid? newSignerId,
        Guid? actorId,
        CancellationToken cancellationToken)
    {
        var current = await context.FlitMandataryAssignments
            .FirstOrDefaultAsync(a => a.CompanyTenantId == companyTenantId && a.IsActive, cancellationToken)
            .ConfigureAwait(false);
        if (current?.MandateSignerId != expectedSignerId)
        {
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        if (current is not null)
        {
            current.IsActive = false;
            current.RemovedAt = now;
            current.RemovedBy = actorId;
            // Primero la baja: el índice de «una activa por compañía» no es diferible.
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        if (newSignerId is { } signerId)
        {
            context.FlitMandataryAssignments.Add(new FlitMandataryAssignment
            {
                Id = Guid.NewGuid(),
                CompanyTenantId = companyTenantId,
                MandateSignerId = signerId,
                IsActive = true,
                AssignedAt = now,
                AssignedBy = actorId,
            });
        }

        var operation = newSignerId is null ? "removed" : expectedSignerId is null ? "assigned" : "replaced";
        context.TenantConfigAuditLogs.Add(new TenantConfigAuditLog
        {
            Id = Guid.NewGuid(),
            TenantId = companyTenantId,
            EntityName = EntityName,
            FieldName = operation,
            OldValue = expectedSignerId is null ? null : JsonSerializer.Serialize(new { mandateSignerId = expectedSignerId }),
            NewValue = JsonSerializer.Serialize(new { mandateSignerId = newSignerId, operation }),
            ChangedAt = now,
            ChangedBy = actorId,
        });
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }
}
