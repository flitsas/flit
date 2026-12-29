// Lógica pura de la pantalla del envío automático de cartas (HU #14614; en cartas desde DP 2.0). La API vuelve a validar todo.
import { ApiError } from "@/lib/api";

export const TOPE_MINIMO = 1;
export const TOPE_MAXIMO = 500;
export const TOPE_POR_DEFECTO = 50;

/** null si el tope es válido: un entero de 1 a 500. */
export function errorTope(valor: number): string | null {
  return Number.isInteger(valor) && valor >= TOPE_MINIMO && valor <= TOPE_MAXIMO
    ? null
    : `El tope diario debe ser un número entero entre ${TOPE_MINIMO} y ${TOPE_MAXIMO}.`;
}

/** Qué sale solo. Cada cosa tiene su interruptor. */
export function estadoEnvios(cartas: boolean, insistencias: boolean): string {
  if (cartas && insistencias) return "Encendido";
  if (cartas) return "Solo cartas";
  return insistencias ? "Solo insistencias" : "Apagado";
}

const ERRORES: Record<string, string> = {
  CAPACIDAD_DP_INACTIVA: "Esta empresa no tiene el módulo de derechos de petición. Actívalo primero en el parametrizador de la empresa.",
  TOPE_INVALIDO: `El tope diario debe ser un número entero entre ${TOPE_MINIMO} y ${TOPE_MAXIMO}.`,
};

/** Error de la API → frase en español para la pantalla; los códigos que no conoce los deja con el mensaje de la API. */
export function mensajeError(e: unknown, porDefecto: string): string {
  if (e instanceof ApiError && e.code && ERRORES[e.code]) return ERRORES[e.code];
  return e instanceof Error && e.message ? e.message : porDefecto;
}
