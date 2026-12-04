/**
 * Destinos de los listados por NIT del dashboard (HU #14765, Feature #14763, Épica #12553). Cuelgan de Inicio, no de
 * Trámites: el usuario llega desde el dashboard, y bajo `/inicio/…` el dock no marca «Trámites». El SuperAdmin agrega
 * `?tenantId=` con la empresa elegida.
 */

export type ListadoNit = "comparendos" | "resoluciones";

/** Prefijo de las rutas de Inicio (`/inicio` redirige al dashboard). */
export const BASE_INICIO = "/inicio";

/** Enlace al listado de comparendos o de resoluciones de un NIT. */
export function rutaListadoNit(listado: ListadoNit, nitId: string, tenantId?: string): string {
  const base = `${BASE_INICIO}/comparendos-nit/${encodeURIComponent(nitId)}/${listado}`;
  return tenantId ? `${base}?tenantId=${encodeURIComponent(tenantId)}` : base;
}

/** Vuelta al dashboard; el SuperAdmin regresa con la empresa que tenía elegida (el dashboard lee `?tenantId=`). */
export function rutaInicio(tenantId?: string): string {
  return tenantId ? `/?tenantId=${encodeURIComponent(tenantId)}` : "/";
}

/** Código del producto en `GET /api/v1/platform/me/apps`. */
export const CODIGO_APP_COMPARENDOS = "comparendos";

export interface AppParaEnlace {
  code: string;
  url: string;
  comingSoon?: boolean;
}

/** URL base de Comparendos si el usuario lo tiene y ya está desplegado; `null` si falta o es «Próximamente». */
export function baseComparendos(apps: readonly AppParaEnlace[] | null): string | null {
  const app = apps?.find((a) => a.code === CODIGO_APP_COMPARENDOS);
  if (!app || app.comingSoon || !app.url) return null;
  return app.url.replace(/\/+$/, "");
}

/** Detalle de un comparendo en la suite de Comparendos (frontend-comparendos: `/comparendos/[id]`). */
export function urlDetalleComparendo(base: string, comparendoId: string): string {
  return `${base}/comparendos/${encodeURIComponent(comparendoId)}`;
}
