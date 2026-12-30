using Flit.Admin.Domain.Plataforma.CompanyTariff;
using Flit.Queries.Domain.Time;

namespace Flit.Admin.Application.Plataforma.CompanyTariff;

public sealed class ListCompanyTariffYearsHandler(
    ICompanyTariffYearRepository repository,
    TimeProvider clock)
{
    public async Task<CompanyTariffYearListResponse> HandleAsync(CancellationToken cancellationToken = default)
    {
        var items = await repository.ListYearsAsync(cancellationToken).ConfigureAwait(false);
        return new CompanyTariffYearListResponse(
            CompanyTariffCalendar.TimeZoneId,
            ColombiaTime.Today(clock).Year,
            items.Select(ToResponse).ToList());
    }

    internal static CompanyTariffYearResponse ToResponse(CompanyTariffYearItem item) =>
        new(item.Id, item.Year, item.CreatedAt);
}

public sealed class CreateCompanyTariffYearHandler(ICompanyTariffYearRepository repository)
{
    public async Task<(CompanyTariffYearResponse? Year, string? Error)> HandleAsync(
        CreateCompanyTariffYearRequest request,
        Guid? createdBy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Year is not { } raw)
            return (null, CompanyTariffYearErrors.AnioObligatorio);
        if (raw < CompanyTariffCalendar.MinYear || raw > CompanyTariffCalendar.MaxYear)
            return (null, CompanyTariffYearErrors.AnioInvalido);

        var year = (short)raw;
        if (await repository.YearExistsAsync(year, cancellationToken).ConfigureAwait(false))
            return (null, CompanyTariffYearErrors.AnioDuplicado);

        try
        {
            var created = await repository.CreateYearAsync(year, createdBy, cancellationToken).ConfigureAwait(false);
            return (ListCompanyTariffYearsHandler.ToResponse(created), null);
        }
        catch (CompanyTariffYearDuplicateException)
        {
            return (null, CompanyTariffYearErrors.AnioDuplicado);
        }
    }
}

public sealed class UpsertTransitOfficeYearSettingsHandler(ICompanyTariffYearRepository repository)
{
    public async Task<(TransitOfficeYearSettingsResponse? Settings, string? Error, bool NotFound)> HandleAsync(
        Guid transitOfficeId,
        int year,
        UpdateTransitOfficeYearSettingsRequest request,
        Guid? actorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (year < CompanyTariffCalendar.MinYear || year > CompanyTariffCalendar.MaxYear)
            return (null, CompanyTariffYearErrors.AnioInvalido, false);
        if (request.ChargesTaxOrSemaforizacion is not { } flag)
            return (null, CompanyTariffYearErrors.FlagObligatorio, false);
        if (!await repository.TransitOfficeExistsAsync(transitOfficeId, cancellationToken).ConfigureAwait(false))
            return (null, CompanyTariffYearErrors.OrganismoNoEncontrado, true);

        var tariffYear = (short)year;
        if (!await repository.YearExistsAsync(tariffYear, cancellationToken).ConfigureAwait(false))
            return (null, CompanyTariffYearErrors.AnioNoEncontrado, true);

        try
        {
            var saved = await SaveAsync(transitOfficeId, tariffYear, flag, actorId, cancellationToken)
                .ConfigureAwait(false);
            return (new TransitOfficeYearSettingsResponse(
                saved.Id,
                saved.TransitOfficeId,
                saved.Year,
                saved.ChargesTaxOrSemaforizacion), null, false);
        }
        catch (CompanyTariffYearReferenceException)
        {
            return (null, CompanyTariffYearErrors.AnioNoEncontrado, true);
        }
        catch (Exception ex) when (ex is CompanyTariffYearConcurrencyException or CompanyTariffYearDuplicateException)
        {
            return (null, CompanyTariffYearErrors.ConflictoConcurrencia, false);
        }
    }

    /// <summary>Si otra persona creó la marca a la vez, el segundo intento la encuentra y la actualiza.</summary>
    private async Task<TransitOfficeYearSettingsItem> SaveAsync(
        Guid transitOfficeId,
        short year,
        bool flag,
        Guid? actorId,
        CancellationToken cancellationToken)
    {
        try
        {
            return await repository
                .UpsertYearSettingsAsync(transitOfficeId, year, flag, actorId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (CompanyTariffYearDuplicateException)
        {
            return await repository
                .UpsertYearSettingsAsync(transitOfficeId, year, flag, actorId, cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
