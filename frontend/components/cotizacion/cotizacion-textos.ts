// HU #15307 — textos de la cotización (spec-ui-f5-cotizacion §3.2 y §6). Nunca se muestra el código ni el cuerpo del
// servidor: lo que no se reconoce cae en un texto genérico.

import { formatCOP } from "@/lib/format/currency";

/** `+` si la factura cobró más que lo cotizado; `−` si cobró menos. */
export const conSigno = (valor: number): string =>
  `${valor > 0 ? "+" : valor < 0 ? "−" : ""}${formatCOP(Math.abs(valor))}`;

const RUBROS = new Map([
  ["organism", "Organismo de tránsito"],
  ["retention", "Retención en la fuente (1 %)"],
  ["flit_service", "Servicio FLIT"],
  ["soat", "Renovación del SOAT"],
  ["fines", "Comparendos"],
]);

export const nombreRubro = ({ concept, label }: { concept: string; label: string }): string =>
  RUBROS.get(concept) ?? label;

const MOTIVOS = new Map([
  ["clase_runt_ausente", "El RUNT no informó la clase del vehículo."],
  ["clase_sin_mapeo", "La clase del vehículo no tiene equivalencia en las tarifas."],
  ["organismo_no_identificado", "No se identificó el organismo de tránsito."],
  ["organismo_no_habilitado", "El organismo del vehículo no está habilitado para esta gestora."],
  ["anio_sin_tarifario", "No hay tarifas para este año."],
  ["tarifa_organismo_no_encontrada", "El organismo no tiene tarifa para este trámite y esta clase."],
  ["no_es_traspaso", "Solo aplica en traspasos."],
  ["sin_vendedor", "El trámite no tiene vendedor registrado."],
  ["vendedor_juridico", "El vendedor es persona jurídica."],
  ["avaluo_no_disponible", "No se obtuvo el avalúo de Fasecolda."],
  ["venta_no_registrada", "Falta el valor de venta."],
  ["vendedor_no_informado", "No se indicó si el vendedor es persona natural o jurídica."],
  ["servicio_flit_sin_tarifa", "No hay tarifa del servicio FLIT para este trámite y año."],
  ["soat_vigente", "El SOAT está vigente."],
  ["soat_sin_vigencia", "El RUNT no informó la vigencia del SOAT."],
  ["cilindraje_no_disponible", "El RUNT no informó el cilindraje."],
  ["cilindraje_sin_tramo", "El cilindraje no corresponde a ningún tramo de tarifas SOAT."],
  ["soat_sin_tarifa", "No hay tarifa SOAT para esta clase y cilindraje."],
  ["sin_comparendos", "No hay comparendos pendientes."],
  ["comparendos_inhabilitados", "La consulta de comparendos no está habilitada."],
  ["sin_placa", "El vehículo no tiene placa para consultar comparendos."],
  ["comparendos_consulta_fallida", "No se pudo completar la consulta de comparendos."],
  ["comparendo_sin_valor", "Hay comparendos sin valor informado."],
  ["consulta_simulada", "La consulta es de prueba y no se usa para cotizar."],
  ["documento_no_informado", "Falta un documento para completar la consulta de comparendos."],
]);

/** Motivo de un rubro No disponible o No aplica; `null` si el código no se conoce. */
export const textoMotivo = (reasonCode: string | null | undefined): string | null =>
  MOTIVOS.get(reasonCode ?? "") ?? null;

/** Lo que hace la pantalla después del error, además de mostrarlo. */
export type AccionErrorCotizar =
  /** Quitar el botón de cotizar. */
  | "retirar"
  /** Volver a leer la cotización. */
  | "releer"
  | "releer_y_retirar"
  /** Ofrecer «Actualizar», que vuelve a leer. */
  | "actualizar";

export interface ErrorAlCotizar {
  mensaje: string;
  tono: "error" | "info";
  accion: AccionErrorCotizar | null;
  /** Segundos que el botón queda bloqueado (429). */
  esperaSegundos: number | null;
}

