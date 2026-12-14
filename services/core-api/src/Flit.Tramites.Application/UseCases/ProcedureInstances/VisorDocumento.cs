using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.ConsolidadoLotes;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// Bug #14912 — contenido del ticket de corta vida del visor de documentos: a qué adjunto (y de qué empresa) apunta.
/// El ticket NO es una sesión: solo da lectura de ese único PDF durante <see cref="Vida"/>.
/// </summary>
public sealed record VisorDocumentoTicket(Guid TenantId, Guid InstanceId, Guid AttachmentId)
{
    /// <summary>Vida del ticket: alcanza para abrir el visor y para que «Descargar» e «Imprimir» lo vuelvan a pedir.</summary>
    public static readonly TimeSpan Vida = TimeSpan.FromMinutes(5);
}

/// <summary>Emite y valida tickets del visor (cifrados y con vencimiento; los implementa Infrastructure).</summary>
public interface IVisorDocumentoTicketProtector
{
    /// <summary>Ticket opaco apto para una URL (sin caracteres que haya que escapar).</summary>
    string Issue(VisorDocumentoTicket ticket);

    /// <summary>El contenido del ticket, o <c>null</c> si es inválido, fue alterado o venció.</summary>
    VisorDocumentoTicket? TryRead(string ticket);
}

/// <summary>Arma la URL absoluta del visor (necesita la base pública del API, que solo conoce el host HTTP).</summary>
public interface IVisorDocumentoLinkFactory
{
    /// <summary>
    /// <c>{base pública}/api/v1/visor-documento/{ticket}/{nombre escapado}</c>, o <c>null</c> si no se puede determinar
    /// la base pública (el cliente cae entonces al comportamiento anterior).
    /// </summary>
    string? Create(VisorDocumentoTicket ticket, string filename);
}

/// <summary>
/// Quién puede recibir un <c>visorUrl</c>: SOLO el consolidado y el consolidado maestro en PDF.
/// </summary>
public static class VisorDocumentoRules
{
    public static bool Aplica(string? tipo, string? mimetype, string? filename) =>
        tipo is "consolidado" or "consolidado_maestro"
        && (string.Equals(mimetype, "application/pdf", StringComparison.OrdinalIgnoreCase)
            || (filename?.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ?? false));
}

/// <summary>
/// Entrega el PDF de un ticket del visor. El tenant sale del ticket (no hay sesión): el adjunto se busca con ese tenant, así
/// que un ticket jamás abre un adjunto de otra empresa. Re-valida que sea consolidado PDF aunque el ticket ya lo garantice.
/// Errores: <c>not_found</c> (instancia/adjunto inexistente o no aplica), <c>file_missing</c> (binario perdido).
/// </summary>
public sealed class VisorDocumentoHandler(IProcedureInstanceRepository repo, IAttachmentStorage storage)
{
    public async Task<(AttachmentDownload? Result, string? Error)> HandleAsync(
        VisorDocumentoTicket ticket, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        var instance = await repo.GetByIdWithAttachmentsAsync(ticket.InstanceId, ticket.TenantId, ct);
        if (instance is null || instance.TenantId != ticket.TenantId)
            return (null, "not_found");

        var attachment = instance.Attachments.FirstOrDefault(a => a.Id == ticket.AttachmentId);
        if (attachment is null || !VisorDocumentoRules.Aplica(attachment.Tipo, attachment.Mimetype, attachment.Filename))
            return (null, "not_found");

        var stream = await storage.OpenReadAsync(attachment.StoragePath, ct);
        if (stream is null)
            return (null, "file_missing");

        var filename = NombreDocumentoEntrega.ParaAdjunto(attachment, instance);
        if (string.IsNullOrWhiteSpace(filename))
            filename = attachment.Tipo + ".pdf";
        return (new AttachmentDownload(stream, "application/pdf", filename), null);
    }
}
