// Etiquetas del saneamiento (plan §7.1, spec-ui §1.1): única fuente de texto y tono del estado, de las fuentes, de los
// hallazgos, de los resultados de un renglón y de los motivos de no elegibilidad. Los componentes arman la etiqueta con
// `etiquetaKit` (punto + texto); el estado nunca depende solo del color y nunca se muestra un código.
import type { StatusTone } from "@flit/ui/StatusBadge";
import type {
  EstadoReconsulta,
  EstadoSaneamiento,
  FuenteSaneamiento,
  HallazgoRenglon,
  MotivoNoElegible,
  MotivoReconsulta,
  ReconsultaFuente,
  ReconsultaSaneamiento,
  RenglonSaneamiento,
  ResultadoRenglon,
} from "@/lib/saneamiento/api";

export interface EtiquetaSaneamiento {
  texto: string;
  tono: StatusTone;
}

/** Los cinco estados del contrato, en el orden de la bandeja del backoffice (filtros de PS-4). */
export const ESTADOS_SANEAMIENTO: readonly EstadoSaneamiento[] = ["SOLICITADO", "EN_GESTION", "SANEADO", "NO_PROCEDE", "ANULADO"];

const ETIQUETAS: Record<EstadoSaneamiento, EtiquetaSaneamiento> = {
  SOLICITADO: { texto: "Saneamiento solicitado", tono: "info" },
  EN_GESTION: { texto: "En saneamiento", tono: "warning" },
  SANEADO: { texto: "Saneado", tono: "success" },
  NO_PROCEDE: { texto: "Saneamiento no procede", tono: "neutral" },
  // D-06: solo el backoffice (PS-4 y PS-5) rotula los anulados; para la compañía un anulado es «sin saneamiento».
  ANULADO: { texto: "Anulado", tono: "neutral" },
};

/**
 * Etiqueta del estado. Sin saneamiento, o ANULADO fuera del backoffice, no hay etiqueta (null). Un estado desconocido
 * tampoco se pinta: nunca se muestra el código.
 */
export function etiquetaSaneamiento(
  estado: EstadoSaneamiento | null | undefined,
  opciones: { backoffice?: boolean } = {},
): EtiquetaSaneamiento | null {
  if (!estado || !Object.prototype.hasOwnProperty.call(ETIQUETAS, estado)) return null;
  if (estado === "ANULADO" && !opciones.backoffice) return null;
  return ETIQUETAS[estado];
}

export const ROTULO_FUENTE: Record<FuenteSaneamiento, string> = {
  SIMIT_VEHICULO: "SIMIT del vehículo",
  SIMIT_PROPIETARIO: "SIMIT del propietario",
  SIMIT_LOCATARIO: "SIMIT del locatario",
  IMPUESTO: "Impuesto vehicular",
  SOAT: "SOAT",
  RTM: "Revisión técnico-mecánica",
  OTRO: "Otro",
};

export const ROTULO_HALLAZGO: Record<HallazgoRenglon, string> = {
  DEUDA: "Con deuda",
  NO_VIGENTE: "No vigente",
  SIN_VERIFICAR: "Sin verificar",
};

export const ROTULO_RESULTADO: Record<ResultadoRenglon, string> = {
  PENDIENTE: "Pendiente",
  SANEADO: "Saneado",
  NO_PROCEDE: "No procede",
};

export const ROTULO_MOTIVO_NO_ELEGIBLE: Record<MotivoNoElegible, string> = {
  NO_TERMINADO: "Faltan consultas por terminar",
  YA_SOLICITADO: "Ya tiene un saneamiento",
};

/** Concepto de un renglón (nombre de la fila en PS-2 y PS-5): la fuente, o «Otro: {descripción}». */
export function rotuloConcepto(renglon: Pick<RenglonSaneamiento, "fuente" | "descripcion">): string {
  const fuente = ROTULO_FUENTE[renglon.fuente] ?? ROTULO_FUENTE.OTRO;
  const descripcion = renglon.descripcion?.trim();
  return renglon.fuente === "OTRO" && descripcion ? `${fuente}: ${descripcion}` : fuente;
}

/**
 * Nombre accesible del vehículo de una fila (UA-5, UA-10): «la placa ABC123» (o el VIN, o el identificador, como el tablero);
 * sin ninguno, «el vehículo sin placa». Nunca queda «… la placa » vacío ni un id interno.
 */
export const laPlaca = (identificador: string): string => (identificador ? `la placa ${identificador}` : "el vehículo sin placa");
/** «de la placa ABC123» o «del vehículo sin placa». */
export const deLaPlaca = (identificador: string): string => (identificador ? `de la placa ${identificador}` : "del vehículo sin placa");

// ---------- Reconsulta al marcar (HU #14811, spec-ui F14803 §3) ----------

/** Chip del estado de la reconsulta. NO_CONFIRMADO nunca dice «Saneado» (AC2). */
export const ETIQUETAS_RECONSULTA: Record<EstadoReconsulta, EtiquetaSaneamiento> = {
  EN_CURSO: { texto: "Reconsultando…", tono: "info" },
  SANEADO: { texto: "Saneado", tono: "success" },
  // La deuda sigue y FLIT la gestiona: advertencia, no peligro (la solicitud sigue viva).
  NO_SANEADO: { texto: "No saneado", tono: "warning" },
  NO_CONFIRMADO: { texto: "No se pudo confirmar", tono: "neutral" },
};

