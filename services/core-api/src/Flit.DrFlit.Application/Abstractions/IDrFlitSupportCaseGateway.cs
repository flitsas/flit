using Flit.DrFlit.Application.SupportCases;

namespace Flit.DrFlit.Application.Abstractions;

/// <summary>
/// Puerto hacia el sistema de soporte donde se radican los casos de DR. FLIT (HU #12923, ADR-0060 §7.2).
/// Hoy es un Bug en Azure DevOps (proyecto <c>FLIT - SOPORTE</c>). El mapeo de prioridad, frecuencia,
/// ambiente y módulo a los campos del destino vive en la implementación y es configurable.
/// </summary>
public interface IDrFlitSupportCaseGateway
{
    /// <summary>Destino de los casos (p. ej. el proyecto de ADO), para dejarlo registrado en el intento.</summary>
    string DestinationName { get; }

    /// <summary>Módulo afectado tal como quedará en el caso: del allow-list configurado o su default.</summary>
    string ResolveAffectedModule(string? requested);

    /// <summary>
    /// Sube los adjuntos (un fallo en uno no bloquea: se excluye y se cuenta) y crea el caso con los que
    /// sí subieron. Nunca lanza por fallos del proveedor: los reporta en el resultado.
    /// </summary>
    Task<DrFlitBugCreationResult> CreateBugAsync(
        DrFlitSupportTicket ticket,
        IReadOnlyList<DrFlitTicketAttachment> attachments,
        CancellationToken ct);

    /// <summary>
    /// Épica #14777 — agrega un comentario (HTML ya saneado por quien lo arma) a un caso ya radicado. Nunca lanza por
    /// fallos del proveedor: los reporta en el resultado para que quien llama reintente.
    /// </summary>
    Task<DrFlitCommentResult> AddCommentAsync(int workItemId, string commentHtml, CancellationToken ct);

    /// <summary>
    /// Épica #14777 — idempotencia de la creación: busca (WIQL, <c>CONTAINS</c> sobre el título) un Bug del proyecto de soporte que
    /// lleve el marcador único. Evita un segundo Bug cuando el primero se creó pero no se alcanzó a guardar su id.
    /// </summary>
    Task<DrFlitWorkItemSearchResult> SearchByMarkerAsync(string marker, CancellationToken ct);

    /// <summary>Épica #14777 — textos de los comentarios del work item (para omitir uno ya publicado).</summary>
    Task<DrFlitCommentsResult> GetCommentsAsync(int workItemId, CancellationToken ct);
}
