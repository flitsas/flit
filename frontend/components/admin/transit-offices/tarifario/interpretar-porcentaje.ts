export const ERROR_PORCENTAJE = "No se reconoce el porcentaje. Escribe un número de 0 a 100, por ejemplo 1,5.";
const ERROR_RANGO = "El porcentaje debe estar entre 0 y 100.";
const ERROR_DECIMALES = "Usa hasta 4 decimales.";

/** `1`, `1,5` o `1.5`, con `%` opcional. Sin separador de miles: el máximo es 100. */
const PORCENTAJE = /^(0|[1-9]\d*)(?:[.,](\d+))?\s*%?$/;
/** `58.600` parece un importe con separador de miles: leerlo como 58,6 % cambiaría la magnitud. `1,125` y `0.500` no. */
const PARECE_IMPORTE = /^[1-9]\d*\.\d{3}\s*%?$/;
/** Un porcentaje con 4 decimales y su fracción se cuentan en millonésimas para no arrastrar error de coma flotante. */
const MILLONESIMAS = 1_000_000;

export type Porcentaje = { tipo: "vacio" } | { tipo: "valido"; valor: number } | { tipo: "error"; mensaje: string };

/**
 * Lee el texto completo de un porcentaje y entrega la fracción que espera el servidor: `1` es `0.01`. Lo que no se
 * entiende o no cabe es un error; nunca se redondea ni se recorta en silencio (HU #15318).
 */
export function interpretarPorcentaje(texto: string): Porcentaje {
  const limpio = texto.replace(/[\u00a0\u202f]/g, " ").trim();
  if (limpio === "") return { tipo: "vacio" };
  const partes = PORCENTAJE.exec(limpio);
  if (!partes || PARECE_IMPORTE.test(limpio)) return { tipo: "error", mensaje: ERROR_PORCENTAJE };
  const [, enteros, decimales = ""] = partes;
  if (Number(`${enteros}.${decimales || 0}`) > 100) return { tipo: "error", mensaje: ERROR_RANGO };
  if (decimales.length > 4) return { tipo: "error", mensaje: ERROR_DECIMALES };
  return { tipo: "valido", valor: Number(enteros + decimales.padEnd(4, "0")) / MILLONESIMAS };
}

/** Fracción como porcentaje escrito: `0.005` es `0,5`. */
export const textoPorcentaje = (tasa: number): string =>
  String(Math.round(tasa * MILLONESIMAS) / 10_000).replace(".", ",");
