/**
 * Destinos de los listados por NIT del dashboard (HU #14765, Feature #14763, Épica #12553). Viven en Trámites, bajo
 * `/tramites/comparendos-nit/<nitId>/…`; el SuperAdmin agrega `?tenantId=` con la empresa elegida.
 */

export type ListadoNit = "comparendos" | "resoluciones";

/** Enlace al listado de comparendos o de resoluciones de un NIT. */
export function rutaListadoNit(listado: ListadoNit, nitId: string, tenantId?: string): string {
  const base = `/tramites/comparendos-nit/${encodeURIComponent(nitId)}/${listado}`;
  return tenantId ? `${base}?tenantId=${encodeURIComponent(tenantId)}` : base;
}
