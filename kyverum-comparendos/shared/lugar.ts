/**
 * Compara el lugar de una infracción con la dirección de un punto de fotodetección. Las dos vienen escritas a mano
 * por entidades distintas, así que se comparan por sus pares de vía y número («CALLE 80», «CARRERA 43F»): coincidir
 * en palabras sueltas no basta, porque «Calle 80 con Avenida 35» y «Avenida 80 con Calle 35» son lugares distintos.
 */
import { normalizar } from "./autorizacion";

const VIAS: Record<string, string> = {
  CALLE: "CALLE", CL: "CALLE", CLL: "CALLE", CLLE: "CALLE", CARRERA: "CARRERA", CR: "CARRERA", CRA: "CARRERA", KR: "CARRERA", KRA: "CARRERA", CRR: "CARRERA",
  AVENIDA: "AVENIDA", AV: "AVENIDA", AVDA: "AVENIDA", AVE: "AVENIDA", DIAGONAL: "DIAGONAL", DG: "DIAGONAL", DIAG: "DIAGONAL",
  TRANSVERSAL: "TRANSVERSAL", TV: "TRANSVERSAL", TR: "TRANSVERSAL", TRANSV: "TRANSVERSAL", CIRCULAR: "CIRCULAR", CIRC: "CIRCULAR",
  KILOMETRO: "KILOMETRO", KM: "KILOMETRO", AUTOPISTA: "AUTOPISTA", AUT: "AUTOPISTA", AUTOP: "AUTOPISTA",
};
const SENTIDOS: Record<string, string> = { SUR: "SUR", S: "SUR", NORTE: "NORTE", N: "NORTE", ESTE: "ESTE", OESTE: "OESTE" };
/** Palabras que pueden ir entre la vía y su número: «Calle No. 45», «Carrera # 52». */
const ENTRE = new Set(["NO", "NRO", "NUM", "NUMERO", "N"]);

type Lugar = { pares: Set<string>; vias: Map<string, string>; sentidos: Set<string> };
export function leer(direccion: string): Lugar {
  const palabras = normalizar(direccion).split(" ").filter(Boolean);
  const pares = new Set<string>(), vias = new Map<string, string>(), sentidos = new Set<string>();
  for (let i = 0; i < palabras.length; i += 1) {
    const via = VIAS[palabras[i]];
    if (via) {
      let j = i + 1;
      while (j < palabras.length && ENTRE.has(palabras[j])) j += 1;
      const numero = palabras[j];
      if (numero && /^\d+[A-Z]{0,3}$/.test(numero)) {
        // «17 A» se escribe también «17A»: la letra suelta que sigue al número es parte de él.
        const letra = /^[A-Z]$/.test(palabras[j + 1] ?? "") && !SENTIDOS[palabras[j + 1]] ? palabras[j + 1] : "";
        const valor = numero + letra;
        pares.add(`${via} ${valor}`);
        if (!vias.has(via)) vias.set(via, valor);
        i = j + (letra ? 1 : 0);
        continue;
      }
    }
    if (SENTIDOS[palabras[i]] && i > 0 && /\d/.test(palabras[i - 1] + (palabras[i - 2] ?? ""))) sentidos.add(SENTIDOS[palabras[i]]);
  }
  return { pares, vias, sentidos };
}

/**
 * De 0 a 1: qué tanto coinciden dos lugares. Es 0 si no comparten ningún par de vía y número, si una misma vía lleva
 * números distintos («Calle 100» frente a «Calle 10») o si el sentido no coincide («Calle 12» frente a «Calle 12 Sur»).
 */
export function parecido(a: string, b: string): number {
  const x = leer(a), y = leer(b);
  if (x.pares.size === 0 || y.pares.size === 0) return 0;
  for (const [via, numero] of x.vias) if (y.vias.has(via) && y.vias.get(via) !== numero && ![...y.pares].includes(`${via} ${numero}`)) return 0;
  if ([...x.sentidos].join() !== [...y.sentidos].join()) return 0;
  const comunes = [...x.pares].filter(par => y.pares.has(par)).length;
  return comunes / Math.min(x.pares.size, y.pares.size);
}

/** El punto cuya dirección corresponde al lugar, si hay uno solo que coincida por completo. */
export function puntoDe<T extends { direccion: string }>(lugar: string, puntos: T[]): T | null {
  const medidos = puntos.map(punto => ({ punto, valor: parecido(lugar, punto.direccion) })).filter(item => item.valor === 1);
  return medidos.length === 1 ? medidos[0].punto : null;
}
