namespace Flit.Admin.Domain.Plataforma.CompanyTariff;

public sealed class CompanyTariffYearItem
{
    public Guid Id { get; init; }

    public short Year { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}

public sealed class TransitOfficeYearSettingsItem
{
    public Guid Id { get; init; }

    public Guid TransitOfficeId { get; init; }

    public short Year { get; init; }

    public bool ChargesTaxOrSemaforizacion { get; init; }
}
