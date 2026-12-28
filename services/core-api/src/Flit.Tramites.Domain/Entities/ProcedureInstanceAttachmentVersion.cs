namespace Flit.Tramites.Domain.Entities;

/// <summary>
/// HU #15249 (ADR-0105) — versión anterior de un adjunto reemplazado por el Super Admin, guardada en el almacén reservado
/// <c>tramites.procedure_instance_attachment_versions</c>. Solo inserción: la base rechaza <c>UPDATE</c> y <c>DELETE</c>.
/// No es un adjunto del trámite: ninguna lectura de <see cref="ProcedureInstance.Attachments"/> la ve.
/// </summary>
public sealed class ProcedureInstanceAttachmentVersion
{
    /// <summary>El mismo id que tenía el adjunto original.</summary>
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ProcedureInstanceId { get; init; }
    public string Tipo { get; init; } = string.Empty;
    public string Filename { get; init; } = string.Empty;
    public string Mimetype { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public string Sha256 { get; init; } = string.Empty;
    public string StoragePath { get; init; } = string.Empty;
    public string Source { get; init; } = "user";
    public string? Provider { get; init; }
    public string? OcrStatus { get; init; }
    public string? OcrReason { get; init; }
    public DateTimeOffset UploadedAt { get; init; }
    public Guid? UploadedBy { get; init; }
    public DateTimeOffset ReplacedAt { get; init; }
    public Guid? ReplacedBy { get; init; }
    public string Motivo { get; init; } = string.Empty;
    public Guid? ReplacementAttachmentId { get; init; }

    /// <summary>
    /// Copia el adjunto reemplazado con los datos del reemplazo. El binario es el mismo (misma ruta). Sin
    /// <paramref name="replacementAttachmentId"/> es un retiro sin reemplazo (HU #15250).
    /// </summary>
    public static ProcedureInstanceAttachmentVersion From(
        ProcedureInstanceAttachment anterior,
        Guid? replacementAttachmentId,
        string motivo,
        DateTimeOffset replacedAt,
        Guid? replacedBy)
    {
        ArgumentNullException.ThrowIfNull(anterior);
        ArgumentException.ThrowIfNullOrWhiteSpace(motivo);
        return new ProcedureInstanceAttachmentVersion
        {
            Id = anterior.Id,
            TenantId = anterior.TenantId,
            ProcedureInstanceId = anterior.ProcedureInstanceId,
            Tipo = anterior.Tipo,
            Filename = anterior.Filename,
            Mimetype = anterior.Mimetype,
            SizeBytes = anterior.SizeBytes,
            Sha256 = anterior.Sha256,
            StoragePath = anterior.StoragePath,
            Source = anterior.Source,
            Provider = anterior.Provider,
            OcrStatus = anterior.OcrStatus,
            OcrReason = anterior.OcrReason,
            UploadedAt = anterior.UploadedAt,
            UploadedBy = anterior.UploadedBy,
            ReplacedAt = replacedAt,
            ReplacedBy = replacedBy,
            Motivo = motivo,
            ReplacementAttachmentId = replacementAttachmentId,
        };
    }
}
