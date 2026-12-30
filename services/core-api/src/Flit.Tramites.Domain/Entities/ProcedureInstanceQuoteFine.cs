namespace Flit.Tramites.Domain.Entities;

/// <summary>
/// Comparendo de una cotización — <c>tramites.procedure_instance_quote_fines</c> (HU #15304). La tabla no se
/// audita porque lleva el número de comparendo.
/// </summary>
public sealed class ProcedureInstanceQuoteFine
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public Guid QuoteId { get; set; }

    /// <summary>Null = sin número; se suma igual.</summary>
    public string? FineNumber { get; set; }

    /// <summary>Null = la fuente no dio un valor válido; nunca 0.</summary>
    public long? AmountCop { get; set; }

    /// <summary><c>vehicle</c>, <c>buyer</c> o <c>seller</c>.</summary>
    public string SourceKind { get; set; } = string.Empty;

    /// <summary>Siempre null: la base rechaza guardar el documento.</summary>
    public string? DocumentType { get; private set; }

    /// <summary>Siempre null: la base rechaza guardar el documento.</summary>
    public string? DocumentNumber { get; private set; }

    public long RowVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
