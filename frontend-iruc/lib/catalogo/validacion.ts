import type { BorradorServicio } from "./tipos";

export const PASOS = ["Datos", "Proveedor", "Endpoint", "Mapeo", "Revisión"] as const;

export type ErroresPaso = Partial<Record<keyof BorradorServicio, string>>;

const vacio = (v: string) => v.trim() === "";
const OBLIGATORIO = "Este campo es obligatorio.";

/** Valida un paso (0-based). Devuelve los errores por campo; vacío = puede avanzar. */
export function validarPaso(paso: number, b: BorradorServicio): ErroresPaso {
  const e: ErroresPaso = {};
  if (paso === 0) {
    if (vacio(b.nombre)) e.nombre = OBLIGATORIO;
    if (vacio(b.categoria)) e.categoria = "Elige una categoría.";
  } else if (paso === 1) {
    if (vacio(b.proveedor)) e.proveedor = "Elige un proveedor.";
    if (vacio(b.credencial)) e.credencial = OBLIGATORIO;
  } else if (paso === 2) {
    if (vacio(b.url)) e.url = OBLIGATORIO;
    else if (!/^https:\/\/[^\s/]+\.[^\s]+$/i.test(b.url.trim())) e.url = "Escribe una URL https válida.";
    if (vacio(b.metodo)) e.metodo = "Elige un método.";
  } else if (paso === 3) {
    if (vacio(b.campoOrigen)) e.campoOrigen = OBLIGATORIO;
    if (vacio(b.campoDestino)) e.campoDestino = OBLIGATORIO;
  }
  return e;
}

/** Revisión final: todos los pasos anteriores deben estar completos. */
export function validarTodo(b: BorradorServicio): number | null {
  for (let p = 0; p < 4; p += 1) if (Object.keys(validarPaso(p, b)).length > 0) return p;
  return null;
}
