export const ERROR_CENTAVOS = "Tiene centavos. Escribe pesos enteros.";
export const ERROR_FORMATO = "No se reconoce el valor. Escribe solo pesos enteros, por ejemplo 279.000.";
export const ERROR_MAXIMO = "El valor máximo es 999.999.999.999.";

const MAX_DIGITOS = 12;
/** `279000`, `279.000` o `279 000`, con centavos opcionales tras la coma. */
const COMA_DECIMAL = /^(\d{4,}|[1-9]\d{0,2}(?:\.\d{3})+|[1-9]\d{0,2}(?: \d{3})+)(?:,(\d{1,2}))?$/;
/** `279000` o `279,000`, con centavos opcionales tras el punto. */
const PUNTO_DECIMAL = /^(\d{4,}|[1-9]\d{0,2}(?:,\d{3})+)(?:\.(\d{1,2}))?$/;

export type Pesos = { tipo: "vacio" } | { tipo: "valido"; valor: number } | { tipo: "error"; mensaje: string };

const error = (mensaje: string): Pesos => ({ tipo: "error", mensaje });

/**
 * Lee el texto completo de un importe en pesos enteros. Lo que no se entiende sin dudas es un error: filtrar caracteres
 * convertiría `279.000,50` en `27.900.050` (HU #15296 §6.3).
 */
export function interpretarPesos(texto: string): Pesos {
  const limpio = texto.replace(/[\u00a0\u202f]/g, " ").trim().replace(/^\$\s*/, "");
  if (limpio === "") return { tipo: "vacio" };
  let enteros = limpio;
  if (!/^\d+$/.test(limpio)) {
    const partes = COMA_DECIMAL.exec(limpio) ?? PUNTO_DECIMAL.exec(limpio);
    if (!partes) return error(ERROR_FORMATO);
    if (Number(partes[2] ?? 0) > 0) return error(ERROR_CENTAVOS);
    enteros = partes[1];
  }
  const digitos = enteros.replace(/\D/g, "").replace(/^0+(?=\d)/, "");
  return digitos.length > MAX_DIGITOS ? error(ERROR_MAXIMO) : { tipo: "valido", valor: Number(digitos) };
}
