using Flit.Admin.Domain.Plataforma.CompanyTariff;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Persistencia de cabecera de año y flag impuesto/semaforización (HU #15292).
/// Lecturas con <c>AsNoTracking</c>. No consulta <c>admin.persona_natural_tariffs</c>
/// ni escribe <c>admin.transit_office_tariff_rows</c>.
/// </summary>
internal sealed class CompanyTariffYearRepository : ICompanyTariffYearRepository
{
    private readonly FlitDbContext _context;

    public CompanyTariffYearRepository(FlitDbContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public async Task<IReadOnlyList<CompanyTariffYearItem>> ListYearsAsync(CancellationToken cancellationToken = default) =>
        await _context.CompanyTariffYears.AsNoTracking()
            .OrderBy(x => x.Year)
            .Select(x => new CompanyTariffYearItem
            {
                Id = x.Id,
                Year = x.Year,
                CreatedAt = x.CreatedAt,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public Task<bool> YearExistsAsync(short year, CancellationToken cancellationToken = default) =>
        _context.CompanyTariffYears.AsNoTracking().AnyAsync(x => x.Year == year, cancellationToken);

    public async Task<CompanyTariffYearItem> CreateYearAsync(
        short year,
        Guid? createdBy,
        CancellationToken cancellationToken = default)
    {
        var entity = new CompanyTariffYear
        {
            Id = Guid.CreateVersion7(),
            Year = year,
            CreatedAt = DateTimeOffset.UtcNow,
            CreatedBy = createdBy,
        };
        _context.CompanyTariffYears.Add(entity);
        try
        {
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex) || IsForeignKeyViolation(ex))
        {
            _context.Entry(entity).State = EntityState.Detached;
            throw TranslateWriteFailure(ex);
        }

        return new CompanyTariffYearItem
        {
            Id = entity.Id,
            Year = entity.Year,
            CreatedAt = entity.CreatedAt,
        };
    }

    public Task<bool> TransitOfficeExistsAsync(Guid transitOfficeId, CancellationToken cancellationToken = default) =>
        _context.TransitOffices.AsNoTracking().AnyAsync(x => x.Id == transitOfficeId, cancellationToken);

    public async Task<TransitOfficeYearSettingsItem> UpsertYearSettingsAsync(
        Guid transitOfficeId,
        short year,
        bool chargesTaxOrSemaforizacion,
        Guid? actorId,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var saved = await OtTariffLock.WriteAsync(
            _context,
            transitOfficeId,
            year,
            async () =>
            {
                var existing = await _context.TransitOfficeYearSettings
                    .FirstOrDefaultAsync(
                        x => x.TariffYear == year && x.TransitOfficeId == transitOfficeId,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (existing is null)
                {
                    existing = new TransitOfficeYearSettings
                    {
                        Id = Guid.CreateVersion7(),
                        TariffYear = year,
                        TransitOfficeId = transitOfficeId,
                        ChargesTaxOrSemaforizacion = chargesTaxOrSemaforizacion,
                        CreatedAt = now,
                        CreatedBy = actorId,
                    };
                    _context.TransitOfficeYearSettings.Add(existing);
                }
                else
                {
                    existing.ChargesTaxOrSemaforizacion = chargesTaxOrSemaforizacion;
                    existing.UpdatedAt = now;
                    existing.UpdatedBy = actorId;
                }

                try
                {
                    await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (DbUpdateConcurrencyException)
                {
                    throw new CompanyTariffYearConcurrencyException();
                }
                catch (DbUpdateException ex) when (IsUniqueViolation(ex) || IsForeignKeyViolation(ex))
                {
                    throw TranslateWriteFailure(ex);
                }

                return existing;
            },
            cancellationToken).ConfigureAwait(false);

        return new TransitOfficeYearSettingsItem
        {
            Id = saved.Id,
            TransitOfficeId = saved.TransitOfficeId,
            Year = saved.TariffYear,
            ChargesTaxOrSemaforizacion = saved.ChargesTaxOrSemaforizacion,
        };
    }

    /// <summary>23505 unique / 23503 FK → error de dominio; no llega <see cref="PostgresException"/> al cliente.</summary>
    private static Exception TranslateWriteFailure(DbUpdateException ex) =>
        IsUniqueViolation(ex) ? new CompanyTariffYearDuplicateException() : new CompanyTariffYearReferenceException();

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private static bool IsForeignKeyViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation };
}
