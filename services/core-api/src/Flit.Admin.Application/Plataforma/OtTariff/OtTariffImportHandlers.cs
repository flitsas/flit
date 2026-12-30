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

        var safeName = SafeFilename(filename);
        if (xlsx is null)
            return await RejectAsync(OtTariffImportErrors.ArchivoRequerido, officeCode!, null).ConfigureAwait(false);

        var parsed = parser.Parse(xlsx, cancellationToken);
        if (!parsed.Succeeded)
        {
            return await RejectAsync(
                    parsed.Error ?? OtTariffImportErrors.ArchivoInvalido, officeCode!, null, parsed.Issues, parsed.SourceFormat)
                .ConfigureAwait(false);
        }

        if (!string.Equals(parsed.OfficeCode, officeCode, StringComparison.Ordinal))
            return await RejectParsedAsync(OtTariffImportErrors.CodigoOtNoCoincide).ConfigureAwait(false);
        if (parsed.Year != tariffYear)
            return await RejectParsedAsync(OtTariffImportErrors.AnioNoCoincide).ConfigureAwait(false);
        if (parsed.Rows.Count == 0)
            return await RejectParsedAsync(OtTariffImportErrors.ArchivoSinFilas).ConfigureAwait(false);

        var classes = await repository.GetClassIdsByCodeAsync(cancellationToken).ConfigureAwait(false);
        var templateNames = await repository.GetTemplateProcedureNamesAsync(cancellationToken).ConfigureAwait(false);
        var procedureTypes = await repository
            .GetActiveProcedureTypeIdsByCodeAsync(cancellationToken)
            .ConfigureAwait(false);

        var unknownCodes = Issues(
            parsed.Rows.Where(r => !templateNames.ContainsKey(r.TemplateProcedureCode)), OtTariffIssueReasons.Desconocido);
        if (unknownCodes.Count > 0)
            return await RejectParsedAsync(OtTariffImportErrors.CodigoTramiteDesconocido, unknownCodes).ConfigureAwait(false);

        var unknownClasses = Issues(
            parsed.Rows.Where(r => !classes.ContainsKey(r.VehicleClassCode)), OtTariffIssueReasons.Desconocido, ClassColumn);
        if (unknownClasses.Count > 0)
            return await RejectParsedAsync(OtTariffImportErrors.ClaseDesconocida, unknownClasses).ConfigureAwait(false);

        var grains = new HashSet<(string Code, string Variant, string Class)>();
        var duplicates = Issues(
            parsed.Rows.Where(r => !grains.Add((r.TemplateProcedureCode, r.Variant, r.VehicleClassCode))),
            OtTariffIssueReasons.Duplicado);
        if (duplicates.Count > 0)
            return await RejectParsedAsync(OtTariffImportErrors.GranoDuplicado, duplicates).ConfigureAwait(false);

        var rows = parsed.Rows
            .Select(row =>
            {
                row.ProcedureName ??= templateNames[row.TemplateProcedureCode];
                return new OtTariffRowDraft
                {
                    Parsed = row,
                    VehicleTariffClassId = classes[row.VehicleClassCode],
                    ProcedureTypeId = ResolveProcedureType(row.FlitTypeRaw, procedureTypes),
                };
            })
            .ToList();

        // Dos filas base con el mismo tipo y clase darían dos precios para el mismo trámite.
        var quotable = new HashSet<(Guid Type, Guid Class)>();
        var sameType = Issues(
            rows.Where(r => r.Parsed.Variant.Length == 0
                    && r.ProcedureTypeId is { } typeId
                    && !quotable.Add((typeId, r.VehicleTariffClassId)))
                .Select(r => r.Parsed),
            OtTariffIssueReasons.Duplicado,
            FlitTypeColumn);
        if (sameType.Count > 0)
            return await RejectParsedAsync(OtTariffImportErrors.TipoFlitDuplicado, sameType).ConfigureAwait(false);

        IReadOnlyList<OtTariffParsedCharge> parsedCharges = parsed.Charges ?? [];
        var unknownChargeClasses = ChargeIssues(
            parsedCharges.Where(c =>
                c.VehicleClassCode != OtAdditionalChargeCatalog.TodasLasClases && !classes.ContainsKey(c.VehicleClassCode)),
            OtTariffIssueReasons.Desconocido,
            ClassColumn);
        if (unknownChargeClasses.Count > 0)
            return await RejectParsedAsync(OtTariffImportErrors.ClaseDesconocida, unknownChargeClasses).ConfigureAwait(false);

        var charges = parsedCharges.Select(c => (Parsed: c, Draft: ToDraft(c, classes))).ToList();
        var keys = new HashSet<OtAdditionalChargeKey>();
        var sameCharge = ChargeIssues(
            charges.Where(c => !keys.Add(c.Draft.Key)).Select(c => c.Parsed), OtTariffIssueReasons.Duplicado, 0);
        if (sameCharge.Count > 0)
            return await RejectParsedAsync(OtTariffImportErrors.CobroDuplicado, sameCharge).ConfigureAwait(false);

        try
        {
            var saved = await repository
                .SavePreviewAsync(
                    transitOfficeId,
                    tariffYear,
                    new OtTariffPreviewDraft
                    {
                        Filename = safeName,
                        Parsed = parsed,
                        Rows = rows,
                        Charges = charges.Select(c => c.Draft).ToList(),
                        UnrecognizedTypes = UnrecognizedTypes(rows),
                    },
                    actorId,
                    cancellationToken)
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

        Task<OtTariffPreviewOutcome> RejectParsedAsync(
            string error, IReadOnlyList<OtTariffCellIssue>? issues = null) =>
            RejectAsync(error, parsed.OfficeCode, parsed.Title, issues, parsed.SourceFormat);

        // Deja constancia del rechazo en el historial, sin filas.
        async Task<OtTariffPreviewOutcome> RejectAsync(
            string error,
            string sourceOfficeCode,
            string? title,
            IReadOnlyList<OtTariffCellIssue>? issues = null,
            string sourceFormat = OtTariffTemplateCatalog.SingleSheet)
        {
            try
            {
                await repository
                    .SaveRejectedAsync(
                        transitOfficeId,
                        tariffYear,
                        safeName,
                        OtTariffText.Truncate(string.IsNullOrWhiteSpace(title) ? "(invalido)" : title, 200),
                        OtTariffText.Truncate(sourceOfficeCode, 10),
                        sourceFormat,
                        actorId,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OtTariffImportReferenceException)
            {
                // El rechazo de negocio ya está decidido; no persistir filas es lo que exige el AC2.
            }

            return OtTariffPreviewOutcome.Rejected(error, issues);
        }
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

        var existing = await repository
            .GetImportAsync(transitOfficeId, tariffYear, importId, cancellationToken)
            .ConfigureAwait(false);
        if (existing is null)
            return (null, OtTariffImportErrors.ImportacionNoEncontrada, true);
        if (existing.Status == "confirmed")
            return (PreviewOtTariffImportHandler.ToResponse(existing), null, false);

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
