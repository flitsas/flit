namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>Códigos de aviso del preview (<c>warnings[].code</c>).</summary>
public static class OtTariffWarningCodes
{
    public const string ConceptoVacio = "CONCEPTO_VACIO";
    public const string OtrosServiciosOmitidos = "OTROS_SERVICIOS_OMITIDOS";
    public const string RetencionOmitida = "RETENCION_OMITIDA";
    public const string CobrosSinHoja = "COBROS_SIN_HOJA";
    public const string CobroSinValor = "COBRO_SIN_VALOR";
    public const string ImpuestoPorConfirmar = "IMPUESTO_POR_CONFIRMAR";
}

/// <summary>
/// Lo que la vista previa avisó. Se guarda con el lote (<c>preview_notices</c>) para que un lote retomado
/// o confirmado muestre lo mismo. Los nombres son los del contrato.
/// </summary>
public sealed record OtTariffPreviewNotices
{
    public OtTariffControlCounts ControlCounts { get; init; } = new(0, 0, 0, 0, 0);

    public OtTariffTaxFlag TaxFlag { get; init; } = new(null, false, false);

    /// <summary>Máximo <see cref="OtTariffTemplateCatalog.MaxUnrecognizedTypes"/>, de más filas a menos.</summary>
    public IReadOnlyList<OtTariffUnrecognizedType> UnrecognizedTypes { get; init; } = [];

    public bool UnrecognizedTypesTruncated { get; init; }

    /// <summary>Máximo <see cref="OtTariffTemplateCatalog.MaxManualChanges"/>.</summary>
    public IReadOnlyList<OtTariffManualChange> ManualChanges { get; init; } = [];

    public bool ManualChangesTruncated { get; init; }

    public IReadOnlyList<OtTariffWarning> Warnings { get; init; } = [];
}

public sealed record OtTariffControlCounts(int Ok, int SinDesglose, int TotalEnCero, int FaltaTotal, int Revisar);

/// <summary><c>FileValue</c>: SI, NO, POR_CONFIRMAR o null si el formato no trae la marca.</summary>
public sealed record OtTariffTaxFlag(string? FileValue, bool CurrentValue, bool WillChange);

public sealed record OtTariffUnrecognizedType(string Value, int RowCount);

public sealed record OtTariffWarning(string Code, int Count);

/// <summary>Fila o cobro hecho o editado a mano que el archivo cambia (<c>update</c>) o retira (<c>retire</c>).</summary>
public sealed record OtTariffManualChange(
    string Kind,
    Guid Id,
    string Action,
    string Origin,
    string Label,
    IReadOnlyList<string> ChangedFields,
    long? CurrentTotalCop,
    long? NewTotalCop,
    decimal? CurrentRate,
    decimal? NewRate);
