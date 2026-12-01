/**
 * Cambio de infractor: cuándo un comparendo de cámara se puede trasladar al conductor que lo asume y cuánto
 * descuento queda. El trámite en línea exige que el comparendo sea de fotodetección, esté pendiente y no sea por
 * seguro obligatorio ni revisión técnico-mecánica (validaciones del trámite, con respaldo en la Ley 2161 de 2021,
 * artículo 10, literales a y b). Los descuentos corren desde el recibo del comparendo por el propietario, sin contar
 * ese día: 50 % hasta el día 11 hábil y 25 % hasta el día 26 hábil (Ley 769 de 2002, artículos 136 y 137: 5 + 6 y
 * 20 + 6) y exigen el curso. Ninguna norma dice que el plazo se reinicie para el conductor: por prudencia se usa
 * el reloj del propietario. Validación contra norma del 12/11/2026.
 */
import { habilesEntre, sumarHabiles } from "./habiles";

/** Infracciones que son obligación del propietario y no admiten traslado: seguro obligatorio y técnico-mecánica. */
export const SIN_TRASLADO = ["D02", "C35"];
export const DIAS_50 = 11, DIAS_25 = 26;
export const ESTADOS_TRASLADO = ["solicitado", "aceptado", "aprobado", "rechazado"] as const;
export type EstadoTraslado = (typeof ESTADOS_TRASLADO)[number];
export const TRASLADO: Record<EstadoTraslado | "trasladado", string> = {
  solicitado: "Solicitado, falta que el conductor acepte", aceptado: "Aceptado por el conductor, falta la autoridad", aprobado: "Aprobado por la autoridad", rechazado: "Rechazado", trasladado: "Trasladado",
};
export type Tramo = "50" | "25" | "sin_descuento";
export type Elegibilidad = {
  elegible: boolean; motivo: string | null; tramo: Tramo | null;
  /** Último día del descuento vigente y días hábiles que faltan, contando hoy. */
  hasta: string | null; dias: number | null;
  /** Desde qué fecha se contó: la notificación, o la infracción cuando no hay fecha de notificación. */
  base: "notificacion" | "infraccion" | null;
};
type Hecho = { electronico: boolean | null; figura: boolean; codigo: string | null; estado: string | null; resolucion: string | null; coactivo: string | null; notificacion: string | null; fecha: string | null };
const no = (motivo: string): Elegibilidad => ({ elegible: false, motivo, tramo: null, hasta: null, dias: null, base: null });

export function elegibilidad(d: Hecho, hoy: string): Elegibilidad {
  if (!d.figura) return no("Ya no está pendiente.");
  if (d.electronico !== true) return no("Solo aplica a comparendos detectados por cámara.");
  if (d.codigo && SIN_TRASLADO.includes(d.codigo.toUpperCase())) return no("El trámite no admite las infracciones por seguro obligatorio ni revisión técnico-mecánica, que la ley pone a cargo del propietario.");
  if (d.resolucion || d.coactivo || (d.estado !== null && !/^pendiente/i.test(d.estado.trim()))) return no("Ya tiene resolución o cobro: el trámite exige que el comparendo esté pendiente.");
  if (!d.fecha) return no("No se conoce la fecha de la infracción.");
  if (d.fecha < sumarDias(hoy, -365)) return no("Pasó más de un año desde la infracción.");
  const notificada = d.notificacion && d.notificacion > "1950-01-01" && d.notificacion >= d.fecha ? d.notificacion : null;
  const desde = notificada ?? d.fecha;
  const v50 = sumarHabiles(desde, DIAS_50), v25 = sumarHabiles(desde, DIAS_25);
  const tramo: Tramo = hoy <= v50 ? "50" : hoy <= v25 ? "25" : "sin_descuento";
  const hasta = tramo === "50" ? v50 : tramo === "25" ? v25 : null;
  return { elegible: true, motivo: tramo === "sin_descuento" ? "Ya pasaron los plazos de descuento: la solicitud puede ser rechazada por fecha." : null, tramo, hasta, dias: hasta ? habilesEntre(hoy, hasta) : null, base: notificada ? "notificacion" : "infraccion" };
}
const sumarDias = (dia: string, n: number) => new Date(Date.parse(`${dia}T00:00:00Z`) + n * 86_400_000).toISOString().slice(0, 10);

/** Lo que pagaría el conductor en el tramo vigente. */
export const valorConDescuento = (sancion: number, tramo: Tramo | null) => Math.round(sancion * (tramo === "50" ? 0.5 : tramo === "25" ? 0.75 : 1));
