/** Placas de vehículos colombianos: particulares, motos, remolques y diplomáticas. */
export const PLACA = /^[A-Z]{3}[0-9]{2}[A-Z0-9]$|^[A-Z][0-9]{4,5}$|^[A-Z]{2}[0-9]{4}$|^[A-Z]{3}[0-9]{2}$/;
/** Abreviaturas que tienen forma de placa antigua de moto (tres letras y dos números) pero no lo son. */
const NO_PLACA = /^(ENE|FEB|MAR|ABR|MAY|JUN|JUL|AGO|SEP|SET|OCT|NOV|DIC|RTM|MOD|INT|SOA|VEN|TOT|COD|REF|NUM|NRO|ANO)\d{2}$/;
export const esPlaca = (texto: string) => PLACA.test(texto) && !NO_PLACA.test(texto);
/** Placas que aparecen en un texto libre, sin repetir. «DEF-456» y «ghi 789» se leen como una sola placa. */
export const placasDeTexto = (text: string) => [...new Set(
  text.toUpperCase().replace(/\b([A-Z]{3})[\s-]+(\d{2,3}[A-Z]?)\b/g, "$1$2").split(/[^A-Z0-9]+/).filter(esPlaca),
)];
/**
 * Lee una lista de placas escrita o pegada: las placas sin repetir, lo que no es placa (para decirlo a quien la carga)
 * y cuántas venían repetidas.
 */
export function leerPlacas(text: string): { placas: string[]; descartes: string[]; repetidas: number } {
  const piezas = text.toUpperCase().replace(/\b([A-Z]{3})[\s-]+(\d{2,3}[A-Z]?)\b/g, "$1$2").split(/[^A-Z0-9]+/).filter(Boolean);
  const placas = new Set<string>(), descartes = new Set<string>();
  let repetidas = 0;
  for (const pieza of piezas) {
    if (!esPlaca(pieza)) { descartes.add(pieza); continue; }
    if (placas.has(pieza)) repetidas += 1; else placas.add(pieza);
  }
  return { placas: [...placas], descartes: [...descartes], repetidas };
}
