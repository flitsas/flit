namespace Flit.Infrastructure.Persistence.Entities.Admin;

/// <summary>
/// Fila de <c>admin.carga_documentos_ocr_settings</c> — interruptor de OCR y límite de zip de la carga masiva de documentos
/// (Épica #14676, HU #15009). Global de plataforma: sin <c>TenantId</c>.
/// </summary>
internal sealed class CargaDocumentosOcrSettingsRow
{
    public Guid Id { get; set; }

    public bool OcrEnabled { get; set; }

    public int MaxZipMb { get; set; }

    public string? Reason { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }

    public string? UpdatedByName { get; set; }
}
