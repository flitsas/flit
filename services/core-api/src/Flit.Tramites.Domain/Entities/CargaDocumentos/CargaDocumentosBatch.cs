namespace Flit.Tramites.Domain.Entities.CargaDocumentos;

/// <summary>
/// Épica #14676 (HU #14997, ADR-0100) — cabecera de un lote de carga masiva de documentos entre trámites
/// (<c>tramites.carga_documentos_batches</c>, DDL 217). Una compañía, un principal, un canal. Los CHECK, la unicidad por
/// idempotencia y el «un lote activo por principal» los garantiza la base; el modelo no los repite.
/// </summary>
public sealed class CargaDocumentosBatch
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    /// <summary>Usuario solicitante (dueño del lote); <c>null</c> cuando el principal no es un usuario.</summary>
    public Guid? RequestedByUserId { get; set; }

    public string? RequestedRoleCode { get; set; }

    /// <summary>Canal de origen (catálogo de <c>procedure_instances.channel</c>); hoy solo <c>tramites</c>.</summary>
    public string Channel { get; set; } = "tramites";

    /// <summary><c>usuario</c> hoy; <c>integracion_ict</c>, <c>buzon_correo</c>, <c>formulario</c> a futuro.</summary>
    public string PrincipalType { get; set; } = "usuario";

    /// <summary>Id del usuario/integración/buzón: base del «un lote activo por principal».</summary>
    public Guid PrincipalKey { get; set; }

    public string ConfirmationMode { get; set; } = CargaDocumentosConfirmacion.Manual;

    public string? IdempotencyKey { get; set; }

    public string? RequestHash { get; set; }

    public DateTimeOffset? ResultNotifiedAt { get; set; }

    /// <summary>
    /// Uno de <see cref="CargaDocumentosTipoLote"/> (DDL 220, ADR-0100 adenda LT del OT): <c>documentos</c> (lote de la compañía,
    /// por defecto) o <c>licencias_ot</c> (Licencias de Tránsito que el OT adjunta a trámites Entregados/Aprobados).
    /// </summary>
    public string Kind { get; set; } = CargaDocumentosTipoLote.Documentos;

    /// <summary>Uno de <see cref="CargaDocumentosOrigen"/>.</summary>
    public string Origin { get; set; } = CargaDocumentosOrigen.PorTramite;

    /// <summary>Uno de <see cref="CargaDocumentosLoteEstado"/>.</summary>
    public string Status { get; set; } = CargaDocumentosLoteEstado.Subiendo;

    /// <summary>Valor del interruptor de OCR al crear el lote; no cambia después.</summary>
    public bool OcrApplied { get; set; }

    public int TotalTramites { get; set; }

    public int FilesCount { get; set; }

    public int AnalyzedCount { get; set; }

    public int ErrorCount { get; set; }

    public int ConfirmedCount { get; set; }

    /// <summary>Clave de datos del lote envuelta. <c>null</c> tras purgar o cancelar (borrado criptográfico).</summary>
    public byte[]? DekWrapped { get; set; }

    public DateTimeOffset LastActivityAt { get; set; }

    public DateTimeOffset? LastClaimedAt { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? ReadyAt { get; set; }

    public DateTimeOffset? ConfirmedAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTimeOffset? PurgedAt { get; set; }

    public string? ErrorCode { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }

    /// <summary>Token de concurrencia; lo incrementa el trigger <c>tr_carga_documentos_batches_row_version</c>.</summary>
    public long RowVersion { get; set; }

    public ICollection<CargaDocumentosBatchTramite> Tramites { get; set; } = [];
}
