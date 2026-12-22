namespace Flit.Tramites.Domain.ProcedureMessages;

/// <summary>
/// Matriz única de acceso viewer × hilo del muro de mensajes (SP-3, diseño §2, decisiones D-vis y D-cabeza).
/// Es la única tabla de casos: <see cref="Authorize"/> solo traduce su salida por operación.
/// Cualquier combinación fuera de la tabla (viewer o hilo desconocidos) es <see cref="ProcedureMessageThreadAccess.None"/>.
/// </summary>
public static class ProcedureMessageThreadPolicy
{
    /// <summary>
    /// | viewer | organismo-plataforma | gestor-organismo | gestor-plataforma |
    /// | Gestor | None | ReadWrite | ReadWrite |
    /// | Ot | ReadWrite | ReadWrite | None |
    /// | SuperAdmin | ReadWrite | Read | ReadWrite |
    /// | Red | None | Read | Read |
    /// </summary>
    public static ProcedureMessageThreadAccess Resolve(ProcedureMessageViewer viewer, string? thread)
    {
        if (!ProcedureMessageThread.IsValid(thread))
        {
            return ProcedureMessageThreadAccess.None;
        }

        return (viewer, thread) switch
        {
            (ProcedureMessageViewer.Gestor, ProcedureMessageThread.GestorOrganismo) => ProcedureMessageThreadAccess.ReadWrite,
            (ProcedureMessageViewer.Gestor, ProcedureMessageThread.GestorPlataforma) => ProcedureMessageThreadAccess.ReadWrite,

            (ProcedureMessageViewer.Ot, ProcedureMessageThread.OrganismoPlataforma) => ProcedureMessageThreadAccess.ReadWrite,
            (ProcedureMessageViewer.Ot, ProcedureMessageThread.GestorOrganismo) => ProcedureMessageThreadAccess.ReadWrite,

            (ProcedureMessageViewer.SuperAdmin, ProcedureMessageThread.OrganismoPlataforma) => ProcedureMessageThreadAccess.ReadWrite,
            (ProcedureMessageViewer.SuperAdmin, ProcedureMessageThread.GestorOrganismo) => ProcedureMessageThreadAccess.Read,
            (ProcedureMessageViewer.SuperAdmin, ProcedureMessageThread.GestorPlataforma) => ProcedureMessageThreadAccess.ReadWrite,

            (ProcedureMessageViewer.Red, ProcedureMessageThread.GestorOrganismo) => ProcedureMessageThreadAccess.Read,
            (ProcedureMessageViewer.Red, ProcedureMessageThread.GestorPlataforma) => ProcedureMessageThreadAccess.Read,

            _ => ProcedureMessageThreadAccess.None,
        };
    }

    /// <summary>
    /// Desenlace de <paramref name="operation"/>: <c>NoVisible</c> ⇒ 404, <c>SoloLectura</c> ⇒ 403 <c>hilo_solo_lectura</c>.
    /// </summary>
    public static ProcedureMessageThreadDecision Authorize(
        ProcedureMessageViewer viewer,
        string? thread,
        ProcedureMessageOperation operation) =>
        (Resolve(viewer, thread), operation) switch
        {
            (ProcedureMessageThreadAccess.ReadWrite, ProcedureMessageOperation.Leer
                or ProcedureMessageOperation.Publicar
                or ProcedureMessageOperation.Editar) => ProcedureMessageThreadDecision.Permitido,
            (ProcedureMessageThreadAccess.Read, ProcedureMessageOperation.Leer) => ProcedureMessageThreadDecision.Permitido,
            (ProcedureMessageThreadAccess.Read, ProcedureMessageOperation.Publicar
                or ProcedureMessageOperation.Editar) => ProcedureMessageThreadDecision.SoloLectura,
            _ => ProcedureMessageThreadDecision.NoVisible,
        };
}
