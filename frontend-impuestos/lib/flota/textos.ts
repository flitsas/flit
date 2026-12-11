// Textos y marcas de flota (HU #14960): capa y error amigable (C4), marca de una ejecución (B6), rótulo del resultado
// (C6), disparos, orígenes y señales de la placa (B13). La UI nunca pinta el `message` crudo del portal en una fila: solo
// en «Ver detalle técnico».
import type { StatusBadgeTone } from "@flit/ui/StatusBadge";
import { MENSAJE_ERROR_RESPALDO, MENSAJES_ERROR, MOTIVOS_SIN_OBLIGACION, RESULTADOS, itemEnCurso } from "@/lib/liquidaciones/estados";
import { formatoCifra } from "@/lib/liquidaciones/formato";
import type { Disparo, OrigenPlaca, Senal, TipoSenal } from "./tipos";

/**
 * Literales de error de las rutas de flota (x-flit-literales.errores 1.4.0: B5, C1, B3). FILTRO_INVALIDO y
 * PAGINACION_INVALIDA de /liquidaciones/placas salen de ERRORES_LIQUIDACIONES con el literal del contrato.
 */
export const ERRORES_FLOTA: Readonly<Record<string, string>> = {
  REPROCESO_TOPE: "Puedes reprocesar hasta 5.000 placas por vez.",
  PLACA_NO_ENCONTRADA: "No encontramos esta placa en tu compañía.",
  PAGINA_TOPE: "pageSize admite hasta 100",
};

/** Máximo de pageSize de /liquidaciones/placas y de las ejecuciones de una placa (contrato 1.4.0). */
export const PAGE_SIZE_MAXIMO = 100;

/**
 * Regla del mismo día (D10.2, x-flit-literales.pantalla 1.4.0): literales de una ejecución OMITIDA. El servidor manda el
 * literal en `mensajeAmigable` (flota) o `errorMensaje` (ítem del lote); solo se pinta si es uno de estos.
 */
export const LITERALES_OMISION = {
  omitidaLiquidadaHoy: "Omitida: esta placa ya se liquidó hoy",
  omitidaEnCursoHoy: "Omitida: ya hay una liquidación en curso de esta placa hoy",
  omitidaPazYSalvoHoy: "Omitida: esta placa ya quedó en paz y salvo hoy",
  omitidaSinObligacionHoy: "Omitida: esta placa ya se consultó hoy y no tiene obligación en el departamento",
} as const;

const OMISIONES: ReadonlySet<string> = new Set(Object.values(LITERALES_OMISION));

/**
 * Motivo de una omisión: el literal del servidor si es uno de los cuatro conocidos; si no viene o es otro texto, el de
 * «ya se liquidó hoy» (el único motivo antes de 1.4.0). null si la ejecución no está OMITIDA.
 */
export function textoOmision(f: { estado: string | null; mensajeAmigable?: string | null; errorMensaje?: string | null }): string | null {
  if (f.estado !== "OMITIDA") return null;
  const conocido = [f.mensajeAmigable, f.errorMensaje].map((t) => t?.trim()).find((t): t is string => Boolean(t && OMISIONES.has(t)));
  return conocido ?? LITERALES_OMISION.omitidaLiquidadaHoy;
}

export const CAPAS: Readonly<Record<string, string>> = { RUNT: "RUNT", IMPUESTO: "Impuestos" };

/** C4: texto de una falla del RUNT por el dato que no trae. */
const FALTANTES_RUNT: Readonly<Record<string, string>> = {
  documentType: "Falta el documento del propietario en el RUNT",
  documentNumber: "Falta el documento del propietario en el RUNT",
  OwnerName: "Falta el nombre del propietario en el RUNT",
  vehicleModel: "Falta el modelo del vehículo en el RUNT",
  secretaryDepartmentCode: "La secretaría de tránsito del RUNT no está homologada",
  secretaryCity: "Falta el municipio de la secretaría de tránsito en el RUNT",
  OwnerEmail: "Falta el correo del propietario en el RUNT y no hay contacto configurado",
  OwnerPhone: "Falta el teléfono del propietario en el RUNT y no hay contacto configurado",
  OwnerAddress: "Falta la dirección del propietario en el RUNT y no hay contacto configurado",
};

export const TEXTO_RUNT_RESPALDO = "El RUNT no devolvió los datos de la placa";
export const SIN_ERROR = "Sin error";

export interface FuenteError {
  estado: string | null;
  capa?: string | null;
  errorCodigo?: string | null;
  campoFaltante?: string | null;
  mensajeAmigable?: string | null;
  errorMensaje?: string | null;
  departamento?: { nombre?: string | null } | null;
}

const FALLIDOS: ReadonlySet<string> = new Set(["ERROR", "DATOS_INCOMPLETOS", "DEPARTAMENTO_NO_HABILITADO", "INCIERTO_REQUIERE_DECISION", "SIN_RESULTADO_LOTE_CERRADO"]);

/**
 * C4: capa («RUNT» o «Impuestos») y texto amigable de una falla. El `mensajeAmigable` del servidor manda; si no viene,
 * el texto del dato faltante del RUNT o el de `MENSAJES_ERROR` por código. Nunca el `errorMensaje` del portal. Una
 * ejecución OMITIDA no tiene capa: lleva el literal de su motivo (textoOmision).
 */
