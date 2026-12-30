using System.Text.Json;
using Flit.Admin.Domain.Plataforma.OtTariff;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>
/// Persistencia de importación de plantilla OT (HU #15293).
/// Lecturas con <c>AsNoTracking</c>. No consulta <c>admin.persona_natural_tariffs</c>.
/// </summary>
internal sealed class OtTariffImportRepository : IOtTariffImportRepository
{
    private const string Preview = "preview";

    private static readonly JsonSerializerOptions NoticesJson = new(JsonSerializerDefaults.Web);

    private readonly FlitDbContext _context;

    public OtTariffImportRepository(FlitDbContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public Task<bool> YearExistsAsync(short year, CancellationToken cancellationToken = default) =>
        _context.CompanyTariffYears.AsNoTracking().AnyAsync(x => x.Year == year, cancellationToken);

    public async Task<(bool Exists, string? Code)> GetTransitOfficeAsync(
        Guid transitOfficeId,
        CancellationToken cancellationToken = default)
    {
        var office = await _context.TransitOffices.AsNoTracking()
            .Where(x => x.Id == transitOfficeId)
            .Select(x => new { x.Code })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return office is null ? (false, null) : (true, office.Code);
    }

    public async Task<IReadOnlyDictionary<string, Guid>> GetClassIdsByCodeAsync(
        CancellationToken cancellationToken = default) =>
        await _context.VehicleTariffClasses.AsNoTracking()
            .Where(x => x.IsActive)
            .ToDictionaryAsync(x => x.Code, x => x.Id, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyDictionary<string, string>> GetTemplateProcedureNamesAsync(
        CancellationToken cancellationToken = default) =>
        await _context.OtTariffProcedureCodes.AsNoTracking()
            .Where(x => x.IsActive)
            .ToDictionaryAsync(x => x.Code, x => x.Name, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyDictionary<string, Guid>> GetActiveProcedureTypeIdsByCodeAsync(
        CancellationToken cancellationToken = default) =>
        await _context.ProcedureTypes.AsNoTracking()
            .Where(x => x.IsActive)
            .ToDictionaryAsync(x => x.Code, x => x.Id, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);

    public async Task SaveRejectedAsync(
        Guid transitOfficeId,
        short year,
        string filename,
        string title,
        string officeCode,
        string sourceFormat,
        Guid? actorId,
        CancellationToken cancellationToken = default)
    {
        var id = Guid.CreateVersion7();
        await OtTariffLock.WriteAsync(
            _context,
            transitOfficeId,
            year,
            async () =>
            {
                if (await ExistsAsync(id, cancellationToken).ConfigureAwait(false))
                    return true;

                _context.TransitOfficeTariffImports.Add(new TransitOfficeTariffImport
                {
                    Id = id,
                    TariffYear = year,
                    TransitOfficeId = transitOfficeId,
                    SourceFilename = filename,
                    SourceTitle = title,
                    SourceOfficeCode = officeCode,
                    SourceFormat = sourceFormat,
                    Status = "rejected",
                    CreatedAt = DateTimeOffset.UtcNow,
                    CreatedBy = actorId,
                });
                await SaveAsync(cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<OtTariffImportDetailItem> SavePreviewAsync(
        Guid transitOfficeId,
        short year,
        OtTariffPreviewDraft draft,
        Guid? actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);

        // El Id se fija antes: si se perdió la respuesta de un intento que sí se guardó, no se repite.
        var id = Guid.CreateVersion7();
        await OtTariffLock.WriteAsync(
            _context,
            transitOfficeId,
            year,
            async () =>
            {
                if (await ExistsAsync(id, cancellationToken).ConfigureAwait(false))
                    return true;

                var now = DateTimeOffset.UtcNow;
                var import = await BuildPreviewAsync(id, transitOfficeId, year, draft, cancellationToken).ConfigureAwait(false);
                import.CreatedAt = now;
                import.CreatedBy = actorId;
                _context.TransitOfficeTariffImports.Add(import);
                _context.TransitOfficeTariffRows.AddRange(
                    draft.Rows.Select(r =>
                    {
                        var row = OtTariffRowMapping.NewEntity(r, transitOfficeId, year, actorId, now);
                        row.ImportId = id;
                        return row;
                    }));
                _context.TransitOfficeAdditionalCharges.AddRange(draft.Charges.Select(c =>
                {
                    var charge = OtAdditionalChargeRepository.NewEntity(c, transitOfficeId, year, actorId, now);
                    charge.ImportId = id;
                    return charge;
                }));
                await SaveAsync(cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken).ConfigureAwait(false);

        // Lo mismo que devolverá la consulta del lote.
        return (await GetImportDetailAsync(transitOfficeId, year, id, cancellationToken).ConfigureAwait(false))!;
    }

    public async Task<OtTariffImportDetailItem?> GetImportDetailAsync(
        Guid transitOfficeId,
        short year,
        Guid importId,
        CancellationToken cancellationToken = default)
    {
        var entity = await FindImportAsync(transitOfficeId, year, importId, cancellationToken).ConfigureAwait(false);
        if (entity is null)
            return null;

        var charges = entity.AdditionalChargeCount is null
            ? null
            : await OtAdditionalChargeRepository
                .LoadAsync(_context, x => x.ImportId == importId, cancellationToken)
                .ConfigureAwait(false);
        var stale = entity.Status == Preview
            && IsStale(entity, await CurrentFingerprintAsync(entity, cancellationToken).ConfigureAwait(false));
        return new OtTariffImportDetailItem(
            ToItem(entity, stale),
            JsonSerializer.Deserialize<OtTariffPreviewNotices>(entity.PreviewNotices, NoticesJson) ?? new(),
            charges);
    }

    public Task<OtTariffImportItem> ConfirmAsync(
        Guid transitOfficeId,
        short year,
        Guid importId,
        Guid? actorId,
        CancellationToken cancellationToken = default) =>
        OtTariffLock.WriteAsync(
            _context,
            transitOfficeId,
            year,
            async () =>
            {
                var import = await _context.TransitOfficeTariffImports
                    .FirstOrDefaultAsync(
                        x => x.Id == importId && x.TransitOfficeId == transitOfficeId && x.TariffYear == year,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (import is null)
                    throw new OtTariffImportReferenceException();
                if (import.Status == "confirmed")
                {
                    return await WasSupersededAsync(import, cancellationToken).ConfigureAwait(false)
                        ? throw new OtTariffImportSupersededException()
                        : ToItem(import);
                }

                if (import.Status != Preview)
                    throw new OtTariffImportNotPendingException();

                await PublishAsync(import, actorId, cancellationToken).ConfigureAwait(false);
                return ToItem(import);
            },
            cancellationToken);

    /// <summary>
    /// Retira lo vigente y publica el lote. Son dos guardados: los índices únicos de lo vigente no admiten
    /// la fila nueva mientras la anterior siga puesta.
    /// </summary>
    private async Task PublishAsync(TransitOfficeTariffImport import, Guid? actorId, CancellationToken cancellationToken)
    {
        var newRows = await _context.TransitOfficeTariffRows
            .Where(x => x.ImportId == import.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (newRows.Count == 0)
            throw new OtTariffImportEmptyException();
        if (IsStale(import, await CurrentFingerprintAsync(import, cancellationToken).ConfigureAwait(false)))
            throw new OtTariffImportStaleException();

        var now = DateTimeOffset.UtcNow;
        var oldRows = await _context.TransitOfficeTariffRows
            .Where(x => x.TransitOfficeId == import.TransitOfficeId && x.TariffYear == import.TariffYear && x.IsCurrent)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        oldRows.ForEach(x => OtTariffRowMapping.Retire(x, now, actorId, import.Id));
        var newCharges = await ReplaceChargesAsync(import, actorId, now, cancellationToken).ConfigureAwait(false);
        await SaveAsync(cancellationToken).ConfigureAwait(false);

        foreach (var row in newRows)
        {
            row.IsCurrent = true;
            row.UpdatedAt = now;
            row.UpdatedBy = actorId;
        }

        foreach (var charge in newCharges)
        {
            charge.IsCurrent = true;
            charge.UpdatedAt = now;
            charge.UpdatedBy = actorId;
        }

        await ApplyTaxFlagAsync(import, actorId, now, cancellationToken).ConfigureAwait(false);
        MarkConfirmed(import, newRows, oldRows, actorId, now);
        await SaveAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Retira los cobros vigentes y devuelve los del lote, aún sin publicar. Sin hoja de cobros, o con la hoja
    /// vacía, los vigentes no se tocan (§3.6).
    /// </summary>
    private async Task<List<TransitOfficeAdditionalCharge>> ReplaceChargesAsync(
        TransitOfficeTariffImport import, Guid? actorId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (import.AdditionalChargeCount is null or 0)
            return [];

        var newCharges = await _context.TransitOfficeAdditionalCharges
            .Where(x => x.ImportId == import.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var oldCharges = await _context.TransitOfficeAdditionalCharges
            .Where(x => x.TransitOfficeId == import.TransitOfficeId && x.TariffYear == import.TariffYear && x.IsCurrent)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        oldCharges.ForEach(x => OtAdditionalChargeRepository.Retire(x, now, actorId, import.Id));
        return newCharges;
    }

    private static void MarkConfirmed(
        TransitOfficeTariffImport import,
        List<TransitOfficeTariffRow> newRows,
        List<TransitOfficeTariffRow> oldRows,
        Guid? actorId,
        DateTimeOffset now)
    {
        var current = oldRows.Select(Grain).ToHashSet();
        var updated = newRows.Count(r => current.Contains(Grain(r)));
        import.Status = "confirmed";
        import.InsertedCount = newRows.Count - updated;
        import.UpdatedCount = updated;
        import.RetiredCount = oldRows.Count - updated;
        import.RowCount = newRows.Count;
        import.ConfirmedAt = now;
        import.ConfirmedBy = actorId;
        import.UpdatedAt = now;
        import.UpdatedBy = actorId;
    }

    /// <summary>SI o NO actualizan la marca; POR_CONFIRMAR, o un archivo sin ella, la conservan (AC4).</summary>
    private async Task ApplyTaxFlagAsync(
        TransitOfficeTariffImport import, Guid? actorId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (ToBool(import.FileTaxFlag) is not { } chargesTax)
            return;

        var settings = await _context.TransitOfficeYearSettings
            .FirstOrDefaultAsync(
                x => x.TransitOfficeId == import.TransitOfficeId && x.TariffYear == import.TariffYear, cancellationToken)
            .ConfigureAwait(false);
        if ((settings?.ChargesTaxOrSemaforizacion ?? false) == chargesTax)
            return;

        if (settings is null)
        {
            _context.TransitOfficeYearSettings.Add(new TransitOfficeYearSettings
            {
                Id = Guid.CreateVersion7(),
                TariffYear = import.TariffYear,
                TransitOfficeId = import.TransitOfficeId,
                ChargesTaxOrSemaforizacion = chargesTax,
                CreatedAt = now,
                CreatedBy = actorId,
            });
            return;
        }

        settings.ChargesTaxOrSemaforizacion = chargesTax;
        settings.UpdatedAt = now;
        settings.UpdatedBy = actorId;
    }

    public async Task<IReadOnlyList<OtTariffImportItem>> ListImportsAsync(
        Guid transitOfficeId,
        short year,
        CancellationToken cancellationToken = default)
    {
        // B7: historial acotado por OT+año; no hay ToListAsync ilimitado.
        var imports = await _context.TransitOfficeTariffImports.AsNoTracking()
            .Where(x => x.TransitOfficeId == transitOfficeId && x.TariffYear == year)
            .OrderByDescending(x => x.CreatedAt)
            .Take(OtTariffTemplateCatalog.MaxImportHistory)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var fingerprint = imports.Find(x => x.Status == Preview) is { } pending
            ? await CurrentFingerprintAsync(pending, cancellationToken).ConfigureAwait(false)
            : null;
        return imports.Select(x => ToItem(x, IsStale(x, fingerprint))).ToList();
    }

    private Task<string> CurrentFingerprintAsync(TransitOfficeTariffImport import, CancellationToken cancellationToken) =>
        OtTariffLock.FingerprintAsync(_context, import.TransitOfficeId, import.TariffYear, cancellationToken);

    /// <summary>Un lote anterior a la huella no permite saber si algo cambió: también es obsoleto.</summary>
    private static bool IsStale(TransitOfficeTariffImport import, string? currentFingerprint) =>
        import.Status == Preview && (import.BaseFingerprint is null || import.BaseFingerprint != currentFingerprint);

    /// <summary>Si otro lote se confirmó después, responder que este quedó confirmado sería engañoso (CR-5).</summary>
    private Task<bool> WasSupersededAsync(TransitOfficeTariffImport import, CancellationToken cancellationToken) =>
        _context.TransitOfficeTariffImports.AnyAsync(
            x => x.TransitOfficeId == import.TransitOfficeId
                && x.TariffYear == import.TariffYear
                && x.Status == "confirmed"
                && x.ConfirmedAt > import.ConfirmedAt,
            cancellationToken);

    /// <summary>Compara el archivo con lo vigente y arma el lote con sus conteos, huella y avisos.</summary>
    private async Task<TransitOfficeTariffImport> BuildPreviewAsync(
        Guid id, Guid transitOfficeId, short year, OtTariffPreviewDraft draft, CancellationToken cancellationToken)
    {
        var parsed = draft.Parsed;
        var currentRows = await LoadCurrentRowsAsync(transitOfficeId, year, cancellationToken).ConfigureAwait(false);
        var chargesTax = await _context.TransitOfficeYearSettings.AsNoTracking()
            .AnyAsync(
                x => x.TransitOfficeId == transitOfficeId && x.TariffYear == year && x.ChargesTaxOrSemaforizacion,
                cancellationToken)
            .ConfigureAwait(false);
        var manual = await ManualChangesAsync(transitOfficeId, year, currentRows, draft, cancellationToken)
            .ConfigureAwait(false);
        var incoming = draft.Rows.Select(r => r.Grain).ToHashSet();
        var updated = currentRows.Count(x => incoming.Contains(x.Data.Grain));

        return new TransitOfficeTariffImport
        {
            Id = id,
            TariffYear = year,
            TransitOfficeId = transitOfficeId,
            SourceFilename = draft.Filename,
            SourceTitle = parsed.Title,
            SourceOfficeCode = parsed.OfficeCode,
            SourceFormat = parsed.SourceFormat,
            Status = Preview,
            RowCount = draft.Rows.Count,
            InsertedCount = draft.Rows.Count - updated,
            UpdatedCount = updated,
            RetiredCount = currentRows.Count - updated,
            SinTipoActivoCount = draft.Rows.Count(r => r.Parsed.FlitTypeRaw == OtTariffTemplateCatalog.SinTipoActivo),
            VarianteCount = draft.Rows.Count(r => r.Parsed.FlitTypeRaw == OtTariffTemplateCatalog.Variante),
            ControlNoOkCount = draft.Rows.Count(r => r.Parsed.ControlStatus != OtTariffControl.Ok),
            TipoNoReconocidoCount = draft.UnrecognizedTypes.Sum(t => t.RowCount),
            ManualUpdatedCount = manual.Count(c => c.Action == OtTariffImportComparison.Update),
            ManualRetiredCount = manual.Count(c => c.Action == OtTariffImportComparison.Retire),
            AdditionalChargeCount = parsed.Charges is null ? null : draft.Charges.Count,
            FileTaxFlag = parsed.TaxFlag,
            BaseFingerprint = await OtTariffLock
                .FingerprintAsync(_context, transitOfficeId, year, cancellationToken)
                .ConfigureAwait(false),
            PreviewNotices = JsonSerializer.Serialize(Notices(draft, manual, chargesTax), NoticesJson),
        };
    }

    private async Task<List<OtTariffCurrent<OtTariffRowDraft>>> LoadCurrentRowsAsync(
        Guid transitOfficeId, short year, CancellationToken cancellationToken)
    {
        var rows = await (
                from row in _context.TransitOfficeTariffRows.AsNoTracking()
                join cls in _context.VehicleTariffClasses.AsNoTracking() on row.VehicleTariffClassId equals cls.Id
                where row.TransitOfficeId == transitOfficeId && row.TariffYear == year && row.IsCurrent
                orderby row.TemplateProcedureCode, row.Variant, cls.Code
                select new { row, cls.Code })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows
            .Select(x => new OtTariffCurrent<OtTariffRowDraft>(x.row.Id, x.row.Origin, x.Code, OtTariffRowMapping.ToDraft(x.row)))
            .ToList();
    }

    /// <summary>Lo hecho o editado a mano que el archivo cambia o retira: primero filas, luego cobros.</summary>
    private async Task<List<OtTariffManualChange>> ManualChangesAsync(
        Guid transitOfficeId,
        short year,
        List<OtTariffCurrent<OtTariffRowDraft>> currentRows,
        OtTariffPreviewDraft draft,
        CancellationToken cancellationToken)
    {
        var manual = OtTariffImportComparison.ManualRowChanges(currentRows, draft.Rows).ToList();
        if (draft.Charges.Count == 0)
            return manual;

        var currentCharges = await OtAdditionalChargeRepository
            .LoadAsync(
                _context,
                x => x.TransitOfficeId == transitOfficeId && x.TariffYear == year && x.IsCurrent,
                cancellationToken)
            .ConfigureAwait(false);
        manual.AddRange(OtTariffImportComparison.ManualChargeChanges(
            currentCharges.Select(x =>
                new OtTariffCurrent<OtAdditionalChargeDraft>(x.Id, x.Origin, x.VehicleClassCode, x.Data)),
            draft.Charges));
        return manual;
    }

    private static OtTariffPreviewNotices Notices(
        OtTariffPreviewDraft draft, List<OtTariffManualChange> manual, bool chargesTax)
    {
        var byControl = draft.Rows.CountBy(r => r.Parsed.ControlStatus, StringComparer.Ordinal)
            .ToDictionary(StringComparer.Ordinal);
        var taxFlag = draft.Parsed.TaxFlag;
        return new OtTariffPreviewNotices
        {
            ControlCounts = new(
                byControl.GetValueOrDefault(OtTariffControl.Ok),
                byControl.GetValueOrDefault(OtTariffControl.SinDesglose),
                byControl.GetValueOrDefault(OtTariffControl.TotalEnCero),
                byControl.GetValueOrDefault(OtTariffControl.FaltaTotal),
                byControl.GetValueOrDefault(OtTariffControl.Revisar)),
            TaxFlag = new(taxFlag, chargesTax, ToBool(taxFlag) is { } value && value != chargesTax),
            UnrecognizedTypes = draft.UnrecognizedTypes.Take(OtTariffTemplateCatalog.MaxUnrecognizedTypes).ToList(),
            UnrecognizedTypesTruncated = draft.UnrecognizedTypes.Count > OtTariffTemplateCatalog.MaxUnrecognizedTypes,
            ManualChanges = manual.Take(OtTariffTemplateCatalog.MaxManualChanges).ToList(),
            ManualChangesTruncated = manual.Count > OtTariffTemplateCatalog.MaxManualChanges,
            Warnings = Warnings(draft),
        };
    }

    private static List<OtTariffWarning> Warnings(OtTariffPreviewDraft draft)
    {
        var parsed = draft.Parsed;
        var unpublished = draft.Charges.Count(c =>
            c.Applies != OtAdditionalChargeCatalog.NoAplica
            && c.ValueType != OtAdditionalChargeCatalog.SegunLiquidacion
            && c.AmountCop is null
            && c.Rate is null);
        return new List<OtTariffWarning>
        {
            new(OtTariffWarningCodes.ConceptoVacio, parsed.EmptyConceptCount),
            new(OtTariffWarningCodes.OtrosServiciosOmitidos, parsed.OmittedServiceCount),
            new(OtTariffWarningCodes.RetencionOmitida, parsed.OmittedRetentionCount),
            new(OtTariffWarningCodes.CobrosSinHoja, parsed.Charges is { Count: 0 } ? 1 : 0),
            new(OtTariffWarningCodes.CobroSinValor, unpublished),
            new(
                OtTariffWarningCodes.ImpuestoPorConfirmar,
                parsed.TaxFlag == OtAdditionalChargeCatalog.PorConfirmar ? 1 : 0),
        }.Where(w => w.Count > 0).ToList();
    }

    private static bool? ToBool(string? taxFlag) => taxFlag switch { "SI" => true, "NO" => false, _ => null };

    private Task<bool> ExistsAsync(Guid importId, CancellationToken cancellationToken) =>
        _context.TransitOfficeTariffImports.AnyAsync(x => x.Id == importId, cancellationToken);

    private Task<TransitOfficeTariffImport?> FindImportAsync(
        Guid transitOfficeId, short year, Guid importId, CancellationToken cancellationToken) =>
        _context.TransitOfficeTariffImports.AsNoTracking().FirstOrDefaultAsync(
            x => x.Id == importId && x.TransitOfficeId == transitOfficeId && x.TariffYear == year, cancellationToken);

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new OtTariffImportConcurrencyException();
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex) || IsForeignKeyViolation(ex))
        {
            throw TranslateWriteFailure(ex);
        }
    }

    private static OtTariffImportItem ToItem(TransitOfficeTariffImport entity, bool isStale = false) =>
        new()
        {
            Id = entity.Id,
            TransitOfficeId = entity.TransitOfficeId,
            Year = entity.TariffYear,
            SourceFilename = entity.SourceFilename,
            SourceTitle = entity.SourceTitle,
            SourceOfficeCode = entity.SourceOfficeCode,
            Status = entity.Status,
            RowCount = entity.RowCount,
            InsertedCount = entity.InsertedCount,
            UpdatedCount = entity.UpdatedCount,
            RetiredCount = entity.RetiredCount,
            SinTipoActivoCount = entity.SinTipoActivoCount,
            VarianteCount = entity.VarianteCount,
            ControlNoOkCount = entity.ControlNoOkCount,
            TipoNoReconocidoCount = entity.TipoNoReconocidoCount,
            ManualUpdatedCount = entity.ManualUpdatedCount,
            ManualRetiredCount = entity.ManualRetiredCount,
            AdditionalChargeCount = entity.AdditionalChargeCount,
            SourceFormat = entity.SourceFormat,
            CreatedAt = entity.CreatedAt,
            ConfirmedAt = entity.ConfirmedAt,
            IsStale = isStale,
        };

    private static (string Code, string Variant, Guid ClassId) Grain(TransitOfficeTariffRow row) =>
        (row.TemplateProcedureCode, row.Variant, row.VehicleTariffClassId);

    /// <summary>23505 unique / 23503 FK → error de dominio; no llega <see cref="PostgresException"/> al cliente.</summary>
    private static Exception TranslateWriteFailure(DbUpdateException ex) =>
        IsUniqueViolation(ex) ? new OtTariffImportDuplicateException() : new OtTariffImportReferenceException();

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private static bool IsForeignKeyViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation };
}
