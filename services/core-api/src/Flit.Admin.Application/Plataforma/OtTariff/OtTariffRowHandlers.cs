using Flit.Admin.Application.Plataforma.CompanyTariff;
using Flit.Admin.Domain.Plataforma.OtTariff;

namespace Flit.Admin.Application.Plataforma.OtTariff;

public sealed class ListOtTariffRowsHandler(IOtTariffRowRepository repository)
{
    public async Task<(OtTariffYearRowsResponse? List, string? Error, bool NotFound)> HandleAsync(
        Guid transitOfficeId,
        int year,
        CancellationToken cancellationToken = default)
    {
        if (year < CompanyTariffCalendar.MinYear || year > CompanyTariffCalendar.MaxYear)
            return (null, OtTariffRowErrors.AnioInvalido, false);

        var tariffYear = (short)year;
        if (!await repository.TransitOfficeExistsAsync(transitOfficeId, cancellationToken).ConfigureAwait(false))
            return (null, OtTariffRowErrors.OrganismoNoEncontrado, true);
        if (!await repository.YearExistsAsync(tariffYear, cancellationToken).ConfigureAwait(false))
            return (null, OtTariffRowErrors.AnioNoEncontrado, true);

        var flag = await repository
            .GetChargesTaxOrSemaforizacionAsync(transitOfficeId, tariffYear, cancellationToken)
            .ConfigureAwait(false);
        var items = await repository
            .ListCurrentRowsAsync(transitOfficeId, tariffYear, cancellationToken)
            .ConfigureAwait(false);
        return (new OtTariffYearRowsResponse(
            transitOfficeId,
            tariffYear,
            flag,
            items.Select(ToResponse).ToList()), null, false);
    }

    internal static OtTariffRowResponse ToResponse(OtTariffRowItem item) =>
        new(
            item.Id,
            item.TransitOfficeId,
            item.Year,
            item.TemplateProcedureCode,
            item.ProcedureName,
            item.Variant,
            item.VehicleTariffClassId,
            item.VehicleClassCode,
            item.DocumentName,
            item.FlitTypeRaw,
            item.ProcedureTypeId,
            item.OrganismRightsCop,
            item.MinistryRightsCop,
            item.RuntRightsCop,
            item.CuplCop,
            item.LicenseOrPlateCop,
            item.PlateSpeciesCop,
            item.PlateIssueCop,
            item.ProvisionalPermitCop,
            item.TaxiStickersCop,
            item.OperationCardCop,
            item.TotalCop,
            item.ConceptsSumCop,
            item.ControlStatus,
            item.SourcePage,
            item.Observation,
            item.RowVersion);
}

public sealed class PatchOtTariffRowTotalHandler(IOtTariffRowRepository repository)
{
    public async Task<(OtTariffRowResponse? Row, string? Error, bool NotFound)> HandleAsync(
        Guid transitOfficeId,
        int year,
        Guid rowId,
        PatchOtTariffRowTotalRequest request,
        Guid? actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (year < CompanyTariffCalendar.MinYear || year > CompanyTariffCalendar.MaxYear)
            return (null, OtTariffRowErrors.AnioInvalido, false);
        if (request.TotalCop is not { } total)
            return (null, OtTariffRowErrors.TotalObligatorio, false);
        if (total is < 0 or > OtTariffTemplateCatalog.MaxAmountCop)
            return (null, OtTariffRowErrors.TotalInvalido, false);
        if (request.RowVersion is not { } rowVersion)
            return (null, OtTariffRowErrors.RowVersionObligatorio, false);

        var tariffYear = (short)year;
        if (!await repository.TransitOfficeExistsAsync(transitOfficeId, cancellationToken).ConfigureAwait(false))
            return (null, OtTariffRowErrors.OrganismoNoEncontrado, true);
        if (!await repository.YearExistsAsync(tariffYear, cancellationToken).ConfigureAwait(false))
            return (null, OtTariffRowErrors.AnioNoEncontrado, true);

        try
        {
            var saved = await repository
                .UpdateTotalAsync(transitOfficeId, tariffYear, rowId, total, rowVersion, actorId, cancellationToken)
                .ConfigureAwait(false);
            return (ListOtTariffRowsHandler.ToResponse(saved), null, false);
        }
        catch (OtTariffRowNotFoundException)
        {
            return (null, OtTariffRowErrors.FilaNoEncontrada, true);
        }
        catch (OtTariffRowReferenceException)
        {
            return (null, OtTariffRowErrors.FilaNoEncontrada, true);
        }
        catch (OtTariffRowConcurrencyException)
        {
            return (null, OtTariffRowErrors.ConflictoConcurrencia, false);
        }
        catch (OtTariffRowDuplicateException)
        {
            return (null, OtTariffRowErrors.ConflictoConcurrencia, false);
        }
    }
}

/// <summary>
/// Lookup interno para el motor F4a (HU #15294). No cotiza; solo resuelve la fila base.
/// </summary>
public sealed class OtTariffQuoteLookup(IOtTariffRowRepository repository) : IOtTariffQuoteLookup
{
    public Task<OtTariffQuoteMatch?> FindQuotableAsync(
        Guid transitOfficeId,
        short year,
        Guid procedureTypeId,
        Guid vehicleTariffClassId,
        CancellationToken cancellationToken = default) =>
        repository.FindQuotableAsync(
            transitOfficeId,
            year,
            procedureTypeId,
            vehicleTariffClassId,
            cancellationToken);
}
