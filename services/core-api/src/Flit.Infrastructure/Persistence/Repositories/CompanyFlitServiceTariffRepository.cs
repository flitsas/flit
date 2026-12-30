using Flit.Admin.Domain.Plataforma.FlitService;
using Flit.Admin.Domain.Plataforma.MontosAnuales;
using Flit.Platform.Sdk;
using Microsoft.EntityFrameworkCore;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Servicio FLIT por compañía, tipo y año (HU #15297). Toda consulta filtra <c>tenant_id</c> además de fijarlo para
/// RLS; lo retirado lo oculta el filtro global. No consulta <c>admin.persona_natural_tariffs</c>.
/// </summary>
internal sealed class CompanyFlitServiceTariffRepository(FlitDbContext context) : ICompanyFlitServiceTariffRepository
{
    private static readonly Dictionary<string, MontoAnualReferencia> Referencias = new(StringComparer.Ordinal)
    {
        ["fk_company_flit_service_tariffs_years"] = MontoAnualReferencia.Anio,
        ["fk_company_flit_service_tariffs_tenants"] = MontoAnualReferencia.Compania,
        ["fk_company_flit_service_tariffs_procedure_types"] = MontoAnualReferencia.TipoTramite,
    };

    public async Task<FlitServiceCompany?> GetCompanyAsync(Guid tenantId, CancellationToken cancellationToken = default)
    {
        var name = await context.Tenants.AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => t.LegalName)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return name is null ? null : new FlitServiceCompany(name, tenantId == PlatformTenants.PersonaNatural);
    }

    public Task<bool> YearExistsAsync(short year, CancellationToken cancellationToken = default) =>
        context.CompanyTariffYears.AsNoTracking().AnyAsync(x => x.Year == year, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, bool>> GetProcedureTypesAsync(
        IReadOnlyCollection<Guid> procedureTypeIds,
        CancellationToken cancellationToken = default) =>
        await context.ProcedureTypes.AsNoTracking()
            .Where(t => procedureTypeIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.IsActive, cancellationToken)
            .ConfigureAwait(false);

    public Task<IReadOnlyList<FlitServiceTariffItem>> ListAsync(
        Guid tenantId,
        short year,
        CancellationToken cancellationToken = default) =>
        TenantRlsScope.ExecuteAsync<IReadOnlyList<FlitServiceTariffItem>>(
            context,
            tenantId,
            async () => await (
                    from type in context.ProcedureTypes.AsNoTracking()
                    join row in context.CompanyFlitServiceTariffs.AsNoTracking()
                            .Where(x => x.TenantId == tenantId && x.TariffYear == year)
                        on type.Id equals row.ProcedureTypeId into rows
                    from tariff in rows.DefaultIfEmpty()
                    where type.IsActive || tariff != null
                    orderby type.Family, type.Name, type.Code
                    select new FlitServiceTariffItem(
                        type.Id,
                        type.Code,
                        type.Name,
                        type.Family,
                        type.IsActive,
                        (long?)tariff.AmountCop,
                        (long?)tariff.RowVersion,
                        tariff.UpdatedAt ?? (DateTimeOffset?)tariff.CreatedAt))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false),
            cancellationToken);

    public Task SaveAsync(
        Guid tenantId,
        short year,
        IReadOnlyList<FlitServiceTariffChange> changes,
        Guid actorId,
        CancellationToken cancellationToken = default) =>
        MontosAnualesErrores.GuardarAsync(() => TenantRlsScope.ExecuteAsync(
            context,
            tenantId,
            async () =>
            {
                // Un corte transitorio repite este bloque: lo rastreado en el intento anterior ya no vale.
                context.ChangeTracker.Clear();

                var typeIds = changes.Select(c => c.ProcedureTypeId).ToList();
                var current = await context.CompanyFlitServiceTariffs
                    .Where(x => x.TenantId == tenantId && x.TariffYear == year && typeIds.Contains(x.ProcedureTypeId))
                    .ToDictionaryAsync(x => x.ProcedureTypeId, cancellationToken)
                    .ConfigureAwait(false);

                var now = DateTimeOffset.UtcNow;
                var indices = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
                for (var i = 0; i < changes.Count; i++)
                {
                    var change = changes[i];
                    var row = current.GetValueOrDefault(change.ProcedureTypeId);
                    if (row?.RowVersion != change.RowVersion)
                        throw new MontoAnualConcurrencyException(i);

                    if (change.AmountCop is not { } amount)
                    {
                        if (row is null)
                            continue;
                        row.DeletedAt = now;
                        row.DeletedBy = actorId;
                    }
                    else if (row is null)
                    {
                        row = new CompanyFlitServiceTariff
                        {
                            Id = Guid.CreateVersion7(),
                            TenantId = tenantId,
                            TariffYear = year,
                            ProcedureTypeId = change.ProcedureTypeId,
                            AmountCop = amount,
                            CreatedAt = now,
                            CreatedBy = actorId,
                        };
                        context.CompanyFlitServiceTariffs.Add(row);
                    }
                    else
                    {
                        row.AmountCop = amount;
                        row.UpdatedAt = now;
                        row.UpdatedBy = actorId;
                    }

                    indices[row] = i;
                }

                try
                {
                    return await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (DbUpdateException ex) when (MontosAnualesErrores.Traducir(
                    ex, indices, "uq_company_flit_service_tariffs_current", Referencias) is { } traducido)
                {
                    throw traducido;
                }
            },
            cancellationToken));

    public Task<FlitServiceAmount?> FindAmountAsync(
        Guid tenantId,
        short year,
        Guid procedureTypeId,
        CancellationToken cancellationToken = default) =>
        TenantRlsScope.ExecuteAsync(
            context,
            tenantId,
            () => context.CompanyFlitServiceTariffs.AsNoTracking()
                .Where(x => x.TenantId == tenantId && x.TariffYear == year && x.ProcedureTypeId == procedureTypeId)
                .Select(x => new FlitServiceAmount(x.Id, x.AmountCop))
                .FirstOrDefaultAsync(cancellationToken),
            cancellationToken);
}
