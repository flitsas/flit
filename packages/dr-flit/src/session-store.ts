/**
 * Conversación guardada entre remounts del Shell (sessionStorage). Módulo liviano: lo importa el cierre de
 * sesión de cada app para borrar la conversación (`clearDrFlitSession`), sin cargar el chat.
 */
import type { DrFlitClearSession } from "./contracts";

/** La clave no cambia con la épica: el logout de las ramas existentes la sigue borrando. */
export const DR_FLIT_SESSION_STORAGE_KEY = "flit.dr-flit.session.v1";

export interface DrFlitPersistedSession<TState = unknown> {
  open: boolean;
  state: TState;
}

function canUseSessionStorage(): boolean {
  return typeof window !== "undefined" && typeof window.sessionStorage !== "undefined";
}

/** Lee lo guardado sin validar la forma del estado (eso lo hace la conversación al hidratar). */
export function readDrFlitSession(): DrFlitPersistedSession | null {
  if (!canUseSessionStorage()) return null;
  try {
    const raw = window.sessionStorage.getItem(DR_FLIT_SESSION_STORAGE_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as DrFlitPersistedSession;
    if (typeof parsed?.open !== "boolean" || !parsed.state) return null;
    return parsed;
  } catch {
    return null;
  }
}

export function saveDrFlitSession(session: DrFlitPersistedSession): void {
  if (!canUseSessionStorage()) return;
  try {
    window.sessionStorage.setItem(DR_FLIT_SESSION_STORAGE_KEY, JSON.stringify(session));
  } catch {
    // Quota / modo privado: no bloquear el chat.
  }
}

/** Al cerrar sesión, cada app llama a esto para borrar la conversación guardada. */
export const clearDrFlitSession: DrFlitClearSession = () => {
  if (!canUseSessionStorage()) return;
  try {
    window.sessionStorage.removeItem(DR_FLIT_SESSION_STORAGE_KEY);
  } catch {
    // noop
  }
};
