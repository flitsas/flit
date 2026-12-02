namespace Flit.Diagnostico.Domain.Consultas;

/// <summary>
/// Qué provocó un intento de consulta (<c>diagnostico.intentos_consulta.disparador</c>, plan §5, R-1, HU #13723).
/// </summary>
public enum DisparadorIntento
{
    /// <summary>El procesador de la cola, sin usuario.</summary>
    Auto,

    /// <summary>Reproceso de un admin o del backoffice (lleva usuario).</summary>
    Reproceso,

    /// <summary>Llenado manual del backoffice (lleva usuario, sin transacción del proveedor).</summary>
    Manual,

    /// <summary>
    /// Reconsulta del saneamiento al marcar (HU #14810, ADR-0095): consumo con origen propio, ligado a la celda sin usuario. No cuenta en
    /// el estimado del lote, en la auditoría de la celda, en las estadísticas ni en el reporte de consultas; sí en el de consumo.
    /// </summary>
    Saneamiento,
}
