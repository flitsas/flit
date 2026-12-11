import type { TramiteMarcado } from './tipos';

/** Tope de trámites por carga (§5, `maxTramites`). */
export const MAX_TRAMITES_CARGA = 100;

/** Estados en los que el trámite admite adjuntar documentos (borrador y subsanación). */
const ESTADOS_ELEGIBLES: ReadonlySet<string> = new Set(['borrador', 'subsanacion']);

export function esElegibleParaCarga(t: Pick<TramiteMarcado, 'estado'>): boolean {
  return ESTADOS_ELEGIBLES.has(t.estado);
}

export interface SeleccionParaCarga {
  /** Los que entran a la ventana (elegibles, hasta el tope). */
  entran: TramiteMarcado[];
  /** Marcados que no admiten carga (otro estado). */
  noElegibles: number;
  /** Elegibles que sobran por pasar el tope. */
  excedidos: number;
  /** Compañías distintas entre los que entran (el Super Admin carga de una a la vez). */
  tenants: string[];
}

export function resolverSeleccionParaCarga(
  marcados: readonly TramiteMarcado[],
  max: number = MAX_TRAMITES_CARGA,
): SeleccionParaCarga {
  const elegibles = marcados.filter(esElegibleParaCarga);
  const entran = elegibles.slice(0, max);
  const tenants = [...new Set(entran.map((t) => t.tenantId).filter((x): x is string => !!x))];
  return {
    entran,
    noElegibles: marcados.length - elegibles.length,
    excedidos: Math.max(0, elegibles.length - max),
    tenants,
  };
}

export const TEXTO_SIN_ELEGIBLES = 'Solo se pueden cargar documentos en borradores y trámites en subsanación.';
export const TEXTO_ELIGE_COMPANIA =
  'Elige una compañía: la carga es de una sola compañía a la vez.';

export function textoNoElegibles(k: number): string {
  return k === 1
    ? '1 trámite no admite carga (solo borrador y subsanación) y quedó fuera.'
    : `${k} trámites no admiten carga (solo borrador y subsanación) y quedaron fuera.`;
}

export function textoExcedidos(): string {
  return 'Máximo 100 trámites por carga. Entraron los primeros 100 de tu selección; los demás quedaron fuera. Usa primero el zip con estos 100 o reduce la selección y carga el resto en otra tanda.';
}

export function tituloVentana(n: number): string {
  return `Cargar documentos · ${n} trámite${n === 1 ? '' : 's'}`;
}

/** Texto del botón: con recorte muestra cuántos entran. */
export function etiquetaBoton(entran: number, contador: number): string {
  return entran > 0 && entran !== contador ? `Cargar documentos (${entran})` : 'Cargar documentos';
}
