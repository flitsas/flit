using Flit.Admin.Application.Plataforma.CompanyTariff;
using Flit.Admin.Domain.Plataforma.OtTariff;

namespace Flit.Admin.Application.Plataforma.OtTariff;

public sealed class DownloadOtTariffTemplateHandler(IOtTariffXlsxTemplate template)
{
    public OtTariffTemplateFile Handle() => template.Build();
}

/// <summary>Resultado de la vista previa: el lote, o el código de error con las celdas implicadas.</summary>
public sealed record OtTariffPreviewOutcome(
    OtTariffImportResponse? Preview,
    string? Error,
    bool NotFound,
    IReadOnlyList<OtTariffCellIssue> Issues)
{
    public static OtTariffPreviewOutcome Ok(OtTariffImportResponse preview) => new(preview, null, false, []);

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
                    parsed.Error ?? OtTariffImportErrors.ArchivoInvalido, officeCode!, null, parsed.Issues)
                .ConfigureAwait(false);
        }

        if (!string.Equals(parsed.OfficeCode, officeCode, StringComparison.Ordinal))
            return await RejectParsedAsync(OtTariffImportErrors.CodigoOtNoCoincide).ConfigureAwait(false);
        if (parsed.Year != tariffYear)
            return await RejectParsedAsync(OtTariffImportErrors.AnioNoCoincide).ConfigureAwait(false);
        if (parsed.Rows.Count == 0)
            return await RejectParsedAsync(OtTariffImportErrors.ArchivoSinFilas).ConfigureAwait(false);

        var classes = await repository.GetClassIdsByCodeAsync(cancellationToken).ConfigureAwait(false);
        var templateCodes = await repository.GetTemplateProcedureCodesAsync(cancellationToken).ConfigureAwait(false);
        var procedureTypes = await repository
            .GetActiveProcedureTypeIdsByCodeAsync(cancellationToken)
            .ConfigureAwait(false);

        var unknownCodes = Issues(
            parsed.Rows.Where(r => !templateCodes.Contains(r.TemplateProcedureCode)), OtTariffIssueReasons.Desconocido);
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

        var drafts = parsed.Rows
            .Select(row => new OtTariffRowDraft
            {
                Parsed = row,
                VehicleTariffClassId = classes[row.VehicleClassCode],
                ProcedureTypeId = ResolveProcedureType(row.FlitTypeRaw, procedureTypes),
            })
            .ToList();

        try
        {
            var saved = await repository
                .SavePreviewAsync(
                    transitOfficeId,
                    tariffYear,
                    safeName,
                    parsed.Title,
                    parsed.OfficeCode,
                    drafts,
                    actorId,
                    cancellationToken)
                .ConfigureAwait(false);
            return OtTariffPreviewOutcome.Ok(ToResponse(saved));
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
            RejectAsync(error, parsed.OfficeCode, parsed.Title, issues);

        // Deja constancia del rechazo en el historial, sin filas.
        async Task<OtTariffPreviewOutcome> RejectAsync(
            string error, string sourceOfficeCode, string? title, IReadOnlyList<OtTariffCellIssue>? issues = null)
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

    private const int ClassColumn = 3;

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

    private static List<OtTariffCellIssue> Issues(
        IEnumerable<OtTariffParsedRow> rows, string reason, int column = 0) =>
        rows.Take(OtTariffTemplateCatalog.MaxCellIssues)
            .Select(r => new OtTariffCellIssue(
                OtTariffTemplateCatalog.SheetName, r.SourceRow, OtTariffTemplateCatalog.ColumnLetter(column), reason))
            .ToList();

    internal static OtTariffImportResponse ToResponse(OtTariffImportItem item) =>
        new(
            item.Id,
            item.Id,
            item.TransitOfficeId,
            item.Year,
            item.SourceFilename,
            item.SourceTitle,
            item.SourceOfficeCode,
            item.Status,
            item.RowCount,
            item.InsertedCount,
            item.UpdatedCount,
            item.RetiredCount,
            item.SinTipoActivoCount,
            item.VarianteCount,
            item.ControlNoOkCount,
            item.CreatedAt,
            item.ConfirmedAt);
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
