// Mantenimiento de Marca Blanca en el borde del Next (orden urgente 2026-12-04). El layout ya pinta la pantalla, pero
// los middlewares redirigen antes (login de la suite, 308 del hub a Trámites): en un dominio de red cada ruta de pantalla
// responde aquí mismo con el HTML de mantenimiento. `FLIT_MANTENIMIENTO_RED=off` (runtime) lo apaga.
import { isFlitHost } from "./hosts";

/**
 * Solo un dominio público de red: los probes de Kubernetes y las llamadas internas llegan con la IP del pod o el nombre
 * del servicio (sin punto) como host y NO deben recibir la pantalla (un 503 en el probe reiniciaría los pods).
 */
export function isNetworkMaintenanceHost(host: string | null | undefined): boolean {
  if ((process.env.FLIT_MANTENIMIENTO_RED ?? "").trim().toLowerCase() === "off") return false;
  const name = (host ?? "").trim().toLowerCase().replace(/:\d+$/, "");
  if (!name.includes(".") || name.startsWith("[") || /^[\d.]+$/.test(name) || name.endsWith(".local") || name.includes(".svc")) {
    return false;
  }
  return !isFlitHost(name, process.env.FLIT_HOSTS || process.env.NEXT_PUBLIC_FLIT_HOSTS);
}

export const MAINTENANCE_HTML = `<!DOCTYPE html>
<html lang="es"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>Estamos en mantenimiento</title>
<style>
html,body{margin:0;height:100%}
body{min-height:100vh;display:flex;flex-direction:column;align-items:center;justify-content:center;gap:2rem;padding:2rem 1.5rem;box-sizing:border-box;background:#162B5B;color:#fff;text-align:center;font-family:Poppins,system-ui,-apple-system,"Segoe UI",Roboto,Arial,sans-serif}
h1{margin:0;font-size:clamp(1.75rem,5vw,3.25rem);font-weight:700;line-height:1.15}
p{margin:0;max-width:40rem;font-size:clamp(1rem,2.2vw,1.25rem);line-height:1.6;opacity:.85}
</style></head>
<body><h1>Estamos en mantenimiento</h1><p>Estamos realizando mejoras en la plataforma. Volveremos a estar disponibles muy pronto.</p></body></html>`;

export function maintenanceResponse(): Response {
  return new Response(MAINTENANCE_HTML, {
    status: 503,
    headers: { "Content-Type": "text/html; charset=utf-8", "Cache-Control": "no-store", "Retry-After": "3600" },
  });
}
