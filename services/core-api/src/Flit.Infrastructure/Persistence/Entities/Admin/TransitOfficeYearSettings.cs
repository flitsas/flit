namespace Flit.Infrastructure.Persistence.Entities.Admin;

/// <summary>
/// Flag impuesto/semaforización por organismo × año — <c>admin.transit_office_year_settings</c> (HU #15292).
/// </summary>
public sealed class TransitOfficeYearSettings
{
    public Guid Id { get; set; }

    public short TariffYear { get; set; }

    public Guid TransitOfficeId { get; set; }

    public bool ChargesTaxOrSemaforizacion { get; set; }

    public long RowVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
