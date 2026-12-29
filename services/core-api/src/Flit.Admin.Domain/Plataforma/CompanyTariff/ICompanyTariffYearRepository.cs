namespace Flit.Admin.Domain.Plataforma.CompanyTariff;

/// <summary>
/// Cabecera de año tarifario de compañía y flag impuesto/semaforización (HU #15292).
/// Tablas globales en <c>admin</c>. No toca <c>admin.persona_natural_tariffs</c>
/// ni inserta filas en <c>admin.transit_office_tariff_rows</c>.
/// </summary>
public interface ICompanyTariffYearRepository
{
    Task<IReadOnlyList<CompanyTariffYearItem>> ListYearsAsync(CancellationToken cancellationToken = default);

    Task<bool> YearExistsAsync(short year, CancellationToken cancellationToken = default);

    Task<CompanyTariffYearItem> CreateYearAsync(
        short year,
        Guid? createdBy,
        CancellationToken cancellationToken = default);

    Task<bool> TransitOfficeExistsAsync(Guid transitOfficeId, CancellationToken cancellationToken = default);

    Task<TransitOfficeYearSettingsItem> UpsertYearSettingsAsync(
        Guid transitOfficeId,
        short year,
        bool chargesTaxOrSemaforizacion,
        Guid? actorId,
        CancellationToken cancellationToken = default);
}
