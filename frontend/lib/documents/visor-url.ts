import { resolveApiUrl } from "@/lib/api/client";

/**
 * Bug #14912 — `visorUrl` del preview-url llega como ruta relativa del API (`/api/v1/visor-documento/{ticket}/{nombre}`).
 * Se resuelve con el mismo criterio que el resto de llamadas al API (host FLIT → api.<env>, marca blanca →
 * mismo origen, local → origen de la página). Si llegara absoluta solo se acepta cuando su origen es el del
 * API; si no, se ignora (`null`) y el llamador cae al blob de siempre.
 */
export function resolverVisorUrl(visorUrl: string | null | undefined): string | null {
  const bruto = visorUrl?.trim();
  if (!bruto) return null;
  try {
    const base = new URL(resolveApiUrl("/"));
    const url = new URL(bruto, base);
    if (url.origin !== base.origin) return null;
    if (!url.pathname.startsWith("/api/v1/visor-documento/")) return null;
    return url.toString();
  } catch {
    return null;
  }
}
