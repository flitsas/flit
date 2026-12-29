namespace Flit.Infrastructure.Persistence.Entities.Admin;

/// <summary>Lote de carga de plantilla OT — <c>admin.transit_office_tariff_imports</c> (HU #15293).</summary>
public sealed class TransitOfficeTariffImport
{
    public Guid Id { get; set; }

    public short TariffYear { get; set; }

    public Guid TransitOfficeId { get; set; }

    public string SourceFilename { get; set; } = string.Empty;

    public string SourceTitle { get; set; } = string.Empty;

    public string SourceOfficeCode { get; set; } = string.Empty;

    public string Status { get; set; } = "preview";

    public int RowCount { get; set; }

    public int InsertedCount { get; set; }

    public int UpdatedCount { get; set; }

    public int RetiredCount { get; set; }

    public DateTimeOffset? ConfirmedAt { get; set; }

    public Guid? ConfirmedBy { get; set; }

    public long RowVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
