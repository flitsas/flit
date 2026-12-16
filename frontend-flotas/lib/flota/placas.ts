/** Lectura de placas, portada de Kyverum (shared/placas.ts); espejo de Placas.cs en core-flotas. */
export const PLACA = /^[A-Z]{3}[0-9]{2}[A-Z0-9]$|^[A-Z][0-9]{4,5}$|^[A-Z]{2}[0-9]{4}$|^[A-Z]{3}[0-9]{2}$/;
const ABREVIATURA = /^(ENE|FEB|MAR|ABR|MAY|JUN|JUL|AGO|SEP|SET|OCT|NOV|DIC|RTM|MOD|INT|SOA|VEN|TOT|COD|REF|NUM|NRO|ANO)\d{2}$/;

/** Tope de placas por solicitud y por lote que envía el navegador (el servidor admite 5.000). */
export const MAX_PLACAS = 5000;
export const LOTE_PLACAS = 4000;

export const esPlaca = (texto: string) => PLACA.test(texto) && !ABREVIATURA.test(texto);

export interface PlacasLeidas {
  placas: string[];
  descartes: string[];
  repetidas: number;
}

/** «DEF-456» y «ghi 789» se leen como una sola placa; lo que no es placa se devuelve para avisarlo. */
export function leerPlacas(texto: string): PlacasLeidas {
  const unido = texto.toUpperCase().replace(/\b([A-Z]{3})[\s-]+(\d{2,3}[A-Z]?)\b/g, "$1$2");
  const placas: string[] = [];
  const vistas = new Set<string>();
  const descartes: string[] = [];
  let repetidas = 0;
  for (const pieza of unido.split(/[^A-Z0-9]+/).filter(Boolean)) {
    if (!esPlaca(pieza)) {
      if (!descartes.includes(pieza)) descartes.push(pieza);
      continue;
    }
    if (vistas.has(pieza)) repetidas += 1;
    else {
      vistas.add(pieza);
      placas.push(pieza);
    }
  }
  return { placas, descartes, repetidas };
}
