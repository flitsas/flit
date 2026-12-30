import { formatoPesos, ZONA_COLOMBIA } from "@/lib/format/date";
import type { DescuentoPorVencer, Movimiento, Seguimiento } from "./tipos";

const partes = (instante: string, opciones: Intl.DateTimeFormatOptions) => new Intl.DateTimeFormat("es-CO", { timeZone: ZONA_COLOMBIA, ...opciones }).format(new Date(instante));
const mayuscula = (s: string) => s.charAt(0).toUpperCase() + s.slice(1);
/** «Bello y Medellín», «Bello e Itagüí». */
const par = (a: string, b: string) => `${a} ${/^([ií]|h[ií](?![ae]))/i.test(b) ? "e" : "y"} ${b}`;
/** Una fecha sin hora se lee al mediodía de Colombia para que no se corra de día. */
const mediodia = (dia: string) => `${dia}T12:00:00-05:00`;

/** «29 de diciembre de 2026», como la escribe el servidor en el asunto. */
export const fechaLarga = (dia: string): string => partes(mediodia(dia), { day: "numeric", month: "long", year: "numeric" });

/** «Martes 29, 7:10 a. m.» */
export function diaYHora(instante: string): string {
  const dia = `${partes(instante, { weekday: "long" })} ${partes(instante, { day: "numeric" })}`;
  return `${mayuscula(dia)}, ${partes(instante, { hour: "numeric", minute: "2-digit", hour12: true })}`;
}

/** «Hoy» o «Jueves 31 de diciembre». */
export function diaDeVencimiento(dia: string, hoy: string): string {
  if (dia === hoy) return "Hoy";
  return mayuscula(`${partes(mediodia(dia), { weekday: "long" })} ${partes(mediodia(dia), { day: "numeric", month: "long" })}`);
}

/** Instante ISO → lo que espera un `datetime-local`, en hora de Colombia (UTC-5 todo el año). */
export function aCampoFechaHora(instante: string): string {
  return new Date(new Date(instante).getTime() - 5 * 3_600_000).toISOString().slice(0, 16);
}

export function pieConsultas({ corrieron, noCorrieron, pendientes, fallas, enCurso, conSimit, municipios }: Seguimiento["consultas"]): string {
  const vigentes = [...new Set(fallas.filter((f) => f.vigente).map((f) => f.fuente))];
  if (vigentes.length === 1) return `Falla ${vigentes[0]}`;
  if (vigentes.length > 1) return vigentes.length === 2 ? `Fallan ${par(vigentes[0]!, vigentes[1]!)}` : `Fallan ${vigentes.length} fuentes`;
  if (noCorrieron > 0) return noCorrieron === 1 ? "Una no corrió" : `${noCorrieron} no corrieron`;
  if (enCurso > 0) return enCurso === 1 ? "Una sigue corriendo" : `${enCurso} siguen corriendo`;
  if (corrieron === 0) return pendientes > 0 ? "Todavía no corren" : "No hubo consultas";
  if (fallas.length === 0 && !conSimit && municipios === 0) return "Sin NIT ni placas para consultar";
  const recuperadas = [...new Set(fallas.map((f) => f.fuente))];
  return recuperadas.length === 0 ? "Todas respondieron" : recuperadas.length === 1 ? `${mayuscula(recuperadas[0]!)} ya se recuperó` : "Las que fallaron ya se recuperaron";
}

export function pieActivos({ activos, activosAlInicio, periodo }: Seguimiento): string {
  if (activos === activosAlInicio) return periodo.desdeElCorte ? "Igual que en el corte anterior" : "Igual que al inicio del periodo";
  return periodo.desdeElCorte ? `Antes había ${activosAlInicio.toLocaleString("es-CO")}` : `Al inicio había ${activosAlInicio.toLocaleString("es-CO")}`;
}

export function pieMovimientos(filas: Movimiento[]): string {
  if (filas.length === 0) return "Sin novedades";
  const total = filas.reduce((s, f) => s + (f.valor ?? 0), 0);
  return total > 0 ? `Suman ${formatoPesos(total)}` : "Sin valor registrado";
}

export function pieDescuentos(filas: DescuentoPorVencer[], hoy: string, hastaAhora: boolean): string {
  if (filas.length === 0) return hastaAhora ? "Ninguno por ahora" : "Ninguno en esos días";
  const deHoy = filas.filter((f) => f.vence === hoy).length;
  if (deHoy > 0) return deHoy === 1 ? "Uno vence hoy" : `${deHoy} vencen hoy`;
  const primero = filas.reduce((a, b) => (b.vence < a.vence ? b : a)).vence;
  const dia = `el ${partes(mediodia(primero), { weekday: "long" })} ${partes(mediodia(primero), { day: "numeric" })}`;
  // Si no vencen todos ese día, dice cuántos: «El miércoles 30» debajo de un 3 se leería como que vencen los tres.
  const ese = filas.filter((f) => f.vence === primero).length;
  return ese === filas.length ? mayuscula(dia) : ese === 1 ? `Uno vence ${dia}` : `${ese} vencen ${dia}`;
}
