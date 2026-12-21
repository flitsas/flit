/**
 * Periodos del Resumen de Reportes (HU de «Resumen por periodo»): atajos, rango en días calendario y validación.
 * Los días son YYYY-MM-DD en hora de Colombia; el servidor limita el rango a 366 días.
 */

export const DIAS_MAXIMOS = 366;

export type PeriodoResumen = "30dias" | "7dias" | "90dias" | "esteMes" | "mesPasado" | "propio";

export const OPCIONES_PERIODO_RESUMEN: { value: PeriodoResumen; label: string }[] = [
  { value: "7dias", label: "Últimos 7 días" },
  { value: "30dias", label: "Últimos 30 días" },
  { value: "90dias", label: "Últimos 90 días" },
  { value: "esteMes", label: "Este mes" },
  { value: "mesPasado", label: "Mes pasado" },
  { value: "propio", label: "Personalizado" },
];

/** El día se envía como instante en la zona de Colombia (UTC-5, sin horario de verano). */
export const inicioDelDia = (dia: string): string => `${dia}T00:00:00-05:00`;
export const finDelDia = (dia: string): string => `${dia}T23:59:59-05:00`;

const p2 = (n: number) => String(n).padStart(2, "0");
const fmt = (d: Date) => `${d.getFullYear()}-${p2(d.getMonth() + 1)}-${p2(d.getDate())}`;

/** Rango de un atajo. «Personalizado» no calcula nada: lo escribe la persona. */
export function rangoDePeriodoResumen(periodo: PeriodoResumen, hoy: Date = new Date()): { desde: string; hasta: string } {
  const dia = (d: number) => new Date(hoy.getFullYear(), hoy.getMonth(), hoy.getDate() - d);
  if (periodo === "7dias") return { desde: fmt(dia(6)), hasta: fmt(hoy) };
  if (periodo === "30dias") return { desde: fmt(dia(29)), hasta: fmt(hoy) };
  if (periodo === "90dias") return { desde: fmt(dia(89)), hasta: fmt(hoy) };
  if (periodo === "esteMes") return { desde: fmt(new Date(hoy.getFullYear(), hoy.getMonth(), 1)), hasta: fmt(hoy) };
  if (periodo === "mesPasado") return { desde: fmt(new Date(hoy.getFullYear(), hoy.getMonth() - 1, 1)), hasta: fmt(new Date(hoy.getFullYear(), hoy.getMonth(), 0)) };
  return { desde: "", hasta: "" };
}

/** Mensaje si el rango no sirve; vacío si está bien. Un lado solo (o ninguno) se deja al servidor. */
export function errorDeRango(desde: string, hasta: string): string {
  if (desde && hasta) {
    if (desde > hasta) return "La fecha inicial no puede ser posterior a la final.";
    const dias = Math.round((Date.parse(`${hasta}T00:00:00Z`) - Date.parse(`${desde}T00:00:00Z`)) / 86_400_000) + 1;
    if (dias > DIAS_MAXIMOS) return `El rango no puede superar ${DIAS_MAXIMOS} días.`;
  }
  return "";
}

/** DD/MM/YYYY de un día YYYY-MM-DD. */
export function diaLegible(dia: string): string {
  const [a, m, d] = dia.split("-");
  return `${d}/${m}/${a}`;
}

/** Texto del rango aplicado, p. ej. «Del 01/11/2026 al 30/11/2026». */
export function textoDeRango(desde: string, hasta: string): string {
  if (desde && hasta) return `Del ${diaLegible(desde)} al ${diaLegible(hasta)}`;
  if (desde) return `Desde el ${diaLegible(desde)}`;
  if (hasta) return `Hasta el ${diaLegible(hasta)}`;
  return "";
}
