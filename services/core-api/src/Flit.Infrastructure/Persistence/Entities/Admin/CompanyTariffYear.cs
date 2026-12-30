namespace Flit.Infrastructure.Persistence.Entities.Admin;

/// <summary>Cabecera de año tarifario de compañía — <c>admin.company_tariff_years</c> (HU #15292).</summary>
public sealed class CompanyTariffYear
{
    public Guid Id { get; set; }

    public short Year { get; set; }

    public long RowVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
