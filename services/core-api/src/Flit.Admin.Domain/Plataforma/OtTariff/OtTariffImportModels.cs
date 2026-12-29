namespace Flit.Admin.Domain.Plataforma.OtTariff;

public sealed class OtTariffParsedRow
{
    public required string TemplateProcedureCode { get; init; }

    public string? ProcedureName { get; init; }

    public required string Variant { get; init; }

    public required string VehicleClassCode { get; init; }

    public string? DocumentName { get; init; }

    public required string FlitTypeRaw { get; init; }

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

    public required string ControlStatus { get; init; }

    public string? SourcePage { get; init; }

    public string? Observation { get; init; }
}

public sealed class OtTariffParseResult
{
    public bool Succeeded { get; init; }

    public string? Error { get; init; }

    public string Title { get; init; } = string.Empty;

    public string OfficeName { get; init; } = string.Empty;

    public short Year { get; init; }

    public string OfficeCode { get; init; } = string.Empty;

    public IReadOnlyList<OtTariffParsedRow> Rows { get; init; } = [];

    public static OtTariffParseResult Rejected(string error) => new() { Succeeded = false, Error = error };

    public static OtTariffParseResult Ok(
        string title,
        string officeName,
        short year,
        string officeCode,
        IReadOnlyList<OtTariffParsedRow> rows) =>
        new()
        {
            Succeeded = true,
            Title = title,
            OfficeName = officeName,
            Year = year,
            OfficeCode = officeCode,
            Rows = rows,
        };
}

public sealed class OtTariffImportItem
{
    public Guid Id { get; init; }

    public Guid TransitOfficeId { get; init; }

    public short Year { get; init; }

    public string SourceFilename { get; init; } = string.Empty;

    public string SourceTitle { get; init; } = string.Empty;

    public string SourceOfficeCode { get; init; } = string.Empty;

    public string Status { get; init; } = string.Empty;

    public int RowCount { get; init; }

    public int InsertedCount { get; init; }

    public int UpdatedCount { get; init; }

    public int RetiredCount { get; init; }

    public int SinTipoActivoCount { get; init; }

    public int VarianteCount { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? ConfirmedAt { get; init; }
}

public sealed class OtTariffRowDraft
{
    public required OtTariffParsedRow Parsed { get; init; }

    public required Guid VehicleTariffClassId { get; init; }

    public Guid? ProcedureTypeId { get; init; }
}
