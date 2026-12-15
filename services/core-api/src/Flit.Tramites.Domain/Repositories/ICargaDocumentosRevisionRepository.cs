using Flit.Tramites.Domain.Entities.CargaDocumentos;

namespace Flit.Tramites.Domain.Repositories;

/// <summary>
/// Decisión de revisión de UN archivo ya combinada con lo que tenía (valores FINALES a guardar).
/// </summary>
/// <param name="Incluir"><c>null</c> = sin decisión de la persona (rige el marcado por defecto).</param>
/// <param name="DocTipo">Tipo elegido por la persona; <c>null</c> = el propuesto por el análisis.</param>
/// <param name="InstanceId">Trámite elegido por la persona; <c>null</c> = el que dejó el análisis.</param>
/// <param name="Reemplazar">Reemplazar lo que el trámite ya tiene de ese tipo (solo con «ya cargado» no FLITO).</param>
public sealed record DecisionArchivoAplicar(Guid ArchivoId, bool? Incluir, string? DocTipo, Guid? InstanceId, bool Reemplazar);

public enum GuardarDecisionesEstado
{
    Guardado,

    /// <summary>No existe, o es de otra persona o compañía (indistinguibles).</summary>
    LoteNoEncontrado,

    /// <summary>El lote no está en <c>listo_revision</c> (sigue analizando, ya confirma, terminó o se canceló).</summary>
    LoteNoListo,

    /// <summary>El lote venció o ya se purgó: no se sirve ni se modifica.</summary>
    LoteExpirado,
}

/// <summary>
/// Épica #14676 (HU #15003, ADR-0100 §5.7) — lectura y decisiones de la revisión del lote. Todo se acota por <c>tenant_id</c> y por
/// el lote del dueño. NO devuelve la ubicación temporal ni el JSON crudo del OCR (datos personales): la revisión no los necesita.
/// </summary>
public interface ICargaDocumentosRevisionRepository
{
    /// <summary>
    /// Archivos del lote (acotado por compañía y lote), sin <c>storage_path</c> ni <c>ocr_data</c>, por nombre. Una sola consulta.
    /// </summary>
    Task<IReadOnlyList<CargaDocumentosFile>> ObtenerArchivosAsync(Guid loteId, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// Guarda TODAS las decisiones o ninguna, en una transacción con lock del lote: verifica dueño, que siga en
    /// <c>listo_revision</c> y que no esté purgado, actualiza solo archivos analizados de ESE lote y refresca
    /// <c>last_activity_at</c> (si no, el lote se purga a los 7 días de inactividad, HU #14999).
    /// </summary>
    Task<GuardarDecisionesEstado> GuardarDecisionesAsync(
        Guid loteId,
        Guid tenantId,
        Guid principalKey,
        IReadOnlyList<DecisionArchivoAplicar> decisiones,
        DateTimeOffset ahora,
        CancellationToken ct = default);
}
