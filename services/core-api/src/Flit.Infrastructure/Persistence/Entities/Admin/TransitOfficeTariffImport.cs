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

    /// <summary><c>single_sheet</c> o <c>workbook</c> (HU #15316).</summary>
    public string SourceFormat { get; set; } = "single_sheet";

    public int SinTipoActivoCount { get; set; }

    public int VarianteCount { get; set; }

    public int ControlNoOkCount { get; set; }

    public int TipoNoReconocidoCount { get; set; }

    public int ManualUpdatedCount { get; set; }

    public int ManualRetiredCount { get; set; }

    /// <summary>Null si el archivo no trae la hoja de cobros adicionales.</summary>
    public int? AdditionalChargeCount { get; set; }

    /// <summary><c>SI</c>, <c>NO</c>, <c>POR_CONFIRMAR</c> o null si el formato no trae la marca.</summary>
    public string? FileTaxFlag { get; set; }

    /// <summary>SHA-256 del estado vigente al crear el preview; null en lotes anteriores al DDL 230.</summary>
    public string? BaseFingerprint { get; set; }

    /// <summary>Avisos del preview en JSON (<c>jsonb</c>).</summary>
    public string PreviewNotices { get; set; } = "{}";

    public DateTimeOffset? ConfirmedAt { get; set; }

    public Guid? ConfirmedBy { get; set; }

    public long RowVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
