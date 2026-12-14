namespace Flit.Tramites.Domain.Entities.CargaDocumentos;

/// <summary>
/// Épica #14676 (HU #14997) — archivo temporal de un lote (<c>tramites.carga_documentos_files</c>). Se guarda cifrado con la
/// DEK del lote; nada se adjunta al trámite hasta confirmar (F3).
/// </summary>
public sealed class CargaDocumentosFile
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public Guid BatchId { get; set; }

    public Guid? ParentFileId { get; set; }

    /// <summary>Trámite destino; <c>null</c> = sin asignar (se resuelve en la revisión).</summary>
    public Guid? TargetInstanceId { get; set; }

    public string OriginalName { get; set; } = string.Empty;

    /// <summary>Carpeta del zip de la que salió (solo para mostrar «carpeta no seleccionada»); <c>null</c> en modo por trámite.</summary>
    public string? FolderCode { get; set; }

    public string Mimetype { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    public string Sha256 { get; set; } = string.Empty;

    /// <summary>Ubicación temporal en el almacenamiento (cifrada); <c>null</c> tras la purga.</summary>
    public string? StoragePath { get; set; }

    public bool IsZip { get; set; }

    public string AnalysisStatus { get; set; } = CargaDocumentosAnalisisEstado.Pendiente;

    public short Attempts { get; set; }

    public DateTimeOffset? LeaseUntil { get; set; }

    public string? ProposedDocTipo { get; set; }

    /// <summary>
    /// Solo lotes <c>licencias_ot</c> (DDL 220): cómo se asignó el archivo a su trámite (<see cref="CargaDocumentosAsignacion"/>);
    /// <c>null</c> = sin asignar o lote de documentos.
    /// </summary>
    public string? AssignSource { get; set; }

    /// <summary><c>nombre</c>, <c>ocr</c> o <c>manual</c>.</summary>
    public string? DocTipoSource { get; set; }

    public string OcrState { get; set; } = CargaDocumentosOcrEstado.SinPrompt;

    public bool? OcrOk { get; set; }

    /// <summary>JSON crudo del OCR (datos personales): se serializa como jsonb.</summary>
    public string? OcrData { get; set; }

    public string? OcrMessage { get; set; }

    public string? ErrorCode { get; set; }

    public bool? DecisionInclude { get; set; }

    public string? DecisionDocTipo { get; set; }

    public Guid? DecisionInstanceId { get; set; }

    public bool DecisionReplace { get; set; }

    public string ConfirmStatus { get; set; } = CargaDocumentosConfirmEstado.Pendiente;

    public string? ConfirmReasonCode { get; set; }

    public Guid? AttachmentId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public long RowVersion { get; set; }
}
