namespace Flit.Impuestos.Domain.Liquidaciones;

/// <summary>
/// Una carga automática no abre ejecución si hoy (calendario de quien llama) ya hubo un <see cref="EstadoItem.Exitoso"/>.
/// Liquidar a mano y reprocesar no consultan esta regla.
/// </summary>
public static class ReglaMismoDia
{
    public const string MensajeOmitida = "Ya hubo una liquidación exitosa de esta placa hoy. No se volvió a liquidar.";

    /// <summary>True si esta carga debe consultar RUNT e impuesto.</summary>
    public static bool DebeLiquidar(bool manual, bool huboExitoHoy) => manual || !huboExitoHoy;
}

/// <summary>Capa del fallo de una ejecución: el RUNT o el scraper de impuesto.</summary>
public enum CapaFallo
{
    Runt,
    Impuesto,
}
