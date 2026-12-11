namespace Flit.Tramites.Domain.Entities.CargaDocumentos;

/// <summary>
/// Épica #14676 — parámetros del motor (<c>tramites.carga_documentos_settings</c>, fila única global). NO guarda el límite del zip
/// ni el interruptor de OCR: esos viven en <c>admin.carga_documentos_ocr_settings</c> (HU #15009).
/// </summary>
public sealed class CargaDocumentosSettings
{
    public Guid Id { get; set; }

    public int MaxTramitesPerBatch { get; set; } = 100;

    public int MaxFilesPerBatch { get; set; } = 600;

    public int MaxTotalMb { get; set; } = 600;

    public short ItemSlots { get; set; } = 2;

    public int ItemTimeoutSeconds { get; set; } = 180;

    public int ItemLeaseSeconds { get; set; } = 420;

    public short MaxItemAttempts { get; set; } = 2;

    public int RetentionHours { get; set; } = 24;

    public int InactivityExpiryDays { get; set; } = 7;

    public long MaxTotalBytes => MaxTotalMb * 1024L * 1024L;

    /// <summary>Valores por defecto cuando la fila aún no existe (coinciden con los DEFAULT del DDL 217).</summary>
    public static CargaDocumentosSettings Default => new();
}
