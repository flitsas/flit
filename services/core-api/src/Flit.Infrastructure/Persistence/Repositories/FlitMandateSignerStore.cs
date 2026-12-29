using System.Text.Json;
using Flit.Admin.Domain.Companies.MandateSigners;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// HU #15258 — Mandatario de FLIT sobre <c>admin.mandate_signers</c> (<c>is_flit</c>, sin organismo). Cada escritura va
/// con su auditoría (sin PII) en una transacción con el contexto RLS de la compañía Plataforma.
/// </summary>
internal sealed class FlitMandateSignerStore(FlitDbContext context) : IFlitMandateSignerStore
{
    private const string PlatformTenantType = "FLIT";
    private const string EntityName = "mandate_signer";
    private const string DocumentIndex = "uq_mandate_signers_flit_document";

    public Task<Guid?> GetPlatformTenantIdAsync(CancellationToken cancellationToken = default) =>
        CrossTenantRead.ExecuteAsync(
            context,
            () => context.Tenants.AsNoTracking()
                .Where(t => t.TenantType == PlatformTenantType && t.IsActive)
                .OrderBy(t => t.CreatedAt)
                .ThenBy(t => t.Id)
                .Select(t => (Guid?)t.Id)
                .FirstOrDefaultAsync(cancellationToken),
            cancellationToken);

    public async Task<bool> ExistsByDocumentAsync(
        string documentType, string documentNumber, Guid? excludeId, CancellationToken cancellationToken = default)
    {
        var type = documentType.Trim().ToUpperInvariant();
        var number = documentNumber.Trim().ToUpperInvariant();
#pragma warning disable CA1304, CA1311 // Traducido a upper() por EF.
        return await context.MandateSigners.AsNoTracking()
            .AnyAsync(
                s => s.IsFlit && s.DeletedAt == null && s.Id != excludeId
                    && s.DocumentType.Trim().ToUpper() == type
                    && s.DocumentNumber!.Trim().ToUpper() == number,
                cancellationToken)
            .ConfigureAwait(false);
#pragma warning restore CA1304, CA1311
    }

