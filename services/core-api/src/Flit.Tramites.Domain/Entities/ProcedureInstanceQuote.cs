namespace Flit.Tramites.Domain.Entities;

/// <summary>
/// Cotización guardada de un trámite — <c>tramites.procedure_instance_quotes</c> (HU #15304). Una vigente por
/// trámite; recotizar inserta otra. Se audita completa: nunca lleva placa, VIN, documento ni nombre.
/// </summary>
public sealed class ProcedureInstanceQuote
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public Guid ProcedureInstanceId { get; set; }

    /// <summary>Año de America/Bogota al cotizar; puede no tener cabecera en el tarifario.</summary>
    public short TariffYear { get; set; }

    public DateTimeOffset QuotedAt { get; set; }

    public Guid? QuotedBy { get; set; }

    public long TotalCop { get; set; }

    public long? OrganismAmountCop { get; set; }

    public bool IsCurrent { get; set; } = true;

    /// <summary>La pone y la quita un disparador de la base cuando el trámite sale de borrador o vuelve a él.</summary>
    public DateTimeOffset? FrozenAt { get; set; }

    public string? RuntClass { get; set; }

    public Guid? VehicleTariffClassId { get; set; }

    public Guid? TransitOfficeId { get; set; }

    public long? AppraisalCop { get; set; }

    /// <summary>Copia de la venta al cotizar; no sustituye al valor comercial del trámite.</summary>
    public long? SaleCop { get; set; }

    public bool SaleBelowAppraisal { get; set; }

    public bool ChargesTaxOrSemaforizacion { get; set; }

    /// <summary>Siempre null: un hash de placa o documento se revierte por fuerza bruta.</summary>
    public string? InputsFingerprint { get; set; }

    public long RowVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }

    public ICollection<ProcedureInstanceQuoteLine> Lines { get; } = new List<ProcedureInstanceQuoteLine>();

    public ICollection<ProcedureInstanceQuoteFine> Fines { get; } = new List<ProcedureInstanceQuoteFine>();
}
