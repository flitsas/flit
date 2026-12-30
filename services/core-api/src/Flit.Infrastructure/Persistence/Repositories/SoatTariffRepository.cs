using Flit.Admin.Domain.Plataforma.MontosAnuales;
using Flit.Admin.Domain.Plataforma.Soat;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Tramos de cilindraje y primas SOAT (HU #15298). Lo retirado lo oculta el filtro global, también para
/// <c>HasTariffs</c> y para el motor.
/// </summary>
internal sealed class SoatTariffRepository(FlitDbContext context) : ISoatTariffRepository
{
    private static readonly Dictionary<string, MontoAnualReferencia> Referencias = new(StringComparer.Ordinal)
    {
        ["fk_soat_renewal_tariffs_years"] = MontoAnualReferencia.Anio,
        ["fk_soat_renewal_tariffs_classes"] = MontoAnualReferencia.Clase,
        ["fk_soat_renewal_tariffs_bands"] = MontoAnualReferencia.Tramo,
    };

    public Task<bool> YearExistsAsync(short year, CancellationToken cancellationToken = default) =>
        context.CompanyTariffYears.AsNoTracking().AnyAsync(x => x.Year == year, cancellationToken);

    public async Task<IReadOnlyList<SoatBandItem>> ListBandsAsync(CancellationToken cancellationToken = default) =>
        await context.SoatDisplacementBands.AsNoTracking()
            .OrderBy(b => b.MinCc).ThenBy(b => b.Code)
            .Select(b => new SoatBandItem(
                b.Id,
                b.Code,
                b.Name,
                b.MinCc,
                b.MaxCc,
                b.IsActive,
                b.RowVersion,
                b.UpdatedAt ?? b.CreatedAt,
                context.SoatRenewalTariffs.Any(t => t.SoatDisplacementBandId == b.Id)))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<SoatBandItem> CreateBandAsync(
        string code,
        string name,
        int minCc,
        int? maxCc,
        Guid actorId,
        CancellationToken cancellationToken = default)
    {
        var entity = new SoatDisplacementBand
        {
            Id = Guid.CreateVersion7(),
            Code = code,
            Name = name,
            MinCc = minCc,
            MaxCc = maxCc,
            CreatedAt = DateTimeOffset.UtcNow,
            CreatedBy = actorId,
        };
        var retry = false;
        return await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            context.ChangeTracker.Clear();
            // Si el corte llegó después de confirmar, el tramo ya existe con este id: no es un duplicado.
            if (!retry || !await context.SoatDisplacementBands.AnyAsync(b => b.Id == entity.Id, cancellationToken).ConfigureAwait(false))
            {
                retry = true;
                context.SoatDisplacementBands.Add(entity);
                await SaveBandAsync(cancellationToken).ConfigureAwait(false);
            }

            // Se relee: la base guarda microsegundos y la fecha en memoria no sería la misma que devuelve la consulta.
            return ToItem(
                await context.SoatDisplacementBands.AsNoTracking()
                    .SingleAsync(b => b.Id == entity.Id, cancellationToken).ConfigureAwait(false),
                hasTariffs: false);
        }).ConfigureAwait(false);
    }

    public async Task<SoatBandItem> UpdateBandAsync(
        Guid id,
        SoatBandUpdate update,
        Guid actorId,
        CancellationToken cancellationToken = default) =>
        await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            // Un corte transitorio repite este bloque: lo rastreado en el intento anterior ya no vale.
            context.ChangeTracker.Clear();
            var tx = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (tx.ConfigureAwait(false))
            {
                // FOR UPDATE espera a las altas de primas en curso (su FK toma KEY SHARE); un UPDATE solo no lo hace (SF-13).
                var band = (await context.SoatDisplacementBands
                        .FromSqlInterpolated(
                            $"SELECT * FROM catalogs.soat_displacement_bands WHERE id = {id} AND deleted_at IS NULL FOR UPDATE")
                        .IgnoreQueryFilters()
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false))
                    .SingleOrDefault() ?? throw new SoatBandNotFoundException();
                if (band.RowVersion != update.RowVersion)
                    throw new SoatBandConcurrencyException();

                var hasTariffs = await context.SoatRenewalTariffs
                    .AnyAsync(t => t.SoatDisplacementBandId == id, cancellationToken)
                    .ConfigureAwait(false);
                if (hasTariffs && (band.MinCc != update.MinCc || band.MaxCc != update.MaxCc))
                    throw new SoatBandHasTariffsException();

                band.Name = update.Name;
                band.MinCc = update.MinCc;
                band.MaxCc = update.MaxCc;
                band.IsActive = update.IsActive;
                band.UpdatedAt = DateTimeOffset.UtcNow;
                band.UpdatedBy = actorId;
                await SaveBandAsync(cancellationToken).ConfigureAwait(false);
                // row_version lo sube un trigger: sin releer, la respuesta llevaría la versión anterior.
                await context.Entry(band).ReloadAsync(cancellationToken).ConfigureAwait(false);
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
                return ToItem(band, hasTariffs);
            }
        }).ConfigureAwait(false);

    public async Task<IReadOnlyList<SoatClassItem>> ListClassesAsync(CancellationToken cancellationToken = default) =>
        await context.VehicleTariffClasses.AsNoTracking()
            .OrderBy(c => c.Code)
            .Select(c => new SoatClassItem(c.Id, c.Code, c.Name, c.IsActive))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyList<SoatTariffItem>> ListTariffsAsync(
        short year,
        CancellationToken cancellationToken = default) =>
        await context.SoatRenewalTariffs.AsNoTracking()
            .Where(t => t.TariffYear == year)
            .OrderBy(t => t.VehicleTariffClassId).ThenBy(t => t.SoatDisplacementBandId)
            .Select(t => new SoatTariffItem(
                t.VehicleTariffClassId, t.SoatDisplacementBandId, t.AmountCop, t.RowVersion, t.UpdatedAt ?? t.CreatedAt))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task SaveTariffsAsync(
        short year,
        IReadOnlyList<SoatTariffChange> changes,
        IReadOnlyDictionary<Guid, SoatBandItem> validatedBands,
        Guid actorId,
        CancellationToken cancellationToken = default) =>
        await MontosAnualesErrores.GuardarAsync(() => context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            context.ChangeTracker.Clear();
            var tx = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (tx.ConfigureAwait(false))
            {
                await LockBandsAsync(changes, validatedBands, cancellationToken).ConfigureAwait(false);
                var indices = await ApplyAsync(year, changes, actorId, cancellationToken).ConfigureAwait(false);
                try
                {
                    await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (DbUpdateException ex) when (MontosAnualesErrores.Traducir(
                    ex, indices, "uq_soat_renewal_tariffs_current", Referencias) is { } traducido)
                {
                    throw traducido;
                }

                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
        })).ConfigureAwait(false);

    public async Task<SoatTariffLookup> FindTariffAsync(
        short year,
        Guid vehicleTariffClassId,
        int? displacementCc,
        CancellationToken cancellationToken = default)
    {
        if (displacementCc is not { } cc)
            return new SoatTariffLookup(SoatTariffLookupStatus.SinCilindraje, null, null);

        // El EXCLUDE del DDL 231 garantiza que hay como mucho un tramo activo por cilindraje.
        var band = await context.SoatDisplacementBands.AsNoTracking()
            .Where(b => b.IsActive && b.MinCc <= cc && (b.MaxCc == null || b.MaxCc >= cc))
            .Select(b => (Guid?)b.Id)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (band is null)
            return new SoatTariffLookup(SoatTariffLookupStatus.SinTramo, null, null);

        var tariff = await context.SoatRenewalTariffs.AsNoTracking()
            .Where(t => t.TariffYear == year
                && t.VehicleTariffClassId == vehicleTariffClassId
                && t.SoatDisplacementBandId == band)
            .Select(t => new { t.Id, t.AmountCop })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return tariff is null
            ? new SoatTariffLookup(SoatTariffLookupStatus.SinTarifa, null, null)
            : new SoatTariffLookup(SoatTariffLookupStatus.Disponible, tariff.AmountCop, tariff.Id);
    }

    /// <summary>
    /// Fija los tramos mientras se guarda. Si alguno cambió de límites o de estado desde que se validó, la prima se
    /// cargaría para otro rango: conflicto.
    /// </summary>
    private async Task LockBandsAsync(
        IReadOnlyList<SoatTariffChange> changes,
        IReadOnlyDictionary<Guid, SoatBandItem> validatedBands,
        CancellationToken cancellationToken)
    {
        var ids = changes.Select(c => c.SoatDisplacementBandId).Distinct().ToArray();
        var locked = (await context.SoatDisplacementBands
                .FromSqlInterpolated(
                    $"SELECT * FROM catalogs.soat_displacement_bands WHERE id = ANY({ids}) AND deleted_at IS NULL ORDER BY id FOR SHARE")
                .IgnoreQueryFilters()
                .AsNoTracking()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .ToDictionary(b => b.Id);

        for (var i = 0; i < changes.Count; i++)
        {
            var id = changes[i].SoatDisplacementBandId;
            if (!locked.TryGetValue(id, out var now)
                || !validatedBands.TryGetValue(id, out var before)
                || (now.MinCc, now.MaxCc, now.IsActive) != (before.MinCc, before.MaxCc, before.IsActive))
                throw new MontoAnualConcurrencyException(i);
        }
    }

    private async Task<Dictionary<object, int>> ApplyAsync(
        short year,
        IReadOnlyList<SoatTariffChange> changes,
        Guid actorId,
        CancellationToken cancellationToken)
    {
        var classIds = changes.Select(c => c.VehicleTariffClassId).Distinct().ToList();
        var bandIds = changes.Select(c => c.SoatDisplacementBandId).Distinct().ToList();
        var current = await context.SoatRenewalTariffs
            .Where(t => t.TariffYear == year
                && classIds.Contains(t.VehicleTariffClassId)
                && bandIds.Contains(t.SoatDisplacementBandId))
            .ToDictionaryAsync(t => (t.VehicleTariffClassId, t.SoatDisplacementBandId), cancellationToken)
            .ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        var indices = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < changes.Count; i++)
        {
            var change = changes[i];
            var row = current.GetValueOrDefault((change.VehicleTariffClassId, change.SoatDisplacementBandId));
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
                row = new SoatRenewalTariff
                {
                    Id = Guid.CreateVersion7(),
                    TariffYear = year,
                    VehicleTariffClassId = change.VehicleTariffClassId,
                    SoatDisplacementBandId = change.SoatDisplacementBandId,
                    AmountCop = amount,
                    CreatedAt = now,
                    CreatedBy = actorId,
                };
                context.SoatRenewalTariffs.Add(row);
            }
            else
            {
                row.AmountCop = amount;
                row.UpdatedAt = now;
                row.UpdatedBy = actorId;
            }

            indices[row] = i;
        }

        return indices;
    }

    private async Task SaveBandAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new SoatBandConcurrencyException();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { ConstraintName: "uq_soat_displacement_bands_code" })
        {
            throw new SoatBandDuplicateException();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { ConstraintName: "ex_soat_displacement_bands_overlap" })
        {
            throw new SoatBandOverlapException();
        }
    }

    private static SoatBandItem ToItem(SoatDisplacementBand b, bool hasTariffs) =>
        new(b.Id, b.Code, b.Name, b.MinCc, b.MaxCc, b.IsActive, b.RowVersion, b.UpdatedAt ?? b.CreatedAt, hasTariffs);
}
