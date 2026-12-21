/**
 * Épica #14791 (ADR-0103) — cliente HTTP propio de DR. FLIT. Cada app lo crea con su forma de llegar a
 * `/api/v1` (`DrFlitHttpClientOptions`); el paquete no lee tokens ni depende del cliente de ninguna app.
 *
 * Un 401 NUNCA cierra la sesión del usuario (contrato §1.6): aquí no se borra ningún token ni se emite
 * «sesión expirada»; el 401 llega a quien llama como un {@link DrFlitHttpError} más.
 */
import type { DrFlitHttpClientOptions, DrFlitHttpErrorShape } from "./contracts";

export class DrFlitHttpError extends Error implements DrFlitHttpErrorShape {
  constructor(
    public readonly status: number,
    message: string,
    public readonly code: string | null,
    /** Cuerpo JSON de la respuesta (p. ej. `version` del 409/428 del consentimiento). */
    public readonly body?: unknown,
  ) {
    super(message);
    this.name = "DrFlitHttpError";
  }
}

const GENERIC_ERROR = "No se pudo completar la solicitud. Inténtalo de nuevo.";

/**
 * Mensaje amigable con la misma precedencia que el resto de la plataforma: `error` (respuestas «a mano»),
 * `detail` y `title` (ProblemDetails). Nunca filtra la ruta ni el status técnico.
 */
export function friendlyDrFlitErrorMessage(data: unknown): string {
  const d = (data ?? null) as { error?: unknown; detail?: unknown; title?: unknown } | null;
  for (const candidate of [d?.error, d?.detail, d?.title]) {
    if (typeof candidate === "string" && candidate.trim()) return candidate;
  }
  return GENERIC_ERROR;
}

async function readJson(response: Response): Promise<unknown> {
  const text = await response.text();
  if (!text) return null;
  try {
    return JSON.parse(text);
  } catch {
    return null;
  }
}

export interface DrFlitHttpClient {
  /** Ruta relativa a `/api/v1`, p. ej. `/dr-flit/chat`. */
  request<T>(path: string, init?: { method?: string; json?: unknown; form?: FormData; signal?: AbortSignal }): Promise<T>;
}

export function createDrFlitHttpClient(options: DrFlitHttpClientOptions): DrFlitHttpClient {
  const base = options.baseUrl.replace(/\/+$/, "");
  return {
    async request<T>(path: string, init: { method?: string; json?: unknown; form?: FormData; signal?: AbortSignal } = {}) {
      const headers: Record<string, string> = { ...(options.headers?.() ?? {}) };
      let body: BodyInit | undefined;
      if (init.form) body = init.form;
      else if (init.json !== undefined) {
        headers["Content-Type"] = "application/json";
        body = JSON.stringify(init.json);
      }
      const response = await fetch(`${base}${path}`, {
        method: init.method ?? (body ? "POST" : "GET"),
        headers,
        body,
        signal: init.signal,
      });
      const data = await readJson(response);
      if (!response.ok) {
        const code = typeof (data as { code?: unknown } | null)?.code === "string" ? (data as { code: string }).code : null;
        throw new DrFlitHttpError(response.status, friendlyDrFlitErrorMessage(data), code, data);
      }
      return data as T;
    },
  };
}
