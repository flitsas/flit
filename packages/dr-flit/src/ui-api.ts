/**
 * Lectura de la visibilidad por producto (`GET /dr-flit/ui?producto=`). Módulo aparte a propósito: lo usa la
 * entrada siempre cargada (`useDrFlitVisibility`) y no debe arrastrar el resto del cliente (chat, casos,
 * consentimiento, adjuntos), que va en el chunk diferido del panel.
 */
import type { DrFlitProductCode, DrFlitVisibility } from "./contracts";
import type { DrFlitHttpClient } from "./http";

/** Épica #14791 — `GET /api/v1/dr-flit/ui?producto=<code>` (solo lectura). */
export function getDrFlitUi(
  http: DrFlitHttpClient,
  product: DrFlitProductCode,
  signal?: AbortSignal,
): Promise<DrFlitVisibility> {
  return http.request<DrFlitVisibility>(`/dr-flit/ui?producto=${encodeURIComponent(product)}`, { signal });
}
