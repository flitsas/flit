using Flit.Admin.Domain.Plataforma.VehicleTariff;
using Flit.Infrastructure.Persistence.Entities.Catalogs;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Persistencia del catálogo canónico y mapas (HU #15289). Lecturas con <c>AsNoTracking</c>.
/// No consulta <c>admin.persona_natural_tariffs</c> ni <c>tramites.vehicle_classification_fur</c>.
/// </summary>
internal sealed class VehicleTariffCatalogRepository : IVehicleTariffCatalogRepository
{
    private readonly FlitDbContext _context;

    public VehicleTariffCatalogRepository(FlitDbContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public async Task<IReadOnlyList<VehicleTariffClassItem>> ListClassesAsync(CancellationToken cancellationToken = default) =>
        await _context.VehicleTariffClasses.AsNoTracking()
            .OrderBy(x => x.Code)
            .Select(x => new VehicleTariffClassItem
            {
                Id = x.Id,
                Code = x.Code,
                Name = x.Name,
                IsActive = x.IsActive,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<VehicleTariffClassItem?> GetClassByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        await _context.VehicleTariffClasses.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new VehicleTariffClassItem
            {
                Id = x.Id,
                Code = x.Code,
                Name = x.Name,
                IsActive = x.IsActive,
            })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

    public Task<bool> ClassCodeExistsAsync(string code, CancellationToken cancellationToken = default) =>
        _context.VehicleTariffClasses.AsNoTracking().AnyAsync(x => x.Code == code, cancellationToken);

    public async Task<VehicleTariffClassItem> CreateClassAsync(
        string code,
        string name,
        bool isActive,
        Guid? createdBy,
        CancellationToken cancellationToken = default)
    {
        var entity = new VehicleTariffClass
        {
            Id = Guid.CreateVersion7(),
            Code = code,
            Name = name,
            IsActive = isActive,
            ExternalRefs = "{}",
            CreatedAt = DateTimeOffset.UtcNow,
            CreatedBy = createdBy,
        };
        _context.VehicleTariffClasses.Add(entity);
        try
        {
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex) || IsForeignKeyViolation(ex))
        {
            _context.Entry(entity).State = EntityState.Detached;
            throw TranslateWriteFailure(ex);
        }

        return new VehicleTariffClassItem
        {
            Id = entity.Id,
            Code = entity.Code,
            Name = entity.Name,
            IsActive = entity.IsActive,
        };
    }

    public async Task<VehicleTariffClassItem?> UpdateClassAsync(
        Guid id,
        string? name,
        bool? isActive,
        Guid? updatedBy,
        CancellationToken cancellationToken = default)
    {
        var entity = await _context.VehicleTariffClasses
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            .ConfigureAwait(false);
        if (entity is null)
            return null;

        if (name is not null)
            entity.Name = name;
        if (isActive is { } active)
            entity.IsActive = active;
        entity.UpdatedAt = DateTimeOffset.UtcNow;
        entity.UpdatedBy = updatedBy;
        await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new VehicleTariffClassItem
        {
            Id = entity.Id,
            Code = entity.Code,
            Name = entity.Name,
            IsActive = entity.IsActive,
        };
    }

    public async Task<IReadOnlyList<RuntVehicleClassMapItem>> ListRuntMapsAsync(CancellationToken cancellationToken = default) =>
        await (
            from map in _context.RuntVehicleClassMaps.AsNoTracking()
            join cls in _context.VehicleTariffClasses.AsNoTracking() on map.VehicleTariffClassId equals cls.Id
            orderby map.RuntClassNormalized
            select new RuntVehicleClassMapItem
            {
                Id = map.Id,
                RuntClassNormalized = map.RuntClassNormalized,
                VehicleTariffClassId = map.VehicleTariffClassId,
                VehicleTariffClassCode = cls.Code,
                IsActive = map.IsActive,
            }).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<RuntVehicleClassMapItem>> UpsertRuntMapsAsync(
        IReadOnlyList<RuntVehicleClassMapUpsert> maps,
        Guid? actorId,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var labels = maps.Select(m => m.RuntClass).ToList();
        var stored = await _context.RuntVehicleClassMaps
            .Where(x => labels.Contains(x.RuntClassNormalized))
            .ToDictionaryAsync(x => x.RuntClassNormalized, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);
        foreach (var item in maps)
        {
            if (!stored.TryGetValue(item.RuntClass, out var existing))
            {
                _context.RuntVehicleClassMaps.Add(new RuntVehicleClassMap
                {
                    Id = Guid.CreateVersion7(),
                    RuntClassNormalized = item.RuntClass,
                    VehicleTariffClassId = item.VehicleTariffClassId ?? throw new VehicleTariffMapNotFoundException(),
                    IsActive = item.IsActive,
                    ExternalRefs = "{}",
                    CreatedAt = now,
                    CreatedBy = actorId,
                });
            }
            else
            {
                if (item.VehicleTariffClassId is { } classId)
                    existing.VehicleTariffClassId = classId;
                existing.IsActive = item.IsActive;
                existing.UpdatedAt = now;
                existing.UpdatedBy = actorId;
            }
        }

        try
        {
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex) || IsForeignKeyViolation(ex))
        {
            throw TranslateWriteFailure(ex);
        }

        return await ListRuntMapsAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<bool> TransitOfficeExistsAsync(Guid transitOfficeId, CancellationToken cancellationToken = default) =>
        _context.TransitOffices.AsNoTracking().AnyAsync(x => x.Id == transitOfficeId, cancellationToken);

    public async Task<IReadOnlyList<TransitOfficeVehicleClassMapItem>> ListOfficeMapsAsync(
        Guid transitOfficeId,
        CancellationToken cancellationToken = default) =>
        await (
            from map in _context.TransitOfficeVehicleClassMaps.AsNoTracking()
            join cls in _context.VehicleTariffClasses.AsNoTracking() on map.VehicleTariffClassId equals cls.Id
            where map.TransitOfficeId == transitOfficeId
            orderby map.OtClassNormalized
            select new TransitOfficeVehicleClassMapItem
            {
                Id = map.Id,
                TransitOfficeId = map.TransitOfficeId,
                OtClassNormalized = map.OtClassNormalized,
                VehicleTariffClassId = map.VehicleTariffClassId,
                VehicleTariffClassCode = cls.Code,
                IsActive = map.IsActive,
            }).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<TransitOfficeVehicleClassMapItem>> UpsertOfficeMapsAsync(
        Guid transitOfficeId,
        IReadOnlyList<TransitOfficeVehicleClassMapUpsert> maps,
        Guid? actorId,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var labels = maps.Select(m => m.OtClass).ToList();
        var stored = await _context.TransitOfficeVehicleClassMaps
            .Where(x => x.TransitOfficeId == transitOfficeId && labels.Contains(x.OtClassNormalized))
            .ToDictionaryAsync(x => x.OtClassNormalized, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);
        foreach (var item in maps)
        {
            if (!stored.TryGetValue(item.OtClass, out var existing))
            {
                _context.TransitOfficeVehicleClassMaps.Add(new TransitOfficeVehicleClassMap
                {
                    Id = Guid.CreateVersion7(),
                    TransitOfficeId = transitOfficeId,
                    OtClassNormalized = item.OtClass,
                    VehicleTariffClassId = item.VehicleTariffClassId ?? throw new VehicleTariffMapNotFoundException(),
                    IsActive = item.IsActive,
                    ExternalRefs = "{}",
                    CreatedAt = now,
                    CreatedBy = actorId,
                });
            }
            else
            {
                if (item.VehicleTariffClassId is { } classId)
                    existing.VehicleTariffClassId = classId;
                existing.IsActive = item.IsActive;
                existing.UpdatedAt = now;
                existing.UpdatedBy = actorId;
            }
        }

        try
        {
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex) || IsForeignKeyViolation(ex))
        {
            throw TranslateWriteFailure(ex);
        }

        return await ListOfficeMapsAsync(transitOfficeId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>23505 unique / 23503 FK → error de dominio; no llega <see cref="PostgresException"/> al cliente.</summary>
    private static Exception TranslateWriteFailure(DbUpdateException ex) =>
        IsUniqueViolation(ex) ? new VehicleTariffDuplicateException() : new VehicleTariffReferenceException();

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private static bool IsForeignKeyViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation };
}
