using Flit.Admin.Domain.Plataforma.OtTariff;

namespace Flit.Admin.Application.Plataforma.OtTariff;

public record OtTariffImportResponse
{
    public Guid Id { get; init; }

    public Guid ImportId { get; init; }

    public Guid TransitOfficeId { get; init; }

    public short Year { get; init; }

    public string SourceFilename { get; init; } = string.Empty;

    public string SourceTitle { get; init; } = string.Empty;

    public string SourceOfficeCode { get; init; } = string.Empty;

    /// <summary><c>single_sheet</c> o <c>workbook</c>.</summary>
    public string SourceFormat { get; init; } = string.Empty;

    public string Status { get; init; } = string.Empty;

    public int RowCount { get; init; }

    public int InsertedCount { get; init; }

    public int UpdatedCount { get; init; }

    public int RetiredCount { get; init; }

    public int SinTipoActivoCount { get; init; }

    public int VarianteCount { get; init; }

    public int ControlNoOkCount { get; init; }

    public int TipoNoReconocidoCount { get; init; }

    public int ManualUpdatedCount { get; init; }

    public int ManualRetiredCount { get; init; }

    /// <summary>Null si el archivo no trae la hoja de cobros adicionales.</summary>
    public int? AdditionalChargeCount { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? ConfirmedAt { get; init; }

    /// <summary>Vista previa que ya no se puede confirmar porque el tarifario cambió.</summary>
    public bool IsStale { get; init; }
}

/// <summary>El lote más lo que avisó su vista previa y los cobros que trae el archivo.</summary>
public sealed record OtTariffImportDetail : OtTariffImportResponse
{
    public OtTariffImportDetail(
        OtTariffImportResponse import,
        OtTariffPreviewNotices notices,
        IReadOnlyList<OtTariffImportCharge>? additionalCharges)
        : base(import)
    {
        ArgumentNullException.ThrowIfNull(notices);

        ControlCounts = notices.ControlCounts;
        TaxFlag = notices.TaxFlag;
        UnrecognizedTypes = notices.UnrecognizedTypes;
        UnrecognizedTypesTruncated = notices.UnrecognizedTypesTruncated;
        ManualChanges = notices.ManualChanges;
        ManualChangesTruncated = notices.ManualChangesTruncated;
        Warnings = notices.Warnings;
        AdditionalCharges = additionalCharges;
    }

    public OtTariffControlCounts ControlCounts { get; }

    public OtTariffTaxFlag TaxFlag { get; }

    public IReadOnlyList<OtTariffUnrecognizedType> UnrecognizedTypes { get; }

    public bool UnrecognizedTypesTruncated { get; }

    public IReadOnlyList<OtTariffManualChange> ManualChanges { get; }

    public bool ManualChangesTruncated { get; }

    public IReadOnlyList<OtTariffWarning> Warnings { get; }

    public IReadOnlyList<OtTariffImportCharge>? AdditionalCharges { get; }
}

/// <summary>Cobro adicional tal como lo trae el archivo.</summary>
public sealed record OtTariffImportCharge(
    string Concept,
    string Applies,
    string ProceduresText,
    string VehicleClassCode,
    string ValueType,
    long? AmountCop,
    decimal? Rate,
    string? Observation,
    bool IsNotice)
{
    internal static OtTariffImportCharge From(OtAdditionalChargeItem item) =>
        new(
            item.Data.Concept,
            item.Data.Applies,
            item.Data.ProceduresText,
            item.VehicleClassCode,
            item.Data.ValueType,
            item.Data.AmountCop,
            item.Data.Rate,
            item.Data.Observation,
            item.Data.Applies != OtAdditionalChargeCatalog.NoAplica);
}

public sealed record OtTariffImportListResponse(IReadOnlyList<OtTariffImportResponse> Items);

public static class OtTariffImportErrors
{
    public const string AnioInvalido = "anio_invalido";
    public const string AnioNoEncontrado = "anio_no_encontrado";
    public const string AnioNoCoincide = "anio_no_coincide";
    public const string OrganismoNoEncontrado = "organismo_no_encontrado";
    public const string ImportacionNoEncontrada = "importacion_no_encontrada";
    public const string ArchivoRequerido = "archivo_requerido";
    public const string ArchivoInvalido = "archivo_invalido";
    public const string CodigoOtNoCoincide = "codigo_ot_no_coincide";
    public const string ImportacionNoPendiente = "importacion_no_pendiente";
    public const string GranoDuplicado = "grano_duplicado";
    public const string ClaseDesconocida = "clase_desconocida";
    public const string CodigoTramiteDesconocido = "codigo_tramite_desconocido";
    public const string CeldaInvalida = "celda_invalida";
    public const string TipoFlitDuplicado = "tipo_flit_duplicado";
    public const string CobroDuplicado = "cobro_duplicado";
    public const string LimiteFilas = "limite_filas";
    public const string ArchivoSinFilas = "archivo_sin_filas";
    public const string ConflictoConcurrencia = "conflicto_concurrencia";
    public const string LoteObsoleto = "lote_obsoleto";
    public const string ImportacionReemplazada = "importacion_reemplazada";
}
