import { codigoError, esSinPermiso, mensajeErrorTarifario } from "@/lib/api/admin-ot-tarifario";

export interface ErrorRegistro {
  mensaje: string;
  /** El registro en memoria ya no es el del servidor: reintentar no sirve, solo queda recargar. */
  obsoleto: boolean;
  /** El servidor negó el permiso: al cerrar el modal, la pestaña queda sin acceso. */
  sinPermiso: boolean;
}

/** Aún no hay registro que recargar: basta con volver a enviarlo. */
export const CONFLICTO_AL_CREAR = "El tarifario cambió mientras guardabas. Inténtalo de nuevo.";

const FILA_OBSOLETA = new Map([
  ["conflicto_concurrencia", "Otra persona cambió esta fila. Recarga para ver los datos actuales."],
  ["fila_no_encontrada", "Esta fila ya no está en el tarifario vigente."],
]);
const COBRO_OBSOLETO = new Map([
  ["conflicto_concurrencia", "Otra persona cambió este cobro. Recarga para ver los datos actuales."],
  ["cobro_no_encontrado", "Este cobro ya no está vigente."],
]);

const errorRegistro =
  (obsoletos: Map<string, string>) =>
  (err: unknown, generico: string): ErrorRegistro => {
    const obsoleto = obsoletos.get(codigoError(err) ?? "");
    return {
      mensaje: obsoleto ?? mensajeErrorTarifario(err, generico),
      obsoleto: obsoleto !== undefined,
      sinPermiso: esSinPermiso(err),
    };
  };

/** Error al guardar o retirar una fila que ya existe. */
export const errorFila = errorRegistro(FILA_OBSOLETA);
/** Error al guardar o retirar un cobro que ya existe. */
export const errorCobro = errorRegistro(COBRO_OBSOLETO);
