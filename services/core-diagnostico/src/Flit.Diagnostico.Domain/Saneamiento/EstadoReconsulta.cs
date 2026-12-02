namespace Flit.Diagnostico.Domain.Saneamiento;

/// <summary>
/// Estado de una fuente en la reconsulta al marcar el saneamiento (HU #14810, ADR-0095). Mismo vocabulario en el jsonb
/// <c>saneamientos.reconsulta</c> (CHECK <c>ck_saneamientos_reconsulta_forma</c>) y en el contrato.
/// </summary>
public enum EstadoFuenteReconsulta
{
    /// <summary>La consulta está en vuelo (o esperando un reintento).</summary>
    EnCurso,

    /// <summary>La fuente ya no reporta la novedad.</summary>
    Saneado,

    /// <summary>La fuente sigue reportando la novedad.</summary>
    NoSaneado,

    /// <summary>No se pudo confirmar (ver <see cref="MotivoReconsulta"/>); nunca fuerza Saneado.</summary>
    NoConfirmado,
}

/// <summary>Por qué una consulta de la reconsulta quedó <see cref="EstadoFuenteReconsulta.NoConfirmado"/> (sin límites, Seg D1).</summary>
public enum MotivoReconsulta
{
    /// <summary>Transitorio con los reintentos de <c>PoliticaReintentos</c> agotados.</summary>
    ReintentosAgotados,

    /// <summary>Error definitivo, respuesta que no se pudo aplicar o nada que consultar.</summary>
    ErrorDefinitivo,

    /// <summary>La respuesta salió de una caché de proveedor (defensivo: core-consultas no cachea).</summary>
    DesdeCache,

    /// <summary>Pasó el plazo de la reconsulta sin respuesta.</summary>
    Vencida,

    /// <summary>La compañía desmarcó el saneamiento con la consulta en curso.</summary>
    Cancelada,
}
