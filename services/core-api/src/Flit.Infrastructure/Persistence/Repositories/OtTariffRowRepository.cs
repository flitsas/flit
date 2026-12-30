using System.Linq.Expressions;
using Flit.Admin.Domain.Plataforma.OtTariff;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Filas vigentes, sus escrituras a mano y lookup cotizable (HU #15294 y #15317). Toda escritura toma el
/// candado del tarifario. Lecturas con <c>AsNoTracking</c>. No consulta <c>admin.persona_natural_tariffs</c>.
/// </summary>
internal sealed class OtTariffRowRepository : IOtTariffRowRepository
{
    private const string TypeClassIndex = "uq_transit_office_tariff_rows_type_class_current";
    private const string GrainIndex = "uq_transit_office_tariff_rows_grain_current";

    private readonly FlitDbContext _context;

    public OtTariffRowRepository(FlitDbContext context)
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

    public async Task<OtTariffRowOptions> GetOptionsAsync(CancellationToken cancellationToken = default) =>
        new(
            await _context.OtTariffProcedureCodes.AsNoTracking()
                .Where(x => x.IsActive)
                .OrderBy(x => x.Name)
                .Select(x => new OtTariffOption(x.Id, x.Code, x.Name))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false),
            await _context.VehicleTariffClasses.AsNoTracking()
                .Where(x => x.IsActive)
                .OrderBy(x => x.Name)
                .Select(x => new OtTariffOption(x.Id, x.Code, x.Name))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false),
            await _context.ProcedureTypes.AsNoTracking()
                .Where(x => x.IsActive)
                .OrderBy(x => x.Name)
                .Select(x => new OtTariffOption(x.Id, x.Code, x.Name))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false));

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
        CancellationToken cancellationToken = default) =>
        await LoadAsync(
                x => x.TransitOfficeId == transitOfficeId && x.TariffYear == year && x.IsCurrent, cancellationToken)
            .ConfigureAwait(false);

    public async Task<OtTariffRowItem?> GetCurrentRowAsync(
        Guid transitOfficeId,
        short year,
        Guid rowId,
        CancellationToken cancellationToken = default) =>
        (await LoadAsync(
                x => x.Id == rowId && x.TransitOfficeId == transitOfficeId && x.TariffYear == year && x.IsCurrent,
                cancellationToken)
            .ConfigureAwait(false)).SingleOrDefault();

    public Task<OtTariffRowItem> UpdateTotalAsync(
        Guid transitOfficeId,
        short year,
        Guid rowId,
        long totalCop,
        long rowVersion,
        Guid actorId,
        CancellationToken cancellationToken = default) =>
        EditAsync(
            transitOfficeId,
            year,
            rowId,
            rowVersion,
            actorId,
            entity =>
            {
                if (entity.TotalCop == totalCop)
                    return false;

                entity.TotalCop = totalCop;
                (entity.ConceptsSumCop, entity.ControlStatus) = OtTariffControl.Compute(
                    OtTariffRowMapping.ToDraft(entity).Parsed.Concepts(), totalCop);
                return true;
            },
            cancellationToken);

    public Task<OtTariffRowItem> UpdateAsync(
        Guid transitOfficeId,
        short year,
        Guid rowId,
        OtTariffRowDraft data,
        long rowVersion,
        Guid actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        return EditAsync(
            transitOfficeId,
            year,
            rowId,
            rowVersion,
            actorId,
            entity =>
            {
                if (OtTariffImportComparison.SameRow(OtTariffRowMapping.ToDraft(entity), data))
                    return false;

                OtTariffRowMapping.Apply(entity, data);
                return true;
            },
            cancellationToken);
    }

    public async Task<OtTariffRowItem> CreateAsync(
        Guid transitOfficeId,
        short year,
        OtTariffRowDraft data,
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
                if (await _context.TransitOfficeTariffRows.AnyAsync(x => x.Id == id, cancellationToken).ConfigureAwait(false))
                    return true;

                var current = await _context.TransitOfficeTariffRows
                    .CountAsync(
                        x => x.TransitOfficeId == transitOfficeId && x.TariffYear == year && x.IsCurrent, cancellationToken)
                    .ConfigureAwait(false);
                if (current >= OtTariffTemplateCatalog.MaxCurrentRows)
                    throw new OtTariffRowLimitException();

                var entity = OtTariffRowMapping.NewEntity(data, transitOfficeId, year, actorId, now);
                entity.Id = id;
                entity.Origin = OtTariffOrigins.Manual;
                entity.IsCurrent = true;
                _context.TransitOfficeTariffRows.Add(entity);
                await SaveAsync(cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken).ConfigureAwait(false);
        return await GetAsync(id, cancellationToken).ConfigureAwait(false);
    }

    public async Task RetireAsync(
        Guid transitOfficeId,
        short year,
        Guid rowId,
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
                var entity = await FindAsync(transitOfficeId, year, rowId, cancellationToken).ConfigureAwait(false);
                if (entity is { IsCurrent: false } && entity.RetiredAt == now && entity.RetiredBy == actorId)
                    return true;
                if (entity is not { IsCurrent: true })
                    throw new OtTariffRowNotFoundException();
                if (entity.RowVersion != rowVersion)
                    throw new OtTariffRowConcurrencyException();

                OtTariffRowMapping.Retire(entity, now, actorId, importId: null);
                await SaveAsync(cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary><paramref name="change"/> modifica la fila y dice si cambió algo; si no, no se escribe.</summary>
    private async Task<OtTariffRowItem> EditAsync(
        Guid transitOfficeId,
        short year,
        Guid rowId,
        long rowVersion,
        Guid actorId,
        Func<TransitOfficeTariffRow, bool> change,
        CancellationToken cancellationToken)
    {
        var now = OtTariffLock.Now();
        await OtTariffLock.WriteAsync(
            _context,
            transitOfficeId,
            year,
            async () =>
            {
                var entity = await FindAsync(transitOfficeId, year, rowId, cancellationToken).ConfigureAwait(false);
                if (entity is not { IsCurrent: true })
                    throw new OtTariffRowNotFoundException();

                // Se perdió la respuesta de un intento anterior que sí se guardó.
                if (entity.UpdatedAt == now && entity.UpdatedBy == actorId)
                    return true;
                if (entity.RowVersion != rowVersion)
                    throw new OtTariffRowConcurrencyException();
                if (!change(entity))
                    return true;

                entity.Origin = OtTariffOrigins.AfterEdit(entity.Origin);
                entity.UpdatedAt = now;
                entity.UpdatedBy = actorId;
                await SaveAsync(cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken).ConfigureAwait(false);
        return await GetAsync(rowId, cancellationToken).ConfigureAwait(false);
    }

    private Task<TransitOfficeTariffRow?> FindAsync(
        Guid transitOfficeId, short year, Guid rowId, CancellationToken cancellationToken) =>
        _context.TransitOfficeTariffRows.FirstOrDefaultAsync(
            x => x.Id == rowId && x.TransitOfficeId == transitOfficeId && x.TariffYear == year, cancellationToken);

    /// <summary>Relee tras guardar: <c>row_version</c> lo sube un trigger.</summary>
    private async Task<OtTariffRowItem> GetAsync(Guid id, CancellationToken cancellationToken) =>
        (await LoadAsync(x => x.Id == id, cancellationToken).ConfigureAwait(false)).Single();

    /// <summary>Filas con su clase y el estado de su tipo FLIT. B7: siempre acotado.</summary>
    private async Task<List<OtTariffRowItem>> LoadAsync(
        Expression<Func<TransitOfficeTariffRow, bool>> filter, CancellationToken cancellationToken)
    {
        var rows = await (
                from row in _context.TransitOfficeTariffRows.AsNoTracking().Where(filter)
                join cls in _context.VehicleTariffClasses.AsNoTracking()
                    on row.VehicleTariffClassId equals cls.Id
                orderby row.TemplateProcedureCode, row.Variant, cls.Code
                select new
                {
                    row,
                    cls.Code,
                    TypeIsActive = _context.ProcedureTypes.Any(t => t.Id == row.ProcedureTypeId && t.IsActive),
                    Recognized = row.FlitTypeRaw == OtTariffTemplateCatalog.SinTipoActivo
                        || row.FlitTypeRaw == OtTariffTemplateCatalog.Variante
                        || _context.ProcedureTypes.Any(t => t.Code == row.FlitTypeRaw && t.IsActive),
                })
            .Take(OtTariffTemplateCatalog.MaxCurrentRows)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows.Select(x => ToItem(x.row, x.Code, x.TypeIsActive, x.Recognized)).ToList();
    }

    /// <summary>
    /// Error de escritura → error de dominio; no llega <see cref="PostgresException"/> al cliente. Un choque
    /// que no es de la fila (se borró el año o el organismo) se informa como concurrencia: recargar lo aclara.
    /// </summary>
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
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation
        } cause)
        {
            throw cause.ConstraintName switch
            {
                GrainIndex => new OtTariffRowDuplicateException(),
                TypeClassIndex => new OtTariffRowTypeDuplicateException(),
                _ => new OtTariffRowConcurrencyException(),
            };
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

    private static OtTariffRowItem ToItem(
        TransitOfficeTariffRow row, string classCode, bool typeIsActive, bool flitTypeRecognized) =>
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
            Origin = row.Origin,
            ProcedureTypeIsActive = typeIsActive,
            FlitTypeRecognized = flitTypeRecognized,
            UpdatedAt = OtTariffOrigins.EditedAt(row.Origin, row.UpdatedAt),
            RowVersion = row.RowVersion,
        };
}
