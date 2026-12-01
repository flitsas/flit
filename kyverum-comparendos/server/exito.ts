/**
 * Regla única de éxito (migración 0037, función `exito_confirmado`): un comparendo que dejó de figurar cuenta como
 * éxito del derecho de petición solo si consta que no se pagó, no tiene cambio de infractor registrado y la consulta
 * por NIT ya no lo muestra pendiente. El resto de los que dejaron de figurar queda «por confirmar».
 * `a` es el alias SQL de una fila de `comparendos`.
 */
export const EXITO = (a: string) => `exito_confirmado(${a}.empresa_id, ${a}.numero, ${a}.estado, ${a}.pago_abierto)`;
export const POR_CONFIRMAR = (a: string) => `(${a}.estado = 'retirado' AND NOT ${EXITO(a)})`;

/** Por qué un comparendo que dejó de figurar aún no cuenta como éxito: la primera razón que aplique. */
export const MOTIVO_POR_CONFIRMAR = (a: string) => `CASE WHEN ${a}.estado <> 'retirado' OR ${EXITO(a)} THEN NULL
  WHEN EXISTS (SELECT 1 FROM traslados t WHERE t.empresa_id = ${a}.empresa_id AND t.numero = ${a}.numero AND t.estado <> 'rechazado') THEN 'traslado'
  WHEN EXISTS (SELECT 1 FROM cartera k WHERE k.empresa_id = ${a}.empresa_id AND k.numero = ${a}.numero AND k.figura) THEN 'figura_por_nit'
  ELSE 'pago_sin_verificar' END`;
export type MotivoPorConfirmar = "traslado" | "figura_por_nit" | "pago_sin_verificar";
