/**
 * Épica #14791 (Feature C, ADR-0103 §3) — el proveedor es una sesión. Al abrir el panel se pide
 * `POST /dr-flit/session`; hoy el único modo es `turnos`, que envuelve el `POST /dr-flit/chat` de siempre.
 * Si el backend todavía no tiene la ruta (404) o falla, se cae a `turnos` con todas las capacidades
 * registradas: el chat funciona igual que antes de la épica.
 */
import { postDrFlitChat, postDrFlitSession } from "./api";
import type { DrFlitChatResponse } from "./chat-types";
import type {
  DrFlitSessionRequest,
  DrFlitSessionResponse,
  DrFlitTransport,
  DrFlitTransportTurn,
} from "./contracts";
import type { DrFlitHttpClient } from "./http";

export interface DrFlitResolvedSession extends DrFlitSessionResponse {
  /** `true` si la sesión no vino del backend (404, red o error) y se asumió `turnos`. */
  fallback: boolean;
}

export async function resolveDrFlitSession(
  http: DrFlitHttpClient,
  request: DrFlitSessionRequest,
  signal?: AbortSignal,
): Promise<DrFlitResolvedSession> {
  try {
    const response = await postDrFlitSession(http, request, signal);
    const allowed = new Set(Array.isArray(response?.capabilities) ? response.capabilities : []);
    return {
      // Modo desconocido o «externo» (Feature D, aún sin cliente): turnos.
      mode: "turnos",
      capabilities: request.capabilities.filter((id) => allowed.has(id)),
      external: null,
      fallback: response?.mode !== "turnos",
    };
  } catch {
    return { mode: "turnos", capabilities: [...request.capabilities], external: null, fallback: true };
  }
}

/** Modo `turnos`: cada mensaje es un `POST /dr-flit/chat` con el historial acotado. */
export function createTurnosTransport(
  http: DrFlitHttpClient,
  options: { routeScope?: () => string | null | undefined } = {},
): DrFlitTransport<DrFlitChatResponse> {
  return {
    mode: "turnos",
    send(message: string, history: DrFlitTransportTurn[], signal?: AbortSignal) {
      return postDrFlitChat(http, { message, history, routeScope: options.routeScope?.() ?? null }, signal);
    },
  };
}
