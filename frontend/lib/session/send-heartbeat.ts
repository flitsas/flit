// Épica #14492, HU #14832. Envío del latido a POST /api/v1/me/session/heartbeat (sin cuerpo: el `sid` sale del token).
import { apiFetch } from "@/lib/api/client";
import { ApiError } from "@/lib/api/types";
import type { HeartbeatResult } from "./activity-heartbeat";

/**
 * Traduce la respuesta a la decisión de reintento:
 *  - 204 -> ok.
 *  - 409 SESSION_ID_UNAVAILABLE (modo legacy, el token no trae `sid`) -> stop en silencio: no hay nada que reintentar.
 *  - 401 / 403 -> stop: la sesión ya no sirve (el 401 abre la ventana de sesión expirada vía apiFetch) o el `sid` no es suyo.
 *  - red caída (fetch lanza) o 5xx / 429 -> retry (como mínimo 1 min después).
 *  - cualquier otro 4xx -> stop (reintentar no lo arregla).
 */
export async function sendHeartbeat(): Promise<HeartbeatResult> {
  try {
    await apiFetch<void>("/api/v1/me/session/heartbeat", { method: "POST" });
    return "ok";
  } catch (error) {
    if (error instanceof ApiError) {
      if (error.status >= 500 || error.status === 429 || error.status === 408) return "retry";
      return "stop";
    }
    return "retry";
  }
}
