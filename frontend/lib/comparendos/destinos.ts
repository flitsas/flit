/**
 * Destinos del producto Comparendos a los que enlaza el Inicio (HU #14765, Feature #14763, Épica #12553).
 * La base del host sale de `me/apps` (`code === "comparendos"`); aquí solo viven las rutas y cómo se arma el enlace.
 */

/** Código del producto en `GET /api/v1/platform/me/apps`. */
export const CODIGO_APP_COMPARENDOS = "comparendos";

/** Bandeja de Comparendos (frontend-comparendos: `app/(app)/bandeja`, que lee `?nit=` como Guid de la identificación). */
export const RUTA_BANDEJA_COMPARENDOS = "/bandeja";

/**
 * Listado de resoluciones de Comparendos (página de la HU #14759, en construcción en paralelo). Su endpoint acepta `nit`
 * como Guid o número. UNA sola constante: si la ruta final es otra, se ajusta aquí.
 */
export const RUTA_RESOLUCIONES_COMPARENDOS = "/resoluciones";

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

/**
 * Enlace `<base><ruta>?nit=<nitId>`. `nitId` es el Guid de la identificación monitoreada. Para el SuperAdmin se agrega
 * `empresa` (la bandeja de Comparendos pide la empresa a quien administra la plataforma).
 */
export function urlComparendos(base: string, ruta: string, nitId: string, empresaId?: string): string {
  const q = new URLSearchParams({ nit: nitId });
  if (empresaId) q.set("empresa", empresaId);
  return `${base}${ruta}?${q.toString()}`;
}
