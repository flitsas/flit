using Flit.Admin.Application.Plataforma.CompanyTariff;
using Flit.Admin.Domain.Plataforma.OtTariff;

namespace Flit.Admin.Application.Plataforma.OtTariff;

public sealed class DownloadOtTariffTemplateHandler(IOtTariffXlsxTemplate template)
{
    public OtTariffTemplateFile Handle() => template.Build();
}

/// <summary>Resultado de la vista previa: el lote, o el código de error con las celdas implicadas.</summary>
public sealed record OtTariffPreviewOutcome(
    OtTariffImportDetail? Preview,
    string? Error,
    bool NotFound,
    IReadOnlyList<OtTariffCellIssue> Issues)
{
    public static OtTariffPreviewOutcome Ok(OtTariffImportDetail preview) => new(preview, null, false, []);

    public static OtTariffPreviewOutcome Rejected(string error, IReadOnlyList<OtTariffCellIssue>? issues = null) =>
        new(null, error, false, issues ?? []);

    public static OtTariffPreviewOutcome Missing(string error) => new(null, error, true, []);
}

public sealed class PreviewOtTariffImportHandler(
    IOtTariffImportRepository repository,
    IOtTariffXlsxParser parser)
{
    public async Task<OtTariffPreviewOutcome> HandleAsync(
        Guid transitOfficeId,
        int year,
        Stream? xlsx,
        string? filename,
        Guid? actorId,
        CancellationToken cancellationToken = default)
    {
        if (year < CompanyTariffCalendar.MinYear || year > CompanyTariffCalendar.MaxYear)
            return OtTariffPreviewOutcome.Rejected(OtTariffImportErrors.AnioInvalido);

        var tariffYear = (short)year;
        var (officeExists, officeCode) = await repository
            .GetTransitOfficeAsync(transitOfficeId, cancellationToken)
            .ConfigureAwait(false);
        if (!officeExists)
            return OtTariffPreviewOutcome.Missing(OtTariffImportErrors.OrganismoNoEncontrado);
        if (!await repository.YearExistsAsync(tariffYear, cancellationToken).ConfigureAwait(false))
            return OtTariffPreviewOutcome.Missing(OtTariffImportErrors.AnioNoEncontrado);

        var upload = new Upload(transitOfficeId, tariffYear, SafeFilename(filename), actorId);
        if (xlsx is null)
        {
            return await RejectAsync(upload, new(OtTariffImportErrors.ArchivoRequerido), officeCode!, null, cancellationToken)
                .ConfigureAwait(false);
        }

        var parsed = parser.Parse(xlsx, cancellationToken);
        if (!parsed.Succeeded)
        {
            return await RejectAsync(
                    upload,
                    new(parsed.Error ?? OtTariffImportErrors.ArchivoInvalido, parsed.Issues),
                    officeCode!,
                    null,
                    cancellationToken,
                    parsed.SourceFormat)
                .ConfigureAwait(false);
        }

        var rejection = CheckScope(parsed, officeCode, tariffYear);
        OtTariffPreviewDraft? draft = null;
        if (rejection is null)
        {
            var catalogs = await LoadCatalogsAsync(cancellationToken).ConfigureAwait(false);
            (draft, rejection) = BuildDraft(parsed, catalogs, upload.Filename);
        }

        return rejection is null
            ? await SaveAsync(upload, draft!, cancellationToken).ConfigureAwait(false)
            : await RejectAsync(upload, rejection, parsed.OfficeCode, parsed.Title, cancellationToken, parsed.SourceFormat)
                .ConfigureAwait(false);
    }

    /// <summary>A dónde se sube el archivo, con qué nombre y quién lo sube.</summary>
    private sealed record Upload(Guid TransitOfficeId, short Year, string Filename, Guid? ActorId);

    private sealed record Rejection(string Error, IReadOnlyList<OtTariffCellIssue>? Issues = null);

    /// <summary>Valores activos por código.</summary>
    private sealed record Catalogs(
        IReadOnlyDictionary<string, Guid> Classes,
        IReadOnlyDictionary<string, string> ProcedureNames,
        IReadOnlyDictionary<string, Guid> ProcedureTypes);

    private async Task<Catalogs> LoadCatalogsAsync(CancellationToken cancellationToken) =>
        new(
            await repository.GetClassIdsByCodeAsync(cancellationToken).ConfigureAwait(false),
            await repository.GetTemplateProcedureNamesAsync(cancellationToken).ConfigureAwait(false),
            await repository.GetActiveProcedureTypeIdsByCodeAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>El archivo debe ser del organismo y el año elegidos, y traer filas.</summary>
    private static Rejection? CheckScope(OtTariffParseResult parsed, string? officeCode, short year)
    {
        if (!string.Equals(parsed.OfficeCode, officeCode, StringComparison.Ordinal))
            return new(OtTariffImportErrors.CodigoOtNoCoincide);
        if (parsed.Year != year)
            return new(OtTariffImportErrors.AnioNoCoincide);
        return parsed.Rows.Count == 0 ? new(OtTariffImportErrors.ArchivoSinFilas) : null;
    }

    private static (OtTariffPreviewDraft? Draft, Rejection? Rejection) BuildDraft(
        OtTariffParseResult parsed, Catalogs catalogs, string filename)
    {
        var (rows, rowRejection) = BuildRows(parsed.Rows, catalogs);
        if (rowRejection is not null)
            return (null, rowRejection);
        var (charges, chargeRejection) = BuildCharges(parsed.Charges ?? [], catalogs.Classes);
        if (chargeRejection is not null)
            return (null, chargeRejection);

        return (
            new OtTariffPreviewDraft
            {
                Filename = filename,
                Parsed = parsed,
                Rows = rows,
                Charges = charges,
                UnrecognizedTypes = UnrecognizedTypes(rows),
            },
            null);
    }

    private static (List<OtTariffRowDraft> Rows, Rejection? Rejection) BuildRows(
        IReadOnlyList<OtTariffParsedRow> parsedRows, Catalogs catalogs)
    {
        var unknownCodes = Issues(
            parsedRows.Where(r => !catalogs.ProcedureNames.ContainsKey(r.TemplateProcedureCode)),
            OtTariffIssueReasons.Desconocido);
        if (unknownCodes.Count > 0)
            return ([], new(OtTariffImportErrors.CodigoTramiteDesconocido, unknownCodes));

        var unknownClasses = Issues(
            parsedRows.Where(r => !catalogs.Classes.ContainsKey(r.VehicleClassCode)),
            OtTariffIssueReasons.Desconocido,
            ClassColumn);
        if (unknownClasses.Count > 0)
            return ([], new(OtTariffImportErrors.ClaseDesconocida, unknownClasses));

        var grains = new HashSet<(string Code, string Variant, string Class)>();
        var duplicates = Issues(
            parsedRows.Where(r => !grains.Add((r.TemplateProcedureCode, r.Variant, r.VehicleClassCode))),
            OtTariffIssueReasons.Duplicado);
        if (duplicates.Count > 0)
            return ([], new(OtTariffImportErrors.GranoDuplicado, duplicates));

        var rows = parsedRows.Select(row => ToDraft(row, catalogs)).ToList();

        // Dos filas base con el mismo tipo y clase darían dos precios para el mismo trámite.
        var quotable = new HashSet<(Guid Type, Guid Class)>();
        var sameType = Issues(
            rows.Where(r => r.Parsed.Variant.Length == 0
                    && r.ProcedureTypeId is { } typeId
                    && !quotable.Add((typeId, r.VehicleTariffClassId)))
                .Select(r => r.Parsed),
            OtTariffIssueReasons.Duplicado,
            FlitTypeColumn);
        return sameType.Count > 0 ? ([], new(OtTariffImportErrors.TipoFlitDuplicado, sameType)) : (rows, null);
    }

    private static (List<OtAdditionalChargeDraft> Charges, Rejection? Rejection) BuildCharges(
        IReadOnlyList<OtTariffParsedCharge> parsedCharges, IReadOnlyDictionary<string, Guid> classes)
    {
        var unknownClasses = ChargeIssues(
            parsedCharges.Where(c =>
                c.VehicleClassCode != OtAdditionalChargeCatalog.TodasLasClases && !classes.ContainsKey(c.VehicleClassCode)),
            OtTariffIssueReasons.Desconocido,
            ClassColumn);
        if (unknownClasses.Count > 0)
            return ([], new(OtTariffImportErrors.ClaseDesconocida, unknownClasses));

        var charges = parsedCharges.Select(c => (Parsed: c, Draft: ToDraft(c, classes))).ToList();
        var keys = new HashSet<OtAdditionalChargeKey>();
        var duplicates = ChargeIssues(
            charges.Where(c => !keys.Add(c.Draft.Key)).Select(c => c.Parsed), OtTariffIssueReasons.Duplicado, 0);
        return duplicates.Count > 0
            ? ([], new(OtTariffImportErrors.CobroDuplicado, duplicates))
            : (charges.Select(c => c.Draft).ToList(), null);
    }

    private async Task<OtTariffPreviewOutcome> SaveAsync(
        Upload upload, OtTariffPreviewDraft draft, CancellationToken cancellationToken)
    {
        try
        {
            var saved = await repository
                .SavePreviewAsync(upload.TransitOfficeId, upload.Year, draft, upload.ActorId, cancellationToken)
                .ConfigureAwait(false);
            return OtTariffPreviewOutcome.Ok(ToDetail(saved));
        }
        catch (OtTariffImportReferenceException)
        {
            return OtTariffPreviewOutcome.Missing(OtTariffImportErrors.OrganismoNoEncontrado);
        }
        catch (OtTariffImportDuplicateException)
        {
            return OtTariffPreviewOutcome.Rejected(OtTariffImportErrors.ConflictoConcurrencia);
        }
    }

    /// <summary>Deja constancia del rechazo en el historial, sin filas.</summary>
    private async Task<OtTariffPreviewOutcome> RejectAsync(
        Upload upload,
        Rejection rejection,
        string sourceOfficeCode,
        string? title,
        CancellationToken cancellationToken,
        string sourceFormat = OtTariffTemplateCatalog.SingleSheet)
    {
        try
        {
            await repository
                .SaveRejectedAsync(
                    upload.TransitOfficeId,
                    upload.Year,
                    upload.Filename,
                    OtTariffText.Truncate(string.IsNullOrWhiteSpace(title) ? "(invalido)" : title, 200),
                    OtTariffText.Truncate(sourceOfficeCode, 10),
                    sourceFormat,
                    upload.ActorId,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OtTariffImportReferenceException)
        {
            // El rechazo de negocio ya está decidido; no persistir filas es lo que exige el AC2.
        }

        return OtTariffPreviewOutcome.Rejected(rejection.Error, rejection.Issues);
    }

    /// <summary>La clase va en la columna D de «Tarifas» y de «Cobros adicionales».</summary>
    private const int ClassColumn = 3;
    private const int FlitTypeColumn = 5;

    private static string SafeFilename(string? filename)
    {
        var name = OtTariffText.Truncate((filename ?? string.Empty).Trim(), 200);
        return name.Length == 0 ? "tarifas.xlsx" : name;
    }

    private static Guid? ResolveProcedureType(string flitType, IReadOnlyDictionary<string, Guid> activeTypes) =>
        flitType is not (OtTariffTemplateCatalog.SinTipoActivo or OtTariffTemplateCatalog.Variante)
        && activeTypes.TryGetValue(flitType, out var typeId)
            ? typeId
            : null;

    /// <summary>Tipos escritos en el archivo que no existen o están inactivos: se cargan y no cotizan (AC6).</summary>
    private static List<OtTariffUnrecognizedType> UnrecognizedTypes(IEnumerable<OtTariffRowDraft> rows) =>
        rows.Where(r => r.ProcedureTypeId is null
                && r.Parsed.FlitTypeRaw is not (OtTariffTemplateCatalog.SinTipoActivo or OtTariffTemplateCatalog.Variante))
            .GroupBy(r => r.Parsed.FlitTypeRaw, StringComparer.Ordinal)
            .Select(g => new OtTariffUnrecognizedType(g.Key, g.Count()))
            .OrderByDescending(t => t.RowCount)
            .ThenBy(t => t.Value, StringComparer.Ordinal)
            .ToList();

    private static OtTariffRowDraft ToDraft(OtTariffParsedRow row, Catalogs catalogs)
    {
        row.ProcedureName ??= catalogs.ProcedureNames[row.TemplateProcedureCode];
        return new OtTariffRowDraft
        {
            Parsed = row,
            VehicleTariffClassId = catalogs.Classes[row.VehicleClassCode],
            ProcedureTypeId = ResolveProcedureType(row.FlitTypeRaw, catalogs.ProcedureTypes),
        };
    }

    private static OtAdditionalChargeDraft ToDraft(
        OtTariffParsedCharge charge, IReadOnlyDictionary<string, Guid> classes) =>
        new()
        {
            Concept = charge.Concept,
            Applies = charge.Applies,
            ProceduresText = charge.ProceduresText,
            VehicleTariffClassId = charge.VehicleClassCode == OtAdditionalChargeCatalog.TodasLasClases
                ? null
                : classes[charge.VehicleClassCode],
            ValueType = charge.ValueType,
            AmountCop = charge.AmountCop,
            Rate = charge.Rate,
            Observation = charge.Observation,
        };

    private static List<OtTariffCellIssue> ChargeIssues(
        IEnumerable<OtTariffParsedCharge> charges, string reason, int column) =>
        charges.Take(OtTariffTemplateCatalog.MaxCellIssues)
            .Select(c => new OtTariffCellIssue(
                OtTariffTemplateCatalog.ChargesSheetName,
                c.SourceRow,
                OtTariffTemplateCatalog.ColumnLetter(column),
                reason))
            .ToList();

    private static List<OtTariffCellIssue> Issues(
        IEnumerable<OtTariffParsedRow> rows, string reason, int column = 0) =>
        rows.Take(OtTariffTemplateCatalog.MaxCellIssues)
            .Select(r => new OtTariffCellIssue(
                OtTariffTemplateCatalog.SheetName, r.SourceRow, OtTariffTemplateCatalog.ColumnLetter(column), reason))
            .ToList();

    internal static OtTariffImportDetail ToDetail(OtTariffImportDetailItem item) =>
        new(
            ToResponse(item.Import),
            item.Notices,
            item.AdditionalCharges?.Select(OtTariffImportCharge.From).ToList());

    internal static OtTariffImportResponse ToResponse(OtTariffImportItem item) =>
        new()
        {
            Id = item.Id,
            ImportId = item.Id,
            TransitOfficeId = item.TransitOfficeId,
            Year = item.Year,
            SourceFilename = item.SourceFilename,
            SourceTitle = item.SourceTitle,
            SourceOfficeCode = item.SourceOfficeCode,
            SourceFormat = item.SourceFormat,
            Status = item.Status,
            RowCount = item.RowCount,
            InsertedCount = item.InsertedCount,
            UpdatedCount = item.UpdatedCount,
            RetiredCount = item.RetiredCount,
            SinTipoActivoCount = item.SinTipoActivoCount,
            VarianteCount = item.VarianteCount,
            ControlNoOkCount = item.ControlNoOkCount,
            TipoNoReconocidoCount = item.TipoNoReconocidoCount,
            ManualUpdatedCount = item.ManualUpdatedCount,
            ManualRetiredCount = item.ManualRetiredCount,
            AdditionalChargeCount = item.AdditionalChargeCount,
            CreatedAt = item.CreatedAt,
            ConfirmedAt = item.ConfirmedAt,
            IsStale = item.IsStale,
        };
}

/// <summary>Lote de un organismo × año con lo que avisó su vista previa.</summary>
public sealed class GetOtTariffImportHandler(IOtTariffImportRepository repository)
{
    public async Task<(OtTariffImportDetail? Detail, string? Error, bool NotFound)> HandleAsync(
        Guid transitOfficeId,
        int year,
        Guid importId,
        CancellationToken cancellationToken = default)
    {
        if (year < CompanyTariffCalendar.MinYear || year > CompanyTariffCalendar.MaxYear)
            return (null, OtTariffImportErrors.AnioInvalido, false);

        var tariffYear = (short)year;
        var (officeExists, _) = await repository
            .GetTransitOfficeAsync(transitOfficeId, cancellationToken)
            .ConfigureAwait(false);
        if (!officeExists)
            return (null, OtTariffImportErrors.OrganismoNoEncontrado, true);

        var detail = await repository
            .GetImportDetailAsync(transitOfficeId, tariffYear, importId, cancellationToken)
            .ConfigureAwait(false);
        return detail is null
            ? (null, OtTariffImportErrors.ImportacionNoEncontrada, true)
            : (PreviewOtTariffImportHandler.ToDetail(detail), null, false);
    }
}

public sealed class ConfirmOtTariffImportHandler(IOtTariffImportRepository repository)
{
    public async Task<(OtTariffImportResponse? Result, string? Error, bool NotFound)> HandleAsync(
        Guid transitOfficeId,
        int year,
        Guid importId,
        Guid? actorId,
        CancellationToken cancellationToken = default)
    {
        if (year < CompanyTariffCalendar.MinYear || year > CompanyTariffCalendar.MaxYear)
            return (null, OtTariffImportErrors.AnioInvalido, false);

        var tariffYear = (short)year;
        var (officeExists, _) = await repository
            .GetTransitOfficeAsync(transitOfficeId, cancellationToken)
            .ConfigureAwait(false);
        if (!officeExists)
            return (null, OtTariffImportErrors.OrganismoNoEncontrado, true);

        try
        {
            var confirmed = await repository
                .ConfirmAsync(transitOfficeId, tariffYear, importId, actorId, cancellationToken)
                .ConfigureAwait(false);
            return (PreviewOtTariffImportHandler.ToResponse(confirmed), null, false);
        }
        catch (OtTariffImportReferenceException)
        {
            return (null, OtTariffImportErrors.ImportacionNoEncontrada, true);
        }
        catch (OtTariffImportNotPendingException)
        {
            return (null, OtTariffImportErrors.ImportacionNoPendiente, false);
        }
        catch (OtTariffImportEmptyException)
        {
            return (null, OtTariffImportErrors.ArchivoSinFilas, false);
        }
        catch (OtTariffImportStaleException)
        {
            return (null, OtTariffImportErrors.LoteObsoleto, false);
        }
        catch (OtTariffImportSupersededException)
        {
            return (null, OtTariffImportErrors.ImportacionReemplazada, false);
        }
        catch (OtTariffImportDuplicateException)
        {
            return (null, OtTariffImportErrors.ConflictoConcurrencia, false);
        }
        catch (OtTariffImportConcurrencyException)
        {
            return (null, OtTariffImportErrors.ConflictoConcurrencia, false);
        }
    }
}

public sealed class ListOtTariffImportsHandler(IOtTariffImportRepository repository)
{
    public async Task<(OtTariffImportListResponse? List, string? Error, bool NotFound)> HandleAsync(
        Guid transitOfficeId,
        int year,
        CancellationToken cancellationToken = default)
    {
        if (year < CompanyTariffCalendar.MinYear || year > CompanyTariffCalendar.MaxYear)
            return (null, OtTariffImportErrors.AnioInvalido, false);

        var tariffYear = (short)year;
        var (officeExists, _) = await repository
            .GetTransitOfficeAsync(transitOfficeId, cancellationToken)
            .ConfigureAwait(false);
        if (!officeExists)
            return (null, OtTariffImportErrors.OrganismoNoEncontrado, true);
        if (!await repository.YearExistsAsync(tariffYear, cancellationToken).ConfigureAwait(false))
            return (null, OtTariffImportErrors.AnioNoEncontrado, true);

        var items = await repository
            .ListImportsAsync(transitOfficeId, tariffYear, cancellationToken)
            .ConfigureAwait(false);
        return (new OtTariffImportListResponse(items.Select(PreviewOtTariffImportHandler.ToResponse).ToList()), null, false);
    }
}
