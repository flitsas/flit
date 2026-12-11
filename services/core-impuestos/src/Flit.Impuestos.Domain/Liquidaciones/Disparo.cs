namespace Flit.Impuestos.Domain.Liquidaciones;

/// <summary>
/// Qué abrió una ejecución (intento) de una placa (HU #14959, plan C.0): la carga de un lote, la liquidación express, un reproceso
/// (nuevo intento del mismo ítem) o «Liquidar ahora» / «Verificar pago» (individual que ignora la regla del mismo día).
/// </summary>
public enum Disparo
{
    Carga,
    Express,
    Reproceso,
    LiquidarAhora,
}
