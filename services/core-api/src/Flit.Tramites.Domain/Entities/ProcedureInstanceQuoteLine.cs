namespace Flit.Tramites.Domain.Entities;

/// <summary>
/// Rubro de una cotización — <c>tramites.procedure_instance_quote_lines</c> (HU #15304). Uno por concepto.
/// Se audita completa: ningún campo lleva datos personales.
/// </summary>
public sealed class ProcedureInstanceQuoteLine
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public Guid QuoteId { get; set; }

    /// <summary><c>organism</c>, <c>retention</c>, <c>flit_service</c>, <c>soat</c> o <c>fines</c>.</summary>
    public string Concept { get; set; } = string.Empty;

    /// <summary><c>calculated</c>, <c>unavailable</c> o <c>not_applicable</c>.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Solo con <c>calculated</c>.</summary>
    public long? AmountCop { get; set; }

    public string Label { get; set; } = string.Empty;

    /// <summary>Motivo; obligatorio si el rubro no está calculado y null si lo está.</summary>
    public string? ReasonCode { get; set; }

    public string? Warning { get; set; }

    public string? SourceRef { get; set; }

    /// <summary>Objeto JSON con el desglose, hasta 256 KiB.</summary>
    public string Detail { get; set; } = "{}";

    public short SortOrder { get; set; }

    public long RowVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