/** Prefijo visible fijo: distingue el «Saneado» de la reconsulta del estado de la gestión y del semáforo. */
export const PREFIJO_RECONSULTA = "Reconsulta:";
/** Texto secundario mientras la reconsulta sigue en curso. Sin los números de configuración (son configurables). */
export const SECUNDARIO_RECONSULTA_EN_CURSO = "Puede tardar unos minutos.";
/** Descripción de «Quitar solicitud de saneamiento» con la reconsulta en curso (spec-ui F14803 §4). */
export const AVISO_CANCELA_RECONSULTA = "Si quitas la solicitud, se cancela la reconsulta en curso.";

/** Motivo de una fuente no confirmada: texto corto (chip) y detalle (tooltip y lista visible). */
export const ROTULO_MOTIVO_RECONSULTA: Record<MotivoReconsulta, { corto: string; detalle: string }> = {
  REINTENTOS_AGOTADOS: { corto: "Sin respuesta", detalle: "La fuente no respondió después de varios intentos." },
  ERROR_DEFINITIVO: { corto: "Error de la fuente", detalle: "La fuente devolvió un error y no se pudo verificar." },
  DESDE_CACHE: { corto: "Dato no actualizado", detalle: "La fuente entregó un dato guardado, no uno nuevo." },
  VENCIDA: { corto: "Tiempo agotado", detalle: "La reconsulta no terminó en el tiempo previsto." },
  LIMITE: { corto: "Límite alcanzado", detalle: "Se alcanzó el máximo de reconsultas de este vehículo por día o de la solicitud masiva." },
  CANCELADA: { corto: "Cancelada", detalle: "Se quitó la solicitud de saneamiento antes de terminar." },
};

const conoce = <T extends string>(mapa: Record<T, unknown>, valor: string | null | undefined): valor is T =>
  !!valor && Object.prototype.hasOwnProperty.call(mapa, valor);

/**
 * La reconsulta como se pinta con el reloj del FE: si sigue EN_CURSO y `vence_en` ya pasó, es NO_CONFIRMADO y cada fuente
 * EN_CURSO pasa a NO_CONFIRMADO/VENCIDA (la misma regla que aplica el servidor al leer, por si no llega otro sondeo). Sin
 * reloj (`ahora` ausente) manda lo que dijo el servidor.
 */
export function reconsultaVigente(reconsulta: ReconsultaSaneamiento | null | undefined, ahora?: Date): ReconsultaSaneamiento | null {
  if (!reconsulta) return null;
  if (reconsulta.estado !== "EN_CURSO" || !ahora) return reconsulta;
  const vence = Date.parse(reconsulta.vence_en);
  if (Number.isNaN(vence) || vence > ahora.getTime()) return reconsulta;
  return {
    ...reconsulta,
    estado: "NO_CONFIRMADO",
    fuentes: reconsulta.fuentes.map((f) => (f.estado === "EN_CURSO" ? { ...f, estado: "NO_CONFIRMADO", motivo: "VENCIDA" } : f)),
  };
}

/** Sigue EN_CURSO y no vencida según `ahora`: mantiene el sondeo (`hayPendientes`) y el aviso de cancelación. */
export function reconsultaEnCurso(reconsulta: ReconsultaSaneamiento | null | undefined, ahora?: Date): boolean {
  return reconsultaVigente(reconsulta, ahora)?.estado === "EN_CURSO";
}

/** Chip de la reconsulta; null si no hay o el estado es desconocido (nunca se muestra el código). */
export function etiquetaReconsulta(reconsulta: ReconsultaSaneamiento | null | undefined): EtiquetaSaneamiento | null {
  return reconsulta && conoce(ETIQUETAS_RECONSULTA, reconsulta.estado) ? ETIQUETAS_RECONSULTA[reconsulta.estado] : null;
}

/** Motivo común: solo con NO_CONFIRMADO y si todas sus fuentes no confirmadas comparten el mismo motivo conocido. */
export function motivoComunReconsulta(reconsulta: ReconsultaSaneamiento): MotivoReconsulta | null {
  if (reconsulta.estado !== "NO_CONFIRMADO") return null;
  const motivos = new Set(reconsulta.fuentes.filter((f) => f.estado === "NO_CONFIRMADO").map((f) => f.motivo));
  const [motivo] = [...motivos];
  return motivos.size === 1 && conoce(ROTULO_MOTIVO_RECONSULTA, motivo) ? motivo : null;
}

/** «{fuente}: {estado}» y, si no se confirmó, « — {detalle del motivo}». Ej.: «SOAT: No se pudo confirmar — La fuente…». */
export function lineaFuenteReconsulta(f: ReconsultaFuente): string {
  const fuente = ROTULO_FUENTE[f.fuente] ?? ROTULO_FUENTE.OTRO;
  const estado = conoce(ETIQUETAS_RECONSULTA, f.estado) ? ETIQUETAS_RECONSULTA[f.estado].texto : ETIQUETAS_RECONSULTA.NO_CONFIRMADO.texto;
  const motivo = f.estado === "NO_CONFIRMADO" && conoce(ROTULO_MOTIVO_RECONSULTA, f.motivo) ? ` — ${ROTULO_MOTIVO_RECONSULTA[f.motivo].detalle}` : "";
  return `${fuente}: ${estado}${motivo}`;
}

/** Anuncio único de la pantalla al terminar reconsultas en un mismo sondeo (spec-ui F14803 §6). */
export function anuncioReconsultas(terminadas: ReadonlyArray<{ identificador: string; estado: EstadoReconsulta }>): string | null {
  if (terminadas.length === 0) return null;
  if (terminadas.length >= 3) return `Terminó la reconsulta de ${terminadas.length} vehículos.`;
  return terminadas.map((t) => `Reconsulta de ${laPlaca(t.identificador)}: ${ETIQUETAS_RECONSULTA[t.estado]?.texto ?? ETIQUETAS_RECONSULTA.NO_CONFIRMADO.texto}.`).join(" ");
}
