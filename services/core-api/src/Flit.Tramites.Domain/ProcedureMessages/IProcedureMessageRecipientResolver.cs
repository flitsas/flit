using Flit.Tramites.Domain.Entities;

namespace Flit.Tramites.Domain.ProcedureMessages;

/// <summary>
/// Resuelve el lado destinatario y los correos del despacho de un mensaje publicado (diseño §3, SP-12, G6).
/// Un mensaje = un despacho = un lado. La implementación vive en Infrastructure (carril be2).
/// </summary>
public interface IProcedureMessageRecipientResolver
{
    /// <summary>
    /// Correos destinatarios normalizados y sin duplicados para el mensaje publicado en <paramref name="thread"/>
    /// por <paramref name="authorSide"/>. Lista vacía ⇒ despacho <c>omitido</c>.
    /// </summary>
    Task<IReadOnlyList<string>> ResolveAsync(
        ProcedureInstance procedure,
        string thread,
        string authorSide,
        CancellationToken cancellationToken);

    /// <summary>
    /// Lado destinatario (<see cref="ProcedureMessageAuthorSide"/>) para (hilo, lado del autor).
    /// Switch exhaustivo; cualquier combinación fuera de la tabla del diseño §3.1 lanza excepción.
    /// </summary>
    string RecipientSide(string thread, string authorSide);
}