const ERRORES_COTIZAR = new Map<string, { mensaje: string; accion?: AccionErrorCotizar; tono?: "info" }>([
  ["cotizacion_solo_borrador", { mensaje: "El trámite ya no está en borrador. No se puede cotizar.", accion: "releer_y_retirar" }],
  [
    "conflicto_concurrencia",
    {
      mensaje: "Algo cambió en el trámite o en su cotización mientras tanto. Revisa los datos antes de cotizar de nuevo.",
      accion: "releer",
    },
  ],
  ["cotizacion_en_curso", { mensaje: "Ya hay una cotización en curso para este trámite. Espera un momento.", accion: "actualizar" }],
  ["vehiculo_no_consultable", { mensaje: "No hay placa o VIN para consultar el vehículo." }],
  ["vehiculo_no_encontrado", { mensaje: "El vehículo no aparece en el RUNT. No se puede cotizar." }],
  ["cotizacion_no_aplica", { mensaje: "Este trámite no se cotiza." }],
  ["total_fuera_de_rango", { mensaje: "El total supera el máximo permitido. Revisa el valor de venta." }],
  ["cotizacion_no_habilitada", { mensaje: "La cotización aún no está habilitada.", tono: "info" }],
  ["runt_no_disponible", { mensaje: "El RUNT no respondió. Intenta de nuevo en unos minutos." }],
]);

const SIN_TRAMITE = "No encontramos este trámite.";
/** Con estos estados, si había una cotización, sigue siendo la vigente. */
const CONSERVAN_ANTERIOR = [422, 429, 503];

/** Por forma y no por clase, como los demás detectores de `tramites-client`. */
export function leerError(err: unknown): { status: number; codigo: string; problema: Record<string, unknown> } {
  const { status, problem } = (err ?? {}) as { status?: unknown; problem?: unknown };
  const problema = (problem && typeof problem === "object" ? problem : {}) as Record<string, unknown>;
  return {
    status: typeof status === "number" ? status : 0,
    codigo: typeof problema.error === "string" ? problema.error : "",
    problema,
  };
}

/** Sesión y empresa: el mismo texto al leer, al cotizar y al conciliar. */
export function errorDeSesion(status: number, codigo: string): string | null {
  if (codigo === "actor_requerido") {
    return "No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo.";
  }
  if (status === 401) return "Tu sesión expiró. Vuelve a iniciar sesión.";
  if (status === 400) return "No pudimos identificar la empresa del trámite. Cierra y vuelve a abrirlo.";
  return null;
}

const plural = (n: number, unidad: string): string => `${n} ${unidad}${n === 1 ? "" : "s"}`;

function errorDeLimite(espera: unknown): Pick<ErrorAlCotizar, "mensaje" | "esperaSegundos"> {
  if (typeof espera !== "number" || !Number.isFinite(espera) || espera < 0) {
    return { mensaje: "Llegaste al límite de cotizaciones. Inténtalo más tarde.", esperaSegundos: null };
  }
  const esperaSegundos = Math.max(1, Math.ceil(espera));
  const tiempo = esperaSegundos < 60 ? plural(esperaSegundos, "segundo") : plural(Math.ceil(esperaSegundos / 60), "minuto");
  return { mensaje: `Llegaste al límite de cotizaciones. Inténtalo de nuevo en ${tiempo}.`, esperaSegundos };
}

/** Error del POST de cotizar. `hayAnterior`: ya se ve una cotización guardada. */
export function errorAlCotizar(err: unknown, hayAnterior = false): ErrorAlCotizar {
  const { status, codigo, problema } = leerError(err);
  const base: ErrorAlCotizar = {
    mensaje: "No pudimos cotizar el trámite. Inténtalo de nuevo.",
    tono: "error",
    accion: null,
    esperaSegundos: null,
  };
  const resolver = (): Partial<ErrorAlCotizar> => {
    const deSesion = errorDeSesion(status, codigo);
    if (deSesion) return { mensaje: deSesion };
    if (status === 403) return { mensaje: "No tienes permiso para cotizar este trámite.", accion: "retirar" };
    if (codigo === "tramite_no_encontrado") return { mensaje: SIN_TRAMITE, accion: "retirar" };
    if (status === 429) return errorDeLimite(problema.retryAfterSeconds);
    return ERRORES_COTIZAR.get(codigo) ?? {};
  };
  const error = { ...base, ...resolver() };
  return hayAnterior && CONSERVAN_ANTERIOR.includes(status)
    ? { ...error, mensaje: `${error.mensaje} Se conserva la cotización anterior.` }
    : error;
}

/** Error del GET. `reintentar`: ofrecer «Reintentar», que vuelve a leer y nunca cotiza. */
export function errorDeLectura(err: unknown): { mensaje: string; reintentar: boolean } {
  const { status, codigo } = leerError(err);
  const deSesion = errorDeSesion(status, codigo);
  if (deSesion) return { mensaje: deSesion, reintentar: false };
  if (status === 403) return { mensaje: "No tienes permiso para ver la cotización de este trámite.", reintentar: false };
  if (codigo === "tramite_no_encontrado") return { mensaje: SIN_TRAMITE, reintentar: false };
  return { mensaje: "No pudimos cargar la cotización.", reintentar: true };
}
