namespace Flit.Tramites.Domain.ProcedureMessages;

/// <summary>
/// Cómo entra quien consulta el muro. Lo fija el endpoint, nunca el cuerpo ni la query (SP-8).
/// </summary>
public enum ProcedureMessageViewer
{
    /// <summary>Usuario de la empresa gestora por <c>/api/v1/tramites/instances/{id}/messages</c>.</summary>
    Gestor,

    /// <summary>Organismo de tránsito asignado, dentro del alcance de cliente.</summary>
    Ot,

    /// <summary>Super Admin por la ruta SA, o por la ruta OT con <c>transitOfficeId</c> (hub).</summary>
    SuperAdmin,

    /// <summary>Cabeza de red por <c>/api/v1/tramites/network/instances/{id}/messages</c> (solo lectura).</summary>
    Red,
}

/// <summary>Nivel de acceso de un viewer a un hilo (salida de la matriz).</summary>
public enum ProcedureMessageThreadAccess
{
    /// <summary>No visible: 404 <c>tramite_o_mensaje_no_encontrado</c>.</summary>
    None,

    /// <summary>Solo lectura: POST/PATCH ⇒ 403 <c>hilo_solo_lectura</c>.</summary>
    Read,

    /// <summary>Lectura, publicación y edición de mensajes propios.</summary>
    ReadWrite,
}

/// <summary>Operación que se pide sobre un hilo.</summary>
public enum ProcedureMessageOperation
{
    Leer,
    Publicar,
    Editar,
}

/// <summary>Desenlace de una operación sobre un hilo para un viewer.</summary>
public enum ProcedureMessageThreadDecision
{
    /// <summary>La operación procede.</summary>
    Permitido,

    /// <summary>Hilo de lectura con POST/PATCH ⇒ 403 <c>hilo_solo_lectura</c> (<see cref="ProcedureMessageOperationStatus.ReadOnly"/>).</summary>
    SoloLectura,

    /// <summary>Hilo no visible o literal inválido ⇒ 404 <c>tramite_o_mensaje_no_encontrado</c>.</summary>
    NoVisible,
}
