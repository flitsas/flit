namespace Flit.Tramites.Domain.Entities;

/// <summary>
/// Factura del organismo comparada con el rubro cotizado — <c>tramites.procedure_instance_quote_reconciliations</c>
/// (HU #15312). Es historial: la base solo deja apagar <see cref="IsCurrent"/>. La columna <c>note</c> no se usa.
/// </summary>
public sealed class ProcedureInstanceQuoteReconciliation
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public Guid ProcedureInstanceId { get; set; }

    /// <summary>La cotización vigente al registrar. Si después se recotiza, esta conciliación deja de ser comparable.</summary>
    public Guid QuoteId { get; set; }

    public long InvoiceAmountCop { get; set; }

    /// <summary>Copia del rubro organismo de la cotización, no de su total.</summary>
    public long QuotedOrganismAmountCop { get; set; }

    /// <summary>Factura menos rubro: positiva si la factura cobró más.</summary>
    public long DifferenceCop { get; set; }

    public bool IsCurrent { get; set; } = true;

    public DateTimeOffset ReconciledAt { get; set; }

    public Guid ReconciledBy { get; set; }

    public long RowVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    /// <summary>Quien registró la que la reemplazó.</summary>
    public Guid? UpdatedBy { get; set; }
}
