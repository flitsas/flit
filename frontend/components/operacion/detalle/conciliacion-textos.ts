// HU #15313 — textos de la conciliación (spec-ui-f7-conciliacion). Nunca se muestra el código ni el cuerpo del servidor.
import {
  ERROR_FORMATO,
  interpretarPesos,
  type Pesos,
} from "@/components/admin/transit-offices/tarifario/interpretar-pesos";
import { errorDeSesion, leerError } from "@/components/cotizacion/cotizacion-textos";
import { formatCOP } from "@/lib/format/currency";

export const SIN_RESPUESTA = "No recibimos la respuesta. La factura no se registró.";
export const SIN_COMPROBAR = "No pudimos comprobar si la factura se registró.";

/** `+` si la factura cobró más que lo cotizado; `−` si cobró menos. */
export const conSigno = (valor: number): string =>
  `${valor > 0 ? "+" : valor < 0 ? "−" : ""}${formatCOP(Math.abs(valor))}`;

export function fraseDiferencia(valor: number): string {
  if (valor > 0) return "La factura cobró más que lo cotizado.";
  if (valor < 0) return "La factura cobró menos que lo cotizado.";
  return "La factura coincide con lo cotizado.";
}

export const SOLO_APROBADO = "conciliacion_solo_aprobado";

const BLOQUEOS = new Map([
  [SOLO_APROBADO, "Solo se puede registrar la factura de un trámite aprobado."],
  ["cotizacion_ausente", "Este trámite no tiene cotización. No hay con qué comparar."],
  ["organismo_no_disponible", "No se puede conciliar: la cotización no tiene el valor del organismo."],
]);

/** Por qué no se ofrece registrar la factura. */
export const textoBloqueo = (motivo: string | null): string =>
  BLOQUEOS.get(motivo ?? "") ?? "No se puede registrar la factura en este momento.";

/** El mensaje común lleva un ejemplo numérico que aquí parecería una factura. */
export const errorDeFormato = (mensaje: string): string =>
  mensaje === ERROR_FORMATO ? "No se reconoce el valor. Escribe solo pesos enteros." : mensaje;

export function leerFactura(texto: string): Exclude<Pesos, { tipo: "vacio" }> {
  const leido = interpretarPesos(texto);
  if (leido.tipo === "vacio") return { tipo: "error", mensaje: "Escribe el valor de la factura." };
  if (leido.tipo === "error") return { tipo: "error", mensaje: errorDeFormato(leido.mensaje) };
  return leido.valor === 0 ? { tipo: "error", mensaje: "El valor debe ser mayor que cero." } : leido;
}

/** Lo que hace la pantalla después del error, además de mostrarlo. */
export type EfectoError =
  | "ninguno"
  /** Es un error del campo. */
  | "campo"
  /** Quitar el campo. */
  | "retirar"
  /** Quitar el campo y el historial. */
  | "prohibir"
  /** Volver a leer y quitar el campo. */
  | "releer_y_retirar"
  /** Volver a leer las dos tarjetas y dejar registrar de nuevo. */
  | "conflicto";

export interface ErrorConciliacion {
  mensaje: string;
  efecto: EfectoError;
}

export const CONFLICTO: ErrorConciliacion = {
  mensaje: "La cotización o la conciliación cambió mientras tanto. Revisa los datos y vuelve a registrar.",
  efecto: "conflicto",
};

const ERRORES = new Map<string, ErrorConciliacion>([
  ["tramite_no_encontrado", { mensaje: "No encontramos este trámite.", efecto: "retirar" }],
  [
    SOLO_APROBADO,
    { mensaje: "El trámite ya no está aprobado. No se puede registrar la factura.", efecto: "releer_y_retirar" },
  ],
  ["conflicto_concurrencia", CONFLICTO],
  ["monto_invalido", { mensaje: "Revisa el valor. Debe estar entre 1 y 999.999.999.999 pesos.", efecto: "campo" }],
  ["cotizacion_ausente", { mensaje: textoBloqueo("cotizacion_ausente"), efecto: "releer_y_retirar" }],
  ["organismo_no_disponible", { mensaje: textoBloqueo("organismo_no_disponible"), efecto: "releer_y_retirar" }],
]);

/** Error que se reconoce; `null` si le toca el texto genérico. */
function errorConocido(err: unknown): ErrorConciliacion | null {
  const { status, codigo } = leerError(err);
  const deSesion = errorDeSesion(status, codigo);
  if (deSesion) return { mensaje: deSesion, efecto: "ninguno" };
  if (status === 403) return { mensaje: "No tienes permiso para conciliar.", efecto: "prohibir" };
  return ERRORES.get(codigo) ?? null;
}

export const errorAlRegistrar = (err: unknown): ErrorConciliacion =>
  errorConocido(err) ?? { mensaje: "No pudimos registrar la factura. Inténtalo de nuevo.", efecto: "ninguno" };

/** Error del GET. `reintentar`: volver a leer puede servir. */
export function errorDeLectura(err: unknown): { mensaje: string; reintentar: boolean } {
  const conocido = errorConocido(err);
  return conocido
    ? { mensaje: conocido.mensaje, reintentar: false }
    : { mensaje: "No pudimos cargar la conciliación.", reintentar: true };
}
