using System.Linq.Expressions;
using Flit.Admin.Domain.Plataforma.OtTariff;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Cobros adicionales por organismo × año (HU #15316). Toda escritura toma el candado del tarifario:
/// un cobro cambia la huella de las vistas previas.
/// </summary>
internal sealed class OtAdditionalChargeRepository : IOtAdditionalChargeRepository
{
    private readonly FlitDbContext _context;

    public OtAdditionalChargeRepository(FlitDbContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public Task<bool> YearExistsAsync(short year, CancellationToken cancellationToken = default) =>
        _context.CompanyTariffYears.AsNoTracking().AnyAsync(x => x.Year == year, cancellationToken);

    public async Task<(string Name, string? Code)?> GetTransitOfficeAsync(
        Guid transitOfficeId, CancellationToken cancellationToken = default)
    {
        var office = await _context.TransitOffices.AsNoTracking()
            .Where(x => x.Id == transitOfficeId)
            .Select(x => new { x.Name, x.Code })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return office is null ? null : (office.Name, office.Code);
    }

    public Task<bool> ClassIsActiveAsync(Guid classId, CancellationToken cancellationToken = default) =>
        _context.VehicleTariffClasses.AsNoTracking().AnyAsync(x => x.Id == classId && x.IsActive, cancellationToken);

    public async Task<IReadOnlyList<OtAdditionalChargeItem>> ListCurrentAsync(
        Guid transitOfficeId, short year, CancellationToken cancellationToken = default) =>
        await LoadAsync(
                _context,
                x => x.TransitOfficeId == transitOfficeId && x.TariffYear == year && x.IsCurrent,
                cancellationToken)
            .ConfigureAwait(false);

    public async Task<OtAdditionalChargeItem> CreateAsync(
        Guid transitOfficeId,
        short year,
        OtAdditionalChargeDraft data,
        Guid actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);

        // El Id se fija antes: si se perdió la respuesta de un intento que sí se guardó, no se repite.
        var id = Guid.CreateVersion7();
        var now = OtTariffLock.Now();
        await OtTariffLock.WriteAsync(
            _context,
            transitOfficeId,
            year,
            async () =>
            {
                if (await _context.TransitOfficeAdditionalCharges.AnyAsync(x => x.Id == id, cancellationToken).ConfigureAwait(false))
                    return true;

                var current = await _context.TransitOfficeAdditionalCharges
                    .CountAsync(
                        x => x.TransitOfficeId == transitOfficeId && x.TariffYear == year && x.IsCurrent, cancellationToken)
                    .ConfigureAwait(false);
                if (current >= OtAdditionalChargeCatalog.MaxCharges)
                    throw new OtAdditionalChargeLimitException();

                var entity = NewEntity(data, transitOfficeId, year, actorId, now);
                entity.Id = id;
                entity.Origin = OtTariffOrigins.Manual;
                entity.IsCurrent = true;
                _context.TransitOfficeAdditionalCharges.Add(entity);
                await SaveAsync(cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken).ConfigureAwait(false);
        return await GetAsync(id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<OtAdditionalChargeItem> UpdateAsync(
        Guid transitOfficeId,
        short year,
        Guid chargeId,
        OtAdditionalChargeDraft data,
        long rowVersion,
        Guid actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);

        var now = OtTariffLock.Now();
        await OtTariffLock.WriteAsync(
            _context,
            transitOfficeId,
            year,
            async () =>
            {
                var entity = await FindAsync(transitOfficeId, year, chargeId, cancellationToken).ConfigureAwait(false);
                if (entity is not { IsCurrent: true })
                    throw new OtAdditionalChargeNotFoundException();
                if (entity.UpdatedAt == now && entity.UpdatedBy == actorId)
                    return true;
                if (entity.RowVersion != rowVersion)
                    throw new OtAdditionalChargeConcurrencyException();
                if (ToDraft(entity) == data)
                    return true;

                Apply(entity, data);
                entity.Origin = OtTariffOrigins.AfterEdit(entity.Origin);
                entity.UpdatedAt = now;
                entity.UpdatedBy = actorId;
                await SaveAsync(cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken).ConfigureAwait(false);
        return await GetAsync(chargeId, cancellationToken).ConfigureAwait(false);
    }

    public async Task RetireAsync(
        Guid transitOfficeId,
        short year,
        Guid chargeId,
        long rowVersion,
        Guid actorId,
        CancellationToken cancellationToken = default)
    {
        var now = OtTariffLock.Now();
        await OtTariffLock.WriteAsync(
            _context,
            transitOfficeId,
            year,
            async () =>
            {
                var entity = await FindAsync(transitOfficeId, year, chargeId, cancellationToken).ConfigureAwait(false);
                if (entity is { IsCurrent: false } && entity.RetiredAt == now && entity.RetiredBy == actorId)
                    return true;
                if (entity is not { IsCurrent: true })
                    throw new OtAdditionalChargeNotFoundException();
                if (entity.RowVersion != rowVersion)
                    throw new OtAdditionalChargeConcurrencyException();

                Retire(entity, now, actorId, importId: null);
                await SaveAsync(cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Cobros con el código de su clase, en un orden estable.</summary>
    internal static async Task<List<OtAdditionalChargeItem>> LoadAsync(
        FlitDbContext context,
        Expression<Func<TransitOfficeAdditionalCharge, bool>> filter,
        CancellationToken cancellationToken)
    {
        var items = await (
                from charge in context.TransitOfficeAdditionalCharges.AsNoTracking().Where(filter)
                join cls in context.VehicleTariffClasses.AsNoTracking()
                    on charge.VehicleTariffClassId equals (Guid?)cls.Id into classes
                from cls in classes.DefaultIfEmpty()
                orderby charge.ConceptNormalized, charge.ProceduresText, cls.Code, charge.Id
                select new { charge, Code = (string?)cls.Code })
            .Take(OtAdditionalChargeCatalog.MaxCharges)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return items.Select(x => new OtAdditionalChargeItem
        {
            Id = x.charge.Id,
            TransitOfficeId = x.charge.TransitOfficeId,
            Year = x.charge.TariffYear,
            Data = ToDraft(x.charge),
            VehicleClassCode = x.Code ?? OtAdditionalChargeCatalog.TodasLasClases,
            Origin = x.charge.Origin,
            UpdatedAt = OtTariffOrigins.EditedAt(x.charge.Origin, x.charge.UpdatedAt),
            RowVersion = x.charge.RowVersion,
        }).ToList();
    }

    internal static TransitOfficeAdditionalCharge NewEntity(
        OtAdditionalChargeDraft data, Guid transitOfficeId, short year, Guid? actorId, DateTimeOffset now)
    {
        var entity = new TransitOfficeAdditionalCharge
        {
            Id = Guid.CreateVersion7(),
            TariffYear = year,
            TransitOfficeId = transitOfficeId,
            CreatedAt = now,
            CreatedBy = actorId,
        };
        Apply(entity, data);
        return entity;
    }

    internal static void Retire(TransitOfficeAdditionalCharge entity, DateTimeOffset now, Guid? actorId, Guid? importId)
    {
        entity.IsCurrent = false;
        entity.RetiredAt = now;
        entity.RetiredBy = actorId;
        entity.RetiredByImportId = importId;
        entity.UpdatedAt = now;
        entity.UpdatedBy = actorId;
    }

    private static void Apply(TransitOfficeAdditionalCharge entity, OtAdditionalChargeDraft data)
    {
        entity.Concept = data.Concept;
        entity.ConceptNormalized = data.Key.ConceptNormalized;
        entity.Applies = data.Applies;
        entity.ProceduresText = data.ProceduresText;
        entity.VehicleTariffClassId = data.VehicleTariffClassId;
        entity.ValueType = data.ValueType;
        entity.AmountCop = data.AmountCop;
        entity.Rate = data.Rate;
        entity.Observation = data.Observation;
    }

    private static OtAdditionalChargeDraft ToDraft(TransitOfficeAdditionalCharge entity) =>
        new()
        {
            Concept = entity.Concept,
            Applies = entity.Applies,
            ProceduresText = entity.ProceduresText,
            VehicleTariffClassId = entity.VehicleTariffClassId,
            ValueType = entity.ValueType,
            AmountCop = entity.AmountCop,
            Rate = entity.Rate,
            Observation = entity.Observation,
        };

    private Task<TransitOfficeAdditionalCharge?> FindAsync(
        Guid transitOfficeId, short year, Guid chargeId, CancellationToken cancellationToken) =>
        _context.TransitOfficeAdditionalCharges.FirstOrDefaultAsync(
            x => x.Id == chargeId && x.TransitOfficeId == transitOfficeId && x.TariffYear == year, cancellationToken);

    /// <summary>Relee tras guardar: <c>row_version</c> lo sube un trigger.</summary>
    private async Task<OtAdditionalChargeItem> GetAsync(Guid id, CancellationToken cancellationToken) =>
        (await LoadAsync(_context, x => x.Id == id, cancellationToken).ConfigureAwait(false)).Single();

    /// <summary>23505 unique / 23503 FK → error de dominio; no llega <see cref="PostgresException"/> al cliente.</summary>
    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new OtAdditionalChargeConcurrencyException();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new OtAdditionalChargeDuplicateException();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            throw new OtAdditionalChargeReferenceException();
        }
    }
}
