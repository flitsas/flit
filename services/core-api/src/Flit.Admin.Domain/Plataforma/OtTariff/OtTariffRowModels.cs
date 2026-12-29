namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>Fila vigente del tarifario OT para Super Admin (21 columnas + CONTROL).</summary>
public sealed class OtTariffRowItem
{
    public Guid Id { get; init; }

    public Guid TransitOfficeId { get; init; }

    public short Year { get; init; }

    public string TemplateProcedureCode { get; init; } = string.Empty;

    public string? ProcedureName { get; init; }

    public string Variant { get; init; } = string.Empty;

    public Guid VehicleTariffClassId { get; init; }

    public string VehicleClassCode { get; init; } = string.Empty;

    public string? DocumentName { get; init; }

    public string FlitTypeRaw { get; init; } = string.Empty;

    public Guid? ProcedureTypeId { get; init; }

    public long? OrganismRightsCop { get; init; }

    public long? MinistryRightsCop { get; init; }

    public long? RuntRightsCop { get; init; }

    public long? CuplCop { get; init; }

    public long? LicenseOrPlateCop { get; init; }

    public long? PlateSpeciesCop { get; init; }

    public long? PlateIssueCop { get; init; }

    public long? ProvisionalPermitCop { get; init; }

    public long? TaxiStickersCop { get; init; }

    public long? OperationCardCop { get; init; }

    public long? TotalCop { get; init; }

    public long? ConceptsSumCop { get; init; }

    public string ControlStatus { get; init; } = string.Empty;

    public string? SourcePage { get; init; }

    public string? Observation { get; init; }

    public long RowVersion { get; init; }
}

public sealed class OtTariffYearRows
{
    public Guid TransitOfficeId { get; init; }

    public short Year { get; init; }

    public bool ChargesTaxOrSemaforizacion { get; init; }

    public IReadOnlyList<OtTariffRowItem> Items { get; init; } = [];
}
