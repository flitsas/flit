namespace Flit.Admin.Domain.Plataforma.OtTariff;

public sealed class OtTariffParsedRow
{
    /// <summary>Número de fila en el Excel, para ubicar los rechazos.</summary>
    public int SourceRow { get; init; }

    public required string TemplateProcedureCode { get; init; }

    /// <summary>Si el archivo no lo trae, se completa con el del catálogo.</summary>
    public string? ProcedureName { get; set; }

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

    /// <summary>La calcula <see cref="OtTariffControl"/>, como <see cref="ControlStatus"/>.</summary>
    public long? ConceptsSumCop { get; set; }

    public string ControlStatus { get; set; } = string.Empty;

    public string? SourcePage { get; init; }

    public string? Observation { get; init; }

    /// <summary>Los diez conceptos, en el orden de la plantilla.</summary>
    public IEnumerable<long?> Concepts() =>
    [
        OrganismRightsCop, MinistryRightsCop, RuntRightsCop, CuplCop, LicenseOrPlateCop,
        PlateSpeciesCop, PlateIssueCop, ProvisionalPermitCop, TaxiStickersCop, OperationCardCop,
    ];
}

/// <summary>Ubicación y motivo de una celda rechazada. Nunca lleva el contenido de la celda (SP-17).</summary>
public sealed record OtTariffCellIssue(string Sheet, int Row, string Column, string Reason);

public sealed class OtTariffParseResult
{
    public bool Succeeded { get; init; }

    public string? Error { get; init; }

    public string Title { get; init; } = string.Empty;

    public short Year { get; init; }

    public string OfficeCode { get; init; } = string.Empty;

    public IReadOnlyList<OtTariffParsedRow> Rows { get; init; } = [];

    /// <summary><c>single_sheet</c> o <c>workbook</c> (con hoja Organismo).</summary>
    public string SourceFormat { get; init; } = OtTariffTemplateCatalog.SingleSheet;

    /// <summary>Marca de impuesto de la hoja Organismo; null si el formato no la trae.</summary>
    public string? TaxFlag { get; init; }

    /// <summary>Cobros adicionales; null si el archivo no trae la hoja.</summary>
    public IReadOnlyList<OtTariffParsedCharge>? Charges { get; init; }

    /// <summary>Conceptos en blanco que se leen como NO APLICA.</summary>
    public int EmptyConceptCount { get; init; }

    /// <summary>Filas de «Otros servicios», que no se importan.</summary>
    public int OmittedServiceCount { get; init; }

    /// <summary>Filas de retención en la fuente, que no se importan.</summary>
    public int OmittedRetentionCount { get; init; }

    /// <summary>Celdas rechazadas; como máximo <see cref="OtTariffTemplateCatalog.MaxCellIssues"/>.</summary>
    public IReadOnlyList<OtTariffCellIssue> Issues { get; init; } = [];

    public static OtTariffParseResult Rejected(
        string error,
        string sourceFormat = OtTariffTemplateCatalog.SingleSheet,
        IReadOnlyList<OtTariffCellIssue>? issues = null) =>
        new() { Succeeded = false, Error = error, SourceFormat = sourceFormat, Issues = issues ?? [] };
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

    /// <summary>Filas con CONTROL distinto de OK, incluido SIN DESGLOSE, que es válido.</summary>
    public int ControlNoOkCount { get; init; }

    /// <summary>Filas cuyo TIPO EN FLIT no existe o está inactivo: se cargan y no cotizan.</summary>
    public int TipoNoReconocidoCount { get; init; }

    /// <summary>Filas y cobros hechos o editados a mano que el archivo cambia.</summary>
    public int ManualUpdatedCount { get; init; }

    /// <summary>Filas y cobros hechos o editados a mano que el archivo retira.</summary>
    public int ManualRetiredCount { get; init; }

    /// <summary>Null si el archivo no trae la hoja de cobros adicionales.</summary>
    public int? AdditionalChargeCount { get; init; }

    public string SourceFormat { get; init; } = OtTariffTemplateCatalog.SingleSheet;

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? ConfirmedAt { get; init; }

    /// <summary>Vista previa cuyo tarifario de partida ya cambió: no se puede confirmar.</summary>
    public bool IsStale { get; init; }
}

public sealed class OtTariffRowDraft
{
    public required OtTariffParsedRow Parsed { get; init; }

    public required Guid VehicleTariffClassId { get; init; }

    public Guid? ProcedureTypeId { get; init; }

    /// <summary>Lo que identifica una fila vigente dentro del organismo × año.</summary>
    public (string Code, string Variant, Guid ClassId) Grain =>
        (Parsed.TemplateProcedureCode, Parsed.Variant, VehicleTariffClassId);
}

/// <summary>Lote ya validado, listo para guardarse como vista previa.</summary>
public sealed class OtTariffPreviewDraft
{
    public required string Filename { get; init; }

    public required OtTariffParseResult Parsed { get; init; }

    public required IReadOnlyList<OtTariffRowDraft> Rows { get; init; }

    public required IReadOnlyList<OtAdditionalChargeDraft> Charges { get; init; }

    public required IReadOnlyList<OtTariffUnrecognizedType> UnrecognizedTypes { get; init; }
}

/// <summary>Lote con lo que se avisó en su vista previa.</summary>
public sealed record OtTariffImportDetailItem(
    OtTariffImportItem Import,
    OtTariffPreviewNotices Notices,
    IReadOnlyList<OtAdditionalChargeItem>? AdditionalCharges);