export function capaYError(f: FuenteError): { capa: string | null; texto: string | null } {
  if (f.estado === "OMITIDA") return { capa: null, texto: textoOmision(f) };
  if (!f.estado || !FALLIDOS.has(f.estado)) return { capa: null, texto: null };
  const capa = f.capa ? (CAPAS[f.capa] ?? null) : null;
  const amigable = f.mensajeAmigable?.trim();
  if (amigable) return { capa, texto: amigable };
  if (f.capa === "RUNT") {
    const porCampo = f.campoFaltante && Object.prototype.hasOwnProperty.call(FALTANTES_RUNT, f.campoFaltante) ? FALTANTES_RUNT[f.campoFaltante] : null;
    return { capa, texto: porCampo ?? TEXTO_RUNT_RESPALDO };
  }
  const codigo = f.errorCodigo ?? "";
  const propio = Object.prototype.hasOwnProperty.call(MENSAJES_ERROR, codigo) ? MENSAJES_ERROR[codigo] : null;
  return { capa, texto: propio ? propio(f.departamento?.nombre?.trim() || null) : MENSAJE_ERROR_RESPALDO };
}

export interface Marca {
  texto: "Exitosa" | "Fallida" | "En curso" | "Omitida" | "No aplica";
  tono: StatusBadgeTone;
  enProceso?: boolean;
  /** Parcial: éxito con aviso (C3/C4). */
  aviso?: string;
}

export const AVISO_PARCIAL = "Faltó descargar un recibo";

/** B6: marca del acordeón. Verde «Exitosa», roja «Fallida», azul «En curso», gris «Omitida». */
export function marcaEjecucion(e: { estado: string; parcial?: boolean | null; resultadoStatus?: string | null }): Marca {
  if (itemEnCurso(e.estado)) return { texto: "En curso", tono: "info", enProceso: true };
  if (e.estado === "OMITIDA") return { texto: "Omitida", tono: "neutral" };
  if (e.estado === "NO_APLICA") return { texto: "No aplica", tono: "neutral" };
  if (e.estado === "EXITOSO") return e.parcial ? { texto: "Exitosa", tono: "success", aviso: AVISO_PARCIAL } : { texto: "Exitosa", tono: "success" };
  return { texto: "Fallida", tono: "danger" };
}

/** C6: rótulo del resultado; `sin_obligacion` lleva el motivo («Sin obligación: excluido del impuesto…»). */
export function textoResultado(resultado: string | null | undefined, motivo?: string | null): string | null {
  if (!resultado) return null;
  const base = RESULTADOS[resultado] ?? null;
  if (resultado === "sin_obligacion" && motivo && MOTIVOS_SIN_OBLIGACION[motivo]) return `${base}: ${MOTIVOS_SIN_OBLIGACION[motivo]}`;
  return base;
}

export const DISPAROS: Readonly<Record<Disparo, string>> = {
  CARGA: "Carga masiva",
  EXPRESS: "Express",
  REPROCESO: "Reproceso",
  LIQUIDAR_AHORA: "Liquidar ahora",
};

export const ORIGENES: Readonly<Record<OrigenPlaca, string>> = { EXPRESS: "Express", LOTE: "Lote", AMBOS: "Lote y express" };

export const ORIGENES_CONTACTO: Readonly<Record<string, string>> = { RUNT: "RUNT", CONFIGURACION: "Configuración", NINGUNO: "Sin dato" };

// ── Señales (B13) ────────────────────────────────────────────────────────────────────────────────────────────────────

export const TEXTO_COACTIVO = "Deuda sin cuantificar — posible cobro coactivo, bloqueo o acuerdo de pago";
export const TEXTO_COACTIVO_OTRO_TITULAR = "Cobro coactivo a nombre de un propietario anterior";
export const TEXTO_SIN_FECHA_LIMITE = "El portal no informa fecha límite";
export const TEXTO_CAMBIO_PROPIETARIO = "Cambió el propietario";

const dias = (n: number) => `${n} ${n === 1 ? "día" : "días"}`;

/** Chip de una señal de vigencia (B13). */
export function chipSenal(s: Senal): { texto: string; tono: StatusBadgeTone } | null {
  switch (s.tipo) {
    case "VENCIDA":
      return { texto: "Vencida", tono: "danger" };
    case "RECIBO_POR_VENCER":
      return { texto: `Recibo por vencer · ${dias(s.dias ?? 0)}`, tono: "warning" };
    case "DEUDA_CAMBIO":
      return { texto: "La deuda cambió", tono: "info" };
    case "INDETERMINADA":
      return { texto: "Indeterminada: prescripción probable", tono: "neutral" };
    case "COACTIVO_O_EMBARGO":
      return { texto: s.texto?.trim() || (s.origen === "receipt_other_holder" ? TEXTO_COACTIVO_OTRO_TITULAR : TEXTO_COACTIVO), tono: "danger" };
    case "SIN_FECHA_LIMITE":
      return { texto: TEXTO_SIN_FECHA_LIMITE, tono: "neutral" };
    default:
      return null;
  }
}

/** B13: resumen de la cabecera: «1 vigencia vencida · 1 recibo vence en 10 días · deuda sin cuantificar». */
export function resumenSenales(senales: readonly Senal[]): string | null {
  const de = (t: TipoSenal) => senales.filter((s) => s.tipo === t);
  const partes: string[] = [];
  const vencidas = de("VENCIDA").length;
  if (vencidas) partes.push(`${formatoCifra(vencidas)} ${vencidas === 1 ? "vigencia vencida" : "vigencias vencidas"}`);
  const porVencer = de("RECIBO_POR_VENCER");
  if (porVencer.length) {
    const minimo = Math.min(...porVencer.map((s) => s.dias ?? 0));
    partes.push(porVencer.length === 1 ? `1 recibo vence en ${dias(minimo)}` : `${formatoCifra(porVencer.length)} recibos vencen desde ${dias(minimo)}`);
  }
  if (de("COACTIVO_O_EMBARGO").length) partes.push("deuda sin cuantificar");
  return partes.length ? partes.join(" · ") : null;
}
