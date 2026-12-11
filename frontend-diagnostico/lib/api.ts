// Cliente HTTP de Diagnóstico. El navegador siempre habla con este mismo host: /api/v1/* pasa por el proxy de
// @flit/auth (app/api/v1/[...path]), que pone el Bearer de la sesión y lo reenvía al gateway.
import { isReauthenticating, reauthenticate } from "@flit/auth/client";
import { pareceCodigo } from "@/lib/rotulos";

export class ApiError extends Error {
  constructor(
    readonly status: number,
    message: string,
    readonly code?: string,
    /** Campo del cuerpo que incumple la regla (ErrorRegla.campo, en los 422 de la cabecera). */
    readonly campo?: string,
    /** Segundos de la cabecera Retry-After (503 CATALOGO_NO_DISPONIBLE). */
    readonly retryAfter?: number,
    /** Cuerpo JSON del error, para las claves propias de una ruta (p. ej. `departamentos` del 409 de contactos de impuesto). */
    readonly detalle?: Readonly<Record<string, unknown>>,
  ) {
    super(message);
    this.name = "ApiError";
  }
}

export interface RequestOptions {
  method?: "GET" | "POST" | "PUT" | "PATCH" | "DELETE";
  body?: unknown;
  signal?: AbortSignal;
  /** Caché del navegador para esta lectura (p. ej. "no-store" en el detalle de una consulta, D19). Sin ella, la del fetch. */
  cache?: RequestCache;
}

export const API_PREFIX = "/api/v1/diagnostico";

export async function apiFetch<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const { method = "GET", body, signal, cache } = options;
  if (isReauthenticating()) return waitForReload<T>();

  // Un FormData (multipart de la carga masiva) viaja tal cual: el navegador pone el Content-Type con su boundary.
  const multipart = typeof FormData !== "undefined" && body instanceof FormData;
  const response = await fetch(`${API_PREFIX}${path}`, {
    method,
    headers: body === undefined || multipart ? undefined : { "Content-Type": "application/json" },
    body: body === undefined ? undefined : multipart ? body : JSON.stringify(body),
    signal,
    ...(cache ? { cache } : {}),
  });
  if (response.status === 204) return undefined as T;

  const data = (await safeJson(response)) as { code?: string; error?: string; detail?: string; title?: string; campo?: string } | null;
  if (response.ok) return data as T;

  if (response.status === 401) {
    // La sesión venció o la revocaron: se pide una nueva al hub y la página se recarga sola.
    reauthenticate({ silent: true });
    if (isReauthenticating()) return waitForReload<T>();
  }

  throw new ApiError(response.status, friendlyMessage(response.status, data), data?.code, data?.campo, retryAfter(response), data ?? undefined);
}

function friendlyMessage(status: number, data: { code?: string; error?: string; detail?: string; title?: string } | null): string {
  if (status >= 500) return "Diagnóstico no respondió. Intenta de nuevo en un momento.";
  // Punto 5 (AC 6): un texto que es el código interno (o tiene su forma) nunca se muestra; se pasa al siguiente.
  const deNegocio = (texto?: string) => (texto && texto.trim() && texto !== data?.code && !pareceCodigo(texto) ? texto : undefined);
  const message = deNegocio(data?.error) ?? deNegocio(data?.detail) ?? deNegocio(data?.title);
  if (message) return message;
  if (status === 403) return "No tienes permiso para esta acción.";
  if (status === 404) return "No se encontró lo que buscas.";
  return "No se pudo completar la acción.";
}

function retryAfter(response: Response): number | undefined {
  const valor = Number.parseInt(response.headers.get("Retry-After") ?? "", 10);
  return Number.isFinite(valor) && valor >= 0 ? valor : undefined;
}

/**
 * Feature B (oleada 5, copia de la de Impuestos) — GET de un archivo (PDF) con el nombre que dice el servidor (`Content-Disposition`) o
 * `porDefecto`. No lo entrega al navegador: quien llama decide (y muestra el nombre). En un error, el mensaje es el texto
 * del servidor (`detail`, `message`, `title`, `error`) si es una frase y no un código; si no hay, va vacío y el botón usa
 * su texto («No se pudo generar el PDF…», «No tienes permiso…»). A diferencia de `apiFetch`, un 500 con `detail`
 * (H-1) se muestra: lo redactó el servidor para el usuario.
 */
export async function apiGetArchivo(
  path: string,
  porDefecto: string,
  options: { signal?: AbortSignal } = {},
): Promise<{ blob: Blob; filename: string }> {
  if (isReauthenticating()) return waitForReload();
  const response = await fetch(`${API_PREFIX}${path}`, { method: "GET", cache: "no-store", signal: options.signal });
  if (!response.ok) {
    if (response.status === 401) {
      reauthenticate({ silent: true });
      if (isReauthenticating()) return waitForReload();
    }
    const data = (await safeJson(response)) as Record<string, unknown> | null;
    const frase = (v: unknown): v is string => typeof v === "string" && v.trim() !== "" && v !== data?.code && !pareceCodigo(v);
    // Con 5xx solo vale `detail` (el H-1 del PDF): un 502 del gateway o un ProblemDetails genérico traen `title` en inglés
    // («Bad Gateway», «Internal Server Error»), que no se le muestra a nadie; sin detail, el botón pone su texto.
    const candidatos = response.status >= 500 ? [data?.detail] : [data?.detail, data?.message, data?.title, data?.error];
    const texto = candidatos.find(frase) ?? "";
    throw new ApiError(response.status, texto, typeof data?.code === "string" ? data.code : undefined);
  }
  const blob = await response.blob();
  return { blob, filename: nombreDeDisposicion(response.headers.get("Content-Disposition")) ?? porDefecto };
}

function nombreDeDisposicion(cabecera: string | null): string | null {
  if (!cabecera) return null;
  const extendido = /filename\*\s*=\s*UTF-8''([^;]+)/i.exec(cabecera);
  if (extendido) {
    try {
      return decodeURIComponent(extendido[1].trim());
    } catch {
      /* cae al filename simple */
    }
  }
  return /filename\s*=\s*"?([^";]+)"?/i.exec(cabecera)?.[1].trim() || null;
}

async function safeJson(response: Response): Promise<unknown> {
  const text = await response.text();
  if (!text) return null;
  try {
    return JSON.parse(text);
  } catch {
    return null;
  }
}

function waitForReload<T>(): Promise<T> {
  return new Promise<T>(() => {});
}
