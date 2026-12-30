namespace Flit.Infrastructure.Persistence.Entities.Admin;

/// <summary>Fila de plantilla de 21 columnas — <c>admin.transit_office_tariff_rows</c> (HU #15293).</summary>
public sealed class TransitOfficeTariffRow
{
    public Guid Id { get; set; }

    public short TariffYear { get; set; }

    public Guid TransitOfficeId { get; set; }

    public Guid? ImportId { get; set; }

    public string TemplateProcedureCode { get; set; } = string.Empty;

    public string? ProcedureName { get; set; }

    public string Variant { get; set; } = string.Empty;

    public Guid VehicleTariffClassId { get; set; }

    public string? DocumentName { get; set; }

    public string FlitTypeRaw { get; set; } = string.Empty;

    public Guid? ProcedureTypeId { get; set; }

    public long? OrganismRightsCop { get; set; }

    public long? MinistryRightsCop { get; set; }

    public long? RuntRightsCop { get; set; }

    public long? CuplCop { get; set; }

    public long? LicenseOrPlateCop { get; set; }

    public long? PlateSpeciesCop { get; set; }

    public long? PlateIssueCop { get; set; }

    public long? ProvisionalPermitCop { get; set; }

    public long? TaxiStickersCop { get; set; }

    public long? OperationCardCop { get; set; }

    public long? TotalCop { get; set; }

    public long? ConceptsSumCop { get; set; }

    public string ControlStatus { get; set; } = string.Empty;

    public string? SourcePage { get; set; }

    public string? Observation { get; set; }

    /// <summary><c>import</c>, <c>manual</c> o <c>import_edited</c> (HU #15316).</summary>
    public string Origin { get; set; } = "import";

    public bool IsCurrent { get; set; }

    /// <summary>Momento en que dejó de ser vigente; distingue una fila retirada de una de preview.</summary>
    public DateTimeOffset? RetiredAt { get; set; }

    public Guid? RetiredBy { get; set; }

    /// <summary>Lote que la retiró o reemplazó; null si el retiro fue manual.</summary>
    public Guid? RetiredByImportId { get; set; }

    public long RowVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
