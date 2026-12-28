// Lógica pura de «Canal de cada organismo» (DP 2.0, S4.3): qué se guarda, a quién llegaría la carta y qué falta.
import type { CanalOrganismo, CorreoOrganismo, DatosCanalOrganismo } from "@/lib/cartasDp";

/** Reciben peticiones: son los destinatarios. Los demás van en copia. La misma regla de la API (`CanalesDp.Resolver`). */
const USOS_DESTINO = ["Peticiones", "PeticionesTransito"];
const COPIAS_MAXIMO = 6;
export const CORREOS_MAXIMO = 10;

const CORREO = /^[^\s@,;]+@[^\s@,;]+\.[^\s@,;]+$/;

export interface ReparteCorreos {
  destino: string[];
  copia: string[];
  /** Los que no alcanzan a ir: van en copia hasta seis. */
  sobran: number;
}

/** A quién se le escribe con lo que hay en el directorio. Sin un correo de peticiones la API usa el de radicación del catálogo. */
export function repartirCorreos(correos: CorreoOrganismo[]): ReparteCorreos {
  const escritos = correos.map((c) => ({ correo: c.correo.trim().toLowerCase(), uso: c.uso })).filter((c) => c.correo);
  // Un correo puede venir con dos usos: con que uno sea de peticiones, la carta va dirigida a él.
  const destino = [...new Set(escritos.filter((c) => USOS_DESTINO.includes(c.uso)).map((c) => c.correo))];
  const otros = [...new Set(escritos.map((c) => c.correo))].filter((correo) => !destino.includes(correo));
  return { destino, copia: otros.slice(0, COPIAS_MAXIMO), sobran: Math.max(0, otros.length - COPIAS_MAXIMO) };
}

export const datosDeCanal = (c: CanalOrganismo): DatosCanalOrganismo => ({
  canal: c.canal,
  correos: c.correos,
  enlacePortal: c.enlacePortal,
  instrucciones: c.instrucciones,
  sitioOficial: c.sitioOficial,
  nombreOficial: c.nombreOficial,
  direccion: c.direccion,
  comprobado: c.comprobado,
});

const limpio = (v: string | null) => v?.trim() || null;

/** Como viaja: sin espacios sobrantes, correos en minúscula y sin renglones vacíos. */
export function normalizarCanal(d: DatosCanalOrganismo): DatosCanalOrganismo {
  return {
    canal: d.canal,
    correos: d.correos.map((c) => ({ correo: c.correo.trim().toLowerCase(), uso: c.uso })).filter((c) => c.correo),
    enlacePortal: limpio(d.enlacePortal),
    instrucciones: limpio(d.instrucciones),
    sitioOficial: limpio(d.sitioOficial),
    nombreOficial: limpio(d.nombreOficial),
    direccion: limpio(d.direccion),
    comprobado: d.comprobado,
  };
}

/** Solo direcciones web: el enlace se abre con un clic desde la carta. */
function esWeb(v: string): boolean {
  try {
    return ["https:", "http:"].includes(new URL(v).protocol);
  } catch {
    return false;
  }
}

export function erroresCanal(datos: DatosCanalOrganismo): string[] {
  const d = normalizarCanal(datos);
  const errores: string[] = [];
  const malos = d.correos.filter((c) => !CORREO.test(c.correo));
  if (malos.length > 0) errores.push(`Revisa ${malos.length === 1 ? "este correo" : "estos correos"}: ${malos.map((c) => c.correo).join(", ")}.`);
  const vistos = new Set<string>();
  const repetidos = new Set(d.correos.filter((c) => vistos.size === vistos.add(c.correo).size).map((c) => c.correo));
  if (repetidos.size > 0) errores.push(`Hay correos repetidos: ${[...repetidos].join(", ")}.`);
  if (d.canal === "Portal" && !d.enlacePortal) errores.push("Escribe el enlace del portal: es a donde va la gestora a radicar.");
  if (d.enlacePortal && !esWeb(d.enlacePortal)) errores.push("El enlace del portal debe ser una dirección web completa (https://…).");
  if (d.sitioOficial && !esWeb(d.sitioOficial)) errores.push("El sitio oficial debe ser una dirección web completa (https://…).");
  return errores;
}

export const cambioCanal = (a: DatosCanalOrganismo, b: DatosCanalOrganismo) => JSON.stringify(normalizarCanal(a)) !== JSON.stringify(normalizarCanal(b));