    public async Task<IReadOnlyList<Guid>> ListIdsAsync(CancellationToken cancellationToken = default) =>
        await context.MandateSigners.AsNoTracking()
            .Where(s => s.IsFlit && s.DeletedAt == null)
            .OrderByDescending(s => s.IsActive)
            .ThenBy(s => s.FullName)
            .Select(s => s.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public Task<IReadOnlyList<FlitMandateSignerCompanyName>> ListCompanyNamesAsync(
        Guid id, CancellationToken cancellationToken = default) =>
        CrossTenantRead.ExecuteAsync<IReadOnlyList<FlitMandateSignerCompanyName>>(
            context,
            async () =>
            {
                var rows = await context.Tenants.AsNoTracking()
                    .Where(t => context.FlitMandataryAssignments.Any(
                        a => a.MandateSignerId == id && a.IsActive && a.CompanyTenantId == t.Id))
                    .OrderBy(t => t.LegalName)
                    .Select(t => new { t.Id, t.LegalName })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                return [.. rows.Select(t => new FlitMandateSignerCompanyName(t.Id, t.LegalName))];
            },
            cancellationToken);

    public Task<Guid> CreateAsync(SaveFlitMandateSignerData data, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        return WriteAsync(
            data.PlatformTenantId,
            async () =>
            {
                var id = Guid.NewGuid();
                var now = DateTimeOffset.UtcNow;
                var signer = new MandateSigner
                {
                    Id = id,
                    IsFlit = true,
                    TransitOfficeId = null,
                    SignerModel = MandateSignerModels.Natural,
                    SignatureMethod = MandateSignatureMethods.Biometria,
                    IsActive = true,
                    RegisteredAt = data.RegisteredAt,
                    CreatedAt = now,
                    CreatedBy = data.ActorId,
                };
                Apply(signer, data);
                context.MandateSigners.Add(signer);
                AddAudit(data.PlatformTenantId, "created", null, Payload(id, data.IntegrityHash), data.ActorId, now);
                await SaveAsync(cancellationToken).ConfigureAwait(false);
                return id;
            },
            cancellationToken);
    }

    public Task<bool> UpdateAsync(
        Guid id, SaveFlitMandateSignerData data, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        return WriteAsync(
            data.PlatformTenantId,
            async () =>
            {
                var signer = await FindActiveAsync(id, cancellationToken).ConfigureAwait(false);
                if (signer is null)
                {
                    return false;
                }

                var now = DateTimeOffset.UtcNow;
                var previous = Payload(signer.Id, signer.IntegrityHash);
                Apply(signer, data);
                signer.UpdatedAt = now;
                signer.UpdatedBy = data.ActorId;
                AddAudit(
                    data.PlatformTenantId, "updated", previous, Payload(id, data.IntegrityHash), data.ActorId, now);
                await SaveAsync(cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken);
    }

    public Task<bool> InactivateAsync(
        Guid id, Guid platformTenantId, Guid? changedBy, CancellationToken cancellationToken = default) =>
        SetActiveAsync(id, platformTenantId, false, changedBy, cancellationToken);

    public Task<bool> ReactivateAsync(
        Guid id, Guid platformTenantId, Guid? changedBy, CancellationToken cancellationToken = default) =>
        SetActiveAsync(id, platformTenantId, true, changedBy, cancellationToken);

    private Task<bool> SetActiveAsync(
        Guid id, Guid platformTenantId, bool active, Guid? changedBy, CancellationToken cancellationToken) =>
        WriteAsync(
            platformTenantId,
            async () =>
            {
                var signer = await context.MandateSigners.FirstOrDefaultAsync(
                    s => s.Id == id && s.IsFlit && s.IsActive != active && s.DeletedAt == null,
                    cancellationToken).ConfigureAwait(false);
                if (signer is null)
                {
                    return false;
                }

                var now = DateTimeOffset.UtcNow;
                signer.IsActive = active;
                signer.UpdatedAt = now;
                signer.UpdatedBy = changedBy;
                AddAudit(
                    platformTenantId, "is_active",
                    JsonSerializer.Serialize(new { mandateSignerId = id, isActive = !active }),
                    JsonSerializer.Serialize(new { mandateSignerId = id, isActive = active }),
                    changedBy, now);
                await SaveAsync(cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken);

    private Task<MandateSigner?> FindActiveAsync(Guid id, CancellationToken cancellationToken) =>
        context.MandateSigners.FirstOrDefaultAsync(
            s => s.Id == id && s.IsFlit && s.IsActive && s.DeletedAt == null, cancellationToken);

    private static void Apply(MandateSigner signer, SaveFlitMandateSignerData data)
    {
        signer.FullName = data.FullName;
        signer.DocumentType = data.DocumentType;
        signer.DocumentNumber = data.DocumentNumber;
        signer.Email = data.Email;
        signer.IntegrityHash = data.IntegrityHash;
        signer.ValidityKind = data.ValidityKind;
        signer.ValidFrom = data.ValidFrom;
        signer.ValidTo = data.ValidTo;
    }

    private static string Payload(Guid id, string integrityHash) =>
        JsonSerializer.Serialize(new { mandateSignerId = id, integrityHash, isFlit = true });

    private void AddAudit(
        Guid tenantId, string field, string? oldValue, string newValue, Guid? changedBy, DateTimeOffset now) =>
        context.TenantConfigAuditLogs.Add(new TenantConfigAuditLog
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EntityName = EntityName,
            FieldName = field,
            OldValue = oldValue,
            NewValue = newValue,
            ChangedAt = now,
            ChangedBy = changedBy,
        });

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
                ConstraintName: DocumentIndex,
            })
        {
            throw new FlitMandateSignerDuplicateException(FlitMandateSignerDuplicateException.DefaultMessage, ex);
        }
    }

    private async Task<T> WriteAsync<T>(Guid tenantId, Func<Task<T>> persist, CancellationToken cancellationToken)
    {
        if (!context.Database.IsRelational())
        {
            return await persist().ConfigureAwait(false);
        }

        var strategy = context.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            context.ChangeTracker.Clear();
            var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                await context.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT set_config('app.current_tenant_id', {tenantId.ToString()}, true)",
                    cancellationToken).ConfigureAwait(false);
                var result = await persist().ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return result;
            }
        }).ConfigureAwait(false);
    }
}
