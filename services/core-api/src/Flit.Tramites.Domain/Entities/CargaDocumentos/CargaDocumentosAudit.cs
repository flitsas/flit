namespace Flit.Tramites.Domain.Entities.CargaDocumentos;

/// <summary>Épica #14676 — traza append-only del lote (<c>tramites.carga_documentos_audit</c>). <c>Detail</c> (jsonb) sin datos personales.</summary>
public sealed class CargaDocumentosAudit
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public Guid BatchId { get; set; }

    /// <summary>Uno de <see cref="CargaDocumentosAuditEvento"/>.</summary>
    public string Event { get; set; } = string.Empty;

    public Guid? ActorUserId { get; set; }

    public string? Detail { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
