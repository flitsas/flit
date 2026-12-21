using System.Text.Json;
using Flit.Admin.Application.Auditing;
using Flit.Admin.Domain.Companies;
using Flit.Admin.Domain.Companies.Create;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Entities.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Implementación EF Core del alta de compañías sobre <c>identity.tenants</c> (#10118).
///
/// La tabla no tiene RLS, así que la inserción es un único <c>SaveChanges</c> (la
/// estrategia de reintentos de Npgsql lo cubre sin transacción manual). Los triggers
/// de BD (<c>tr_tenants_audit</c>, <c>tr_tenants_row_version</c>) registran auditoría
/// y versión automáticamente. La unicidad del <c>code</c> está garantizada por
/// <c>uq_tenants_code</c>; el handler la valida antes para devolver un 422 amigable.
/// <para>
/// HU #12406: <c>is_group_parent</c> se escribe SIEMPRE junto con <c>tenant_type</c> como
/// <see cref="HeadTenantTypes.IsHead"/> (CHECK <c>ck_tenants_group_parent_by_type</c>, fail-closed).
/// El cambio de tipo deja además una fila en <c>admin.tenant_config_audit_logs</c>
/// (<c>tenant</c>/<c>tenant_type</c>, valor anterior y nuevo) en el MISMO <c>SaveChanges</c>, y el
/// rechazo del trigger de jerarquía (cabeza con hijos) se traduce a
/// <see cref="CompanyHierarchyRejectedException"/> (checklist B12).
/// </para>
/// </summary>
internal sealed class CompanyWriteRepository : ICompanyWriteRepository
{
    internal const string AuditEntityName = "tenant";
    internal const string AuditTenantTypeField = "tenant_type";

    private readonly FlitDbContext _context;
    private readonly IAuditContextAccessor _auditContext;
    private readonly Flit.Admin.Application.Companies.Branding.IBrandingCacheInvalidator _brandingCacheInvalidator;

    public CompanyWriteRepository(
        FlitDbContext context,
        IAuditContextAccessor? auditContext = null,
        Flit.Admin.Application.Companies.Branding.IBrandingCacheInvalidator? brandingCacheInvalidator = null)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _auditContext = auditContext ?? NullAuditContextAccessor.Instance;
        _brandingCacheInvalidator = brandingCacheInvalidator
            ?? Flit.Admin.Application.Companies.Branding.NullBrandingCacheInvalidator.Instance;
    }

    public Task<bool> TaxIdExistsAsync(string taxId, CancellationToken cancellationToken = default) =>
        _context.Tenants.AsNoTracking().AnyAsync(t => t.TaxId == taxId, cancellationToken);

    public async Task<CompanyListItem> CreateAsync(
        NewCompany company,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(company);

        // HU #10505 / ADR-0023: "AdminCompany" es ahora un rol del catálogo GLOBAL
        // (security.roles ya no tiene tenant_id — UNIQUE(code, target_entity_type)). Ya NO se
        // crea una fila de rol por cada compañía nueva (violaría esa unicidad); el catálogo trae
        // una única fila "AdminCompany" (target_entity_type = COMPANY) sembrada por migración/seed,
        // con sus permisos ya asignados. La invitación del primer admin de la compañía (POST
        // /api/v1/security/invitations) resuelve ese rol global por Code, no por tenant.
        var now = DateTimeOffset.UtcNow;
        var tenantId = Guid.NewGuid();

        var entity = new Tenant
        {
            Id = tenantId,
            // HU #13605 — sin Code: Postgres asigna el consecutivo COMP-XXXX (TenantConfiguration) y el SaveChanges
            // lo trae de vuelta para la proyección.
            LegalName = company.LegalName,
            TaxId = company.TaxId,
            TenantType = company.TenantType,
            // HU #12406 — la cabeza nace marcada en la misma fila (ck_tenants_group_parent_by_type).
            IsGroupParent = company.IsGroupParent,
            IsActive = company.IsActive,
            CreatedAt = now,
            CreatedBy = company.CreatedBy,
        };
        _context.Tenants.Add(entity);
        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return await ProjectAsync(entity, cancellationToken, isTransitOffice: false).ConfigureAwait(false);
    }

    public async Task<CompanyListItem?> SetActiveAsync(
        Guid tenantId,
        bool isActive,
        Guid? changedBy,
        CancellationToken cancellationToken = default)
    {
        var entity = await _context.Tenants
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken)
            .ConfigureAwait(false);

        if (entity is null)
        {
            return null;
        }

        // Idempotente: solo persiste si cambia el estado (evita auditoría/row_version vacíos).
        if (entity.IsActive != isActive)
        {
            entity.IsActive = isActive;
            entity.UpdatedAt = DateTimeOffset.UtcNow;
            entity.UpdatedBy = changedBy;
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            // El trigger trg_row_version incrementa row_version en BD; recargar para que la
            // proyección devuelva la versión nueva (concurrencia optimista de la edición).
            await _context.Entry(entity).ReloadAsync(cancellationToken).ConfigureAwait(false);
        }

        return await ProjectAsync(entity, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<CompanyListItem>?> SetActiveManyAsync(
        IReadOnlyList<Guid> tenantIds,
        bool isActive,
        Guid? changedBy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tenantIds);

        // HU #14953: todo o nada. Con Npgsql la transacción de usuario corre DENTRO de la estrategia de reintentos.
        if (_context.Database.IsRelational() && _context.Database.CurrentTransaction is null)
        {
            var strategy = _context.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await _context.Database
                    .BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                var result = await ApplyManyAsync(tenantIds, isActive, changedBy, cancellationToken)
                    .ConfigureAwait(false);
                if (result is null)
                {
                    await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    return null;
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return result;
            }).ConfigureAwait(false);
        }

        return await ApplyManyAsync(tenantIds, isActive, changedBy, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<CompanyListItem>?> ApplyManyAsync(
        IReadOnlyList<Guid> tenantIds,
        bool isActive,
        Guid? changedBy,
        CancellationToken cancellationToken)
    {
        var items = new List<CompanyListItem>(tenantIds.Count);
        foreach (var id in tenantIds)
        {
            var item = await SetActiveAsync(id, isActive, changedBy, cancellationToken).ConfigureAwait(false);
            if (item is null)
            {
                return null;
            }

            items.Add(item);
        }

        return items;
    }

    public async Task<CompanyListItem?> GetByIdAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        var entity = await _context.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken)
            .ConfigureAwait(false);

        return entity is null
            ? null
            : await ProjectAsync(entity, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task<CompanyListItem?> UpdateAsync(
        Guid tenantId,
        string legalName,
        string taxId,
        string tenantType,
        bool isActive,
        Guid? changedBy,
        CancellationToken cancellationToken = default)
    {
        var entity = await _context.Tenants
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken)
            .ConfigureAwait(false);

        if (entity is null)
        {
            return null;
        }

        // Idempotente: solo persiste si algún campo editable cambia (el code es inmutable).
        var changed =
            entity.LegalName != legalName
            || entity.TaxId != taxId
            || entity.TenantType != tenantType
            || entity.IsActive != isActive;

        if (changed)
        {
            var now = DateTimeOffset.UtcNow;
            var previousType = entity.TenantType;
            var previousActive = entity.IsActive;

            entity.LegalName = legalName;
            entity.TaxId = taxId;
            entity.TenantType = tenantType;
            // HU #12406 — is_group_parent acompaña al tipo en la MISMA operación: true al entrar en
            // un tipo de cabeza, false al salir. Si tiene hijos, la base rechaza (trigger).
            entity.IsGroupParent = HeadTenantTypes.IsHead(tenantType);
            entity.IsActive = isActive;
            entity.UpdatedAt = now;
            entity.UpdatedBy = changedBy;

            if (!string.Equals(previousType, tenantType, StringComparison.Ordinal))
            {
                // HU #12406 — el cambio de tipo (y con él, de clase de cabeza) queda registrado con
                // valor anterior y nuevo, en la misma transacción que la fila.
                _context.TenantConfigAuditLogs.Add(new TenantConfigAuditLog
                {
                    Id = Guid.NewGuid(),
                    TenantId = entity.Id,
                    EntityName = AuditEntityName,
                    FieldName = AuditTenantTypeField,
                    OldValue = JsonSerializer.Serialize(previousType),
                    NewValue = JsonSerializer.Serialize(tenantType),
                    ChangedAt = now,
                    ChangedBy = changedBy,
                    ClientIp = _auditContext.ClientIp,
                    Operation = AuditVocabulary.Operations.Update,
                    Result = AuditVocabulary.Results.Success,
                    Module = AuditVocabulary.Modules.Companies,
                    TargetEntityType = "TENANT",
                    TargetEntityId = entity.Id,
                });
            }

            try
            {
                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException ex) when (IsHierarchyRejection(ex, out var detail))
            {
                // Nada quedó escrito (ni el tipo ni la auditoría): se descarta el rastro en memoria.
                _context.ChangeTracker.Clear();
                throw new CompanyHierarchyRejectedException(tenantId, detail);
            }

            // El trigger trg_row_version incrementa row_version en BD; recargar para que la
            // proyección devuelva la versión nueva (si no, una edición posterior del mismo
            // cliente daría un 409 falso al reenviar la versión vieja).
            await _context.Entry(entity).ReloadAsync(cancellationToken).ConfigureAwait(false);

            // HU #12418 AC7 — apagar (o encender) la clase MARCA_BLANCA, o (des)activar la cabeza,
            // debe invalidar la marca resuelta en /public/branding y /me/branding en el mismo plazo
            // que publicar/retirar.
            var tenantTypeChangedToOrFromMarcaBlanca = !string.Equals(previousType, tenantType, StringComparison.Ordinal)
                && (previousType == CompanyTenantTypes.MarcaBlanca || tenantType == CompanyTenantTypes.MarcaBlanca);
            var wasMarcaBlancaAndActiveFlagChanged = tenantType == CompanyTenantTypes.MarcaBlanca
                && previousActive != isActive;
            if (tenantTypeChangedToOrFromMarcaBlanca || wasMarcaBlancaAndActiveFlagChanged)
            {
                _brandingCacheInvalidator.InvalidateTenant(entity.Id);
            }
        }

        return await ProjectAsync(entity, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// HU #12406 — <c>check_violation</c> (23514) de <c>tr_tenants_hierarchy</c>: la clase de una cabeza
    /// con hijos es inmutable y una cabeza con hijos no deja de serlo. Otros 23514 (p.ej. el CHECK del
    /// catálogo) no se enmascaran: el handler ya validó el catálogo antes.
    /// </summary>
    private static bool IsHierarchyRejection(DbUpdateException ex, out string detail)
    {
        if (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.CheckViolation } pg
            && pg.MessageText.Contains("tiene hijos vinculados", StringComparison.Ordinal))
        {
            detail = pg.MessageText;
            return true;
        }

        detail = string.Empty;
        return false;
    }

    private async Task<CompanyListItem> ProjectAsync(
        Tenant entity,
        CancellationToken cancellationToken,
        bool? isTransitOffice = null)
    {
        var isOt = isTransitOffice
            ?? await _context.TransitOfficeProfiles
                .AsNoTracking()
                .AnyAsync(p => p.TenantId == entity.Id, cancellationToken)
                .ConfigureAwait(false);

        return new CompanyListItem
        {
            Id = entity.Id,
            Nit = entity.TaxId,
            RazonSocial = entity.LegalName,
            Code = entity.Code,
            TenantType = entity.TenantType,
            ParentTenantId = entity.ParentTenantId,
            IsTransitOffice = isOt,
            EstadoActivo = entity.IsActive,
            FechaCreacion = entity.CreatedAt,
            RowVersion = entity.RowVersion,
        };
    }
}
