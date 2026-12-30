namespace Flit.Admin.Domain.Plataforma.OtTariff;

/// <summary>Valores cerrados y topes de los cobros adicionales (HU #15316).</summary>
public static class OtAdditionalChargeCatalog
{
    public const string Si = "SI";
    public const string NoAplica = "NO_APLICA";
    public const string PorConfirmar = "POR_CONFIRMAR";

    public const string Fijo = "FIJO";
    public const string PorAnio = "POR_ANIO";
    public const string PorcentajeAvaluo = "PORCENTAJE_AVALUO";
    public const string SegunLiquidacion = "SEGUN_LIQUIDACION";

    /// <summary>Clase del cobro que vale para todas; en la base es un <c>NULL</c>.</summary>
    public const string TodasLasClases = "TODAS";

    /// <summary>Cobros vigentes por organismo × año (C-1), en el archivo y a mano.</summary>
    public const int MaxCharges = 200;
    public const int MaxConceptLength = 120;
    public const int MaxProceduresLength = 300;
    public const int MaxObservationLength = 500;

    /// <summary>Decimales de la tasa: es una fracción, 0.01 = 1 %.</summary>
    public const int RateDecimals = 6;

    public static readonly IReadOnlySet<string> AppliesValues =
        new HashSet<string>(StringComparer.Ordinal) { Si, NoAplica, PorConfirmar };

    public static readonly IReadOnlySet<string> ValueTypes =
        new HashSet<string>(StringComparer.Ordinal) { Fijo, PorAnio, PorcentajeAvaluo, SegunLiquidacion };
}

/// <summary>Cobro leído de la hoja «Cobros adicionales».</summary>
public sealed class OtTariffParsedCharge
{
    public int SourceRow { get; init; }

    public required string Concept { get; init; }

    public required string Applies { get; init; }

    public string ProceduresText { get; init; } = string.Empty;

    /// <summary><c>TODAS</c> o el código de la clase.</summary>
    public string VehicleClassCode { get; init; } = OtAdditionalChargeCatalog.TodasLasClases;

    public required string ValueType { get; init; }

    public long? AmountCop { get; init; }

    public decimal? Rate { get; init; }

    public string? Observation { get; init; }
}

/// <summary>Datos de un cobro ya validados y normalizados, listos para guardarse.</summary>
public sealed record OtAdditionalChargeDraft
{
    public required string Concept { get; init; }

    public required string Applies { get; init; }

    public string ProceduresText { get; init; } = string.Empty;

    /// <summary>Null = todas las clases.</summary>
    public Guid? VehicleTariffClassId { get; init; }

    public required string ValueType { get; init; }

    public long? AmountCop { get; init; }

    public decimal? Rate { get; init; }

    public string? Observation { get; init; }

    public OtAdditionalChargeKey Key => OtAdditionalChargeKey.Create(Concept, ProceduresText, VehicleTariffClassId);
}

/// <summary>
/// Identidad de un cobro dentro de un organismo y año, igual a la del índice único
/// <c>uq_transit_office_additional_charges_current</c>.
/// </summary>
public readonly record struct OtAdditionalChargeKey(string ConceptNormalized, string ProceduresText, Guid? ClassId)
{
    private const string Withholding = "RETENCION EN LA FUENTE";

    public static OtAdditionalChargeKey Create(string concept, string proceduresText, Guid? classId)
    {
        ArgumentNullException.ThrowIfNull(proceduresText);
        return new(Normalize(concept), proceduresText.ToUpperInvariant(), classId);
    }

    /// <summary>Mayúsculas, sin tildes ni espacios repetidos.</summary>
    public static string Normalize(string? concept) =>
        VehicleTariff.VehicleTariffClassText.Normalize(OtTariffText.SingleSpaced(concept));

    /// <summary>La retención la calcula el motor: no se guarda como cobro.</summary>
    public static bool IsWithholding(string? concept) =>
        Normalize(concept).StartsWith(Withholding, StringComparison.Ordinal);
}

/// <summary>Cobro guardado, con el código de su clase.</summary>
public sealed class OtAdditionalChargeItem
{
    public Guid Id { get; init; }

    public Guid TransitOfficeId { get; init; }

    public short Year { get; init; }

    public required OtAdditionalChargeDraft Data { get; init; }

    public string VehicleClassCode { get; init; } = OtAdditionalChargeCatalog.TodasLasClases;

    public string Origin { get; init; } = OtTariffOrigins.Import;

    public DateTimeOffset? UpdatedAt { get; init; }

    public long RowVersion { get; init; }
}
