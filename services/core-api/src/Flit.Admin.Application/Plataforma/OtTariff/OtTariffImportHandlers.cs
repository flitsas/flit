using Flit.Admin.Application.Plataforma.CompanyTariff;
using Flit.Admin.Domain.Plataforma.OtTariff;

namespace Flit.Admin.Application.Plataforma.OtTariff;

public sealed class DownloadOtTariffTemplateHandler(IOtTariffXlsxTemplate template)
{
    public OtTariffTemplateFile Handle() => template.Build();
}

public sealed class PreviewOtTariffImportHandler(
    IOtTariffImportRepository repository,
    IOtTariffXlsxParser parser)
{
    public async Task<(OtTariffImportResponse? Preview, string? Error, bool NotFound)> HandleAsync(
        Guid transitOfficeId,
        int year,
        Stream? xlsx,
        string? filename,
        Guid? actorId,
        CancellationToken cancellationToken = default)
    {
        if (year < CompanyTariffCalendar.MinYear || year > CompanyTariffCalendar.MaxYear)
            return (null, OtTariffImportErrors.AnioInvalido, false);

        var tariffYear = (short)year;
        var (officeExists, officeCode) = await repository
            .GetTransitOfficeAsync(transitOfficeId, cancellationToken)
            .ConfigureAwait(false);
        if (!officeExists)
            return (null, OtTariffImportErrors.OrganismoNoEncontrado, true);
        if (!await repository.YearExistsAsync(tariffYear, cancellationToken).ConfigureAwait(false))
            return (null, OtTariffImportErrors.AnioNoEncontrado, true);

        var safeName = Truncate(string.IsNullOrWhiteSpace(filename) ? "tarifas.xlsx" : filename.Trim(), 200);

        if (xlsx is null)
        {
            await RejectAsync(transitOfficeId, tariffYear, safeName, officeCode!, actorId, cancellationToken)
                .ConfigureAwait(false);
            return (null, OtTariffImportErrors.ArchivoRequerido, false);
        }

        var parsed = parser.Parse(xlsx);
        if (!parsed.Succeeded)
        {
            await RejectAsync(
                    transitOfficeId,
                    tariffYear,
                    safeName,
                    officeCode!,
                    actorId,
                    cancellationToken,
                    parsed.Title)
                .ConfigureAwait(false);
            return (null, parsed.Error ?? OtTariffImportErrors.ArchivoInvalido, false);
        }

        if (!string.Equals(parsed.OfficeCode, officeCode, StringComparison.Ordinal))
        {
            await RejectAsync(
                    transitOfficeId,
                    tariffYear,
                    safeName,
                    parsed.OfficeCode,
                    actorId,
                    cancellationToken,
                    parsed.Title)
                .ConfigureAwait(false);
            return (null, OtTariffImportErrors.CodigoOtNoCoincide, false);
        }

        if (parsed.Year != tariffYear)
        {
            await RejectAsync(
                    transitOfficeId,
                    tariffYear,
                    safeName,
                    parsed.OfficeCode,
                    actorId,
                    cancellationToken,
                    parsed.Title)
                .ConfigureAwait(false);
            return (null, OtTariffImportErrors.AnioNoCoincide, false);
        }

        var classes = await repository.GetClassIdsByCodeAsync(cancellationToken).ConfigureAwait(false);
        var templateCodes = await repository.GetTemplateProcedureCodesAsync(cancellationToken).ConfigureAwait(false);
        var procedureTypes = await repository
            .GetActiveProcedureTypeIdsByCodeAsync(cancellationToken)
            .ConfigureAwait(false);

        var drafts = new List<OtTariffRowDraft>(parsed.Rows.Count);
        var grains = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in parsed.Rows)
        {
            if (!templateCodes.Contains(row.TemplateProcedureCode))
            {
                await RejectAsync(
                        transitOfficeId, tariffYear, safeName, parsed.OfficeCode, actorId, cancellationToken, parsed.Title)
                    .ConfigureAwait(false);
                return (null, OtTariffImportErrors.CodigoTramiteDesconocido, false);
            }

            if (!classes.TryGetValue(row.VehicleClassCode, out var classId))
            {
                await RejectAsync(
                        transitOfficeId, tariffYear, safeName, parsed.OfficeCode, actorId, cancellationToken, parsed.Title)
                    .ConfigureAwait(false);
                return (null, OtTariffImportErrors.ClaseDesconocida, false);
            }

            var grain = $"{row.TemplateProcedureCode}\u001f{row.Variant}\u001f{classId}";
            if (!grains.Add(grain))
            {
                await RejectAsync(
                        transitOfficeId, tariffYear, safeName, parsed.OfficeCode, actorId, cancellationToken, parsed.Title)
                    .ConfigureAwait(false);
                return (null, OtTariffImportErrors.GranoDuplicado, false);
            }

            Guid? procedureTypeId = null;
            if (!string.Equals(row.FlitTypeRaw, OtTariffTemplateCatalog.SinTipoActivo, StringComparison.Ordinal)
                && !string.Equals(row.FlitTypeRaw, OtTariffTemplateCatalog.Variante, StringComparison.Ordinal)
                && procedureTypes.TryGetValue(row.FlitTypeRaw, out var typeId))
            {
                procedureTypeId = typeId;
            }

            drafts.Add(new OtTariffRowDraft
            {
                Parsed = row,
                VehicleTariffClassId = classId,
                ProcedureTypeId = procedureTypeId,
            });
        }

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
            return (ToResponse(saved), null, false);
        }
        catch (OtTariffImportReferenceException)
        {
            return (null, OtTariffImportErrors.OrganismoNoEncontrado, true);
        }
        catch (OtTariffImportDuplicateException)
        {
            return (null, OtTariffImportErrors.ConflictoConcurrencia, false);
        }
    }

    private async Task RejectAsync(
        Guid transitOfficeId,
        short year,
        string filename,
        string officeCode,
        Guid? actorId,
        CancellationToken cancellationToken,
        string? title = null)
    {
        try
        {
            await repository
                .SaveRejectedAsync(
                    transitOfficeId,
                    year,
                    filename,
                    Truncate(string.IsNullOrWhiteSpace(title) ? "(invalido)" : title, 200),
                    Truncate(officeCode, 10),
                    actorId,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OtTariffImportReferenceException)
        {
            // El rechazo de negocio ya está decidido; no persistir filas es lo que exige el AC2.
        }
    }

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
            item.CreatedAt,
            item.ConfirmedAt);

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max];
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
        if (existing.Status == "rejected")
            return (null, OtTariffImportErrors.ArchivoInvalido, false);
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
