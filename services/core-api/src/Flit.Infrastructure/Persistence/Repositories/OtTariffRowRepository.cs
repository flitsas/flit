using Flit.Admin.Domain.Plataforma.OtTariff;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Filas vigentes, PATCH de TOTAL y lookup cotizable (HU #15294).
/// Lecturas con <c>AsNoTracking</c>. No consulta <c>admin.persona_natural_tariffs</c>.
/// </summary>
internal sealed class OtTariffRowRepository : IOtTariffRowRepository
{
    private readonly FlitDbContext _context;

    public OtTariffRowRepository(FlitDbContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public Task<bool> YearExistsAsync(short year, CancellationToken cancellationToken = default) =>
        _context.CompanyTariffYears.AsNoTracking().AnyAsync(x => x.Year == year, cancellationToken);

    public Task<bool> TransitOfficeExistsAsync(Guid transitOfficeId, CancellationToken cancellationToken = default) =>
        _context.TransitOffices.AsNoTracking().AnyAsync(x => x.Id == transitOfficeId, cancellationToken);

    public async Task<bool> GetChargesTaxOrSemaforizacionAsync(
        Guid transitOfficeId,
        short year,
        CancellationToken cancellationToken = default)
    {
        var flag = await _context.TransitOfficeYearSettings.AsNoTracking()
            .Where(x => x.TransitOfficeId == transitOfficeId && x.TariffYear == year)
            .Select(x => (bool?)x.ChargesTaxOrSemaforizacion)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return flag ?? false;
    }

    public async Task<IReadOnlyList<OtTariffRowItem>> ListCurrentRowsAsync(
        Guid transitOfficeId,
        short year,
        CancellationToken cancellationToken = default)
    {
        // B7: listado acotado por OT+año; no hay ToListAsync ilimitado.
        var rows = await (
                from row in _context.TransitOfficeTariffRows.AsNoTracking()
                join cls in _context.VehicleTariffClasses.AsNoTracking()
                    on row.VehicleTariffClassId equals cls.Id
                where row.TransitOfficeId == transitOfficeId
                    && row.TariffYear == year
                    && row.IsCurrent
                orderby row.TemplateProcedureCode, row.Variant, cls.Code
                select new { row, cls.Code })
            .Take(OtTariffTemplateCatalog.MaxCurrentRows)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows.Select(x => ToItem(x.row, x.Code)).ToList();
    }

    public async Task<OtTariffRowItem?> GetCurrentRowAsync(
        Guid transitOfficeId,
        short year,
        Guid rowId,
        CancellationToken cancellationToken = default)
    {
        var match = await (
                from row in _context.TransitOfficeTariffRows.AsNoTracking()
                join cls in _context.VehicleTariffClasses.AsNoTracking()
                    on row.VehicleTariffClassId equals cls.Id
                where row.Id == rowId
                    && row.TransitOfficeId == transitOfficeId
                    && row.TariffYear == year
                    && row.IsCurrent
                select new { row, cls.Code })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return match is null ? null : ToItem(match.row, match.Code);
    }

    public async Task<OtTariffRowItem> UpdateTotalAsync(
        Guid transitOfficeId,
        short year,
        Guid rowId,
        long totalCop,
        long rowVersion,
        Guid? actorId,
        CancellationToken cancellationToken = default)
    {
        var now = OtTariffLock.Now();
        await OtTariffLock.WriteAsync(
            _context,
            transitOfficeId,
            year,
            async () =>
            {
                var entity = await _context.TransitOfficeTariffRows
                    .FirstOrDefaultAsync(
                        x => x.Id == rowId
                            && x.TransitOfficeId == transitOfficeId
                            && x.TariffYear == year
                            && x.IsCurrent,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (entity is null)
                    throw new OtTariffRowNotFoundException();

                // Se perdió la respuesta de un intento anterior que sí se guardó.
                if (entity.UpdatedAt == now && entity.UpdatedBy == actorId)
                    return true;
                if (entity.RowVersion != rowVersion)
                    throw new OtTariffRowConcurrencyException();
                if (entity.TotalCop == totalCop)
                    return true;

                entity.TotalCop = totalCop;
                (entity.ConceptsSumCop, entity.ControlStatus) = OtTariffControl.Compute(
                    [
                        entity.OrganismRightsCop, entity.MinistryRightsCop, entity.RuntRightsCop, entity.CuplCop,
                        entity.LicenseOrPlateCop, entity.PlateSpeciesCop, entity.PlateIssueCop,
                        entity.ProvisionalPermitCop, entity.TaxiStickersCop, entity.OperationCardCop,
                    ],
                    totalCop);
                entity.Origin = OtTariffOrigins.AfterEdit(entity.Origin);
                entity.UpdatedAt = now;
                entity.UpdatedBy = actorId;
                await SaveAsync(cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken).ConfigureAwait(false);

        // row_version lo sube un trigger: sin releer, la respuesta llevaría la versión anterior.
        return await GetCurrentRowAsync(transitOfficeId, year, rowId, cancellationToken).ConfigureAwait(false)
            ?? throw new OtTariffRowNotFoundException();
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new OtTariffRowConcurrencyException();
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex) || IsForeignKeyViolation(ex))
        {
            throw TranslateWriteFailure(ex);
        }
    }

    public async Task<OtTariffQuoteMatch?> FindQuotableAsync(
        Guid transitOfficeId,
        short year,
        Guid procedureTypeId,
        Guid vehicleTariffClassId,
        CancellationToken cancellationToken = default)
    {
        if (!await YearExistsAsync(year, cancellationToken).ConfigureAwait(false))
            return null;

        var typeActive = await _context.ProcedureTypes.AsNoTracking()
            .AnyAsync(x => x.Id == procedureTypeId && x.IsActive, cancellationToken)
            .ConfigureAwait(false);
        if (!typeActive)
            return null;

        var row = await _context.TransitOfficeTariffRows.AsNoTracking()
            .Where(x =>
                x.TransitOfficeId == transitOfficeId
                && x.TariffYear == year
                && x.IsCurrent
                && x.ProcedureTypeId == procedureTypeId
                && x.VehicleTariffClassId == vehicleTariffClassId
                && x.Variant == string.Empty
                && x.TotalCop != null
                && x.TotalCop > 0)
            .OrderBy(x => x.TemplateProcedureCode)
            .Select(x => new OtTariffQuoteMatch
            {
                RowId = x.Id,
                ProcedureTypeId = procedureTypeId,
                VehicleTariffClassId = vehicleTariffClassId,
                TemplateProcedureCode = x.TemplateProcedureCode,
                TotalCop = x.TotalCop!.Value,
                ControlStatus = x.ControlStatus,
            })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return row;
    }

    private static OtTariffRowItem ToItem(TransitOfficeTariffRow row, string classCode) =>
        new()
        {
            Id = row.Id,
            TransitOfficeId = row.TransitOfficeId,
            Year = row.TariffYear,
            TemplateProcedureCode = row.TemplateProcedureCode,
            ProcedureName = row.ProcedureName,
            Variant = row.Variant,
            VehicleTariffClassId = row.VehicleTariffClassId,
            VehicleClassCode = classCode,
            DocumentName = row.DocumentName,
            FlitTypeRaw = row.FlitTypeRaw,
            ProcedureTypeId = row.ProcedureTypeId,
            OrganismRightsCop = row.OrganismRightsCop,
            MinistryRightsCop = row.MinistryRightsCop,
            RuntRightsCop = row.RuntRightsCop,
            CuplCop = row.CuplCop,
            LicenseOrPlateCop = row.LicenseOrPlateCop,
            PlateSpeciesCop = row.PlateSpeciesCop,
            PlateIssueCop = row.PlateIssueCop,
            ProvisionalPermitCop = row.ProvisionalPermitCop,
            TaxiStickersCop = row.TaxiStickersCop,
            OperationCardCop = row.OperationCardCop,
            TotalCop = row.TotalCop,
            ConceptsSumCop = row.ConceptsSumCop,
            ControlStatus = row.ControlStatus,
            SourcePage = row.SourcePage,
            Observation = row.Observation,
            RowVersion = row.RowVersion,
        };

    /// <summary>23505 unique / 23503 FK → error de dominio; no llega <see cref="PostgresException"/> al cliente.</summary>
    private static Exception TranslateWriteFailure(DbUpdateException ex) =>
        IsUniqueViolation(ex) ? new OtTariffRowDuplicateException() : new OtTariffRowReferenceException();

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private static bool IsForeignKeyViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation };
}
