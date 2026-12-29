namespace Flit.Infrastructure.Persistence.Entities.Admin;

/// <summary>
/// Cobro adicional del organismo — <c>admin.transit_office_additional_charges</c> (HU #15316).
/// Se muestra como aviso y no suma en el total (D-3).
/// </summary>
public sealed class TransitOfficeAdditionalCharge
{
    public Guid Id { get; set; }

    public short TariffYear { get; set; }

    public Guid TransitOfficeId { get; set; }

    public Guid? ImportId { get; set; }

    public string Concept { get; set; } = string.Empty;

    /// <summary>Concepto en mayúsculas, sin tildes ni espacios repetidos; forma parte del índice único.</summary>
    public string ConceptNormalized { get; set; } = string.Empty;

    /// <summary><c>SI</c>, <c>NO_APLICA</c> o <c>POR_CONFIRMAR</c>.</summary>
    public string Applies { get; set; } = string.Empty;

    public string ProceduresText { get; set; } = string.Empty;

    /// <summary>Null = todas las clases.</summary>
    public Guid? VehicleTariffClassId { get; set; }

    /// <summary><c>FIJO</c>, <c>POR_ANIO</c>, <c>PORCENTAJE_AVALUO</c> o <c>SEGUN_LIQUIDACION</c>.</summary>
    public string ValueType { get; set; } = string.Empty;

    public long? AmountCop { get; set; }

    /// <summary>Fracción sobre el avalúo: 0.01 = 1 %.</summary>
    public decimal? Rate { get; set; }

    public string? Observation { get; set; }

    /// <summary><c>import</c>, <c>manual</c> o <c>import_edited</c>.</summary>
    public string Origin { get; set; } = "import";

    public bool IsCurrent { get; set; }

    public DateTimeOffset? RetiredAt { get; set; }

    public Guid? RetiredBy { get; set; }

    public Guid? RetiredByImportId { get; set; }

    public long RowVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
