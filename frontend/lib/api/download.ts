// Descarga de archivos binarios desde la API (HU #10249). El cliente JSON (`apiFetch`)
// no sirve para respuestas binarias (Excel/PDF), así que este helper hace `fetch`,
// adjunta el JWT, valida el status y dispara la descarga en el navegador.
import { API_BASE_URL, friendlyErrorMessage, getToken } from "./client";
import { sessionAwareBase } from "@/lib/api/base-url";
import { ApiError } from "./types";

export interface DownloadOptions {
  method?: string;
  query?: Record<string, string | number | boolean | undefined | null>;
  body?: unknown;
  signal?: AbortSignal;
  /** Nombre usado si la respuesta no trae `Content-Disposition`. */
  fallbackFilename: string;
  /**
   * Nombres de headers de respuesta a capturar y devolver (HU #10471). Útil para
   * endpoints de descarga binaria que además exponen metadata en headers custom
   * (p. ej. `X-Impronta-Radicado`/`X-Impronta-Hash`), ya que el body de la respuesta
   * es el binario y no puede llevar JSON. Si se omite, la función devuelve `void`
   * como antes (comportamiento sin cambios para `exportAnalyticsExcel`/`exportExecutivePdf`).
   */
  captureHeaders?: readonly string[];
}

/** Pide el archivo y valida el status: lanza `ApiError` con el mensaje del ProblemDetails ante 4xx/5xx. */
async function pedirArchivo(path: string, options: Omit<DownloadOptions, "fallbackFilename" | "captureHeaders">): Promise<Response> {
  const { method = "GET", query, body, signal } = options;
  const base = sessionAwareBase(API_BASE_URL) || (typeof window !== "undefined" ? window.location.origin : "http://localhost:3000");
  const url = new URL(path, base);

  if (query) {
    for (const [key, value] of Object.entries(query)) {
      if (value !== undefined && value !== null && value !== "") {
        url.searchParams.set(key, String(value));
      }
    }
  }

  const token = getToken();
  const headers: Record<string, string> = {};
  if (body !== undefined) headers["Content-Type"] = "application/json";
  if (token) headers.Authorization = `Bearer ${token}`;

  const response = await fetch(url.toString(), {
    method,
    headers,
    body: body === undefined ? undefined : JSON.stringify(body),
    signal,
  });

  if (!response.ok) {
    let detail: unknown = null;
    try {
      const text = await response.text();
      detail = text ? JSON.parse(text) : null;
    } catch {
      /* respuesta de error sin cuerpo JSON */
    }
    // El mensaje sale del ProblemDetails del backend (error/detail/title), nunca de la ruta
    // interna del endpoint (Bug #11626 — este sitio interpolaba literalmente `path`).
    throw new ApiError(response.status, mensajeDeError(detail as Record<string, unknown> | null), detail);
  }

  return response;
}

/**
 * Texto del error para el usuario. Feature B: además del ProblemDetails (`detail`/`title`), algunas pantallas responden
 * con su propio cuerpo — `{code, message}`, `{error, message}` o `{errors:[{field, message}]}` (422) — y ahí el texto
 * legible va en `message`. Orden: detail → message → errors[0].message → error (si es frase, no un código como
 * `OUT_OF_SCOPE`) → title.
 */
export function mensajeDeError(data: Record<string, unknown> | null | undefined): string {
  const texto = (v: unknown): v is string => typeof v === "string" && v.trim() !== "";
  // El 401 de sesión vencida trae `message` en inglés («Session expired. Please sign in again.»): el mismo texto en
  // español que ya usan los reportes (antes de la Feature B salía el genérico; nunca el inglés).
  if (data?.code === "SESSION_EXPIRED") return "Tu sesión expiró. Vuelve a iniciar sesión.";
  const primerError = Array.isArray(data?.errors) ? (data.errors as Array<{ message?: unknown }>)[0]?.message : undefined;
  // `error` (si es frase) va ANTES que `title`: un ProblemDetails puede traer `title` genérico en inglés («Bad Request»)
  // y la frase para el usuario en `error`, como mostraba `friendlyErrorMessage` en todas las descargas de `downloadFile`.
  const errorFrase = texto(data?.error) && /\s/.test(data.error.trim()) ? data.error : undefined;
  for (const c of [data?.detail, data?.message, primerError, errorFrase, data?.title]) if (texto(c)) return c;
  return friendlyErrorMessage(null);
}

/**
 * Descarga un archivo de la API. Lanza `ApiError` con el status del backend ante
 * 4xx/5xx (AC3) para que el caller muestre el error sin bloquear la pantalla.
 */
export async function downloadFile(
  path: string,
  options: DownloadOptions & { captureHeaders: readonly string[] },
): Promise<Record<string, string | null>>;
export async function downloadFile(path: string, options: DownloadOptions): Promise<void>;
export async function downloadFile(
  path: string,
  options: DownloadOptions,
): Promise<void | Record<string, string | null>> {
  const { fallbackFilename, captureHeaders } = options;
  const response = await pedirArchivo(path, options);

  const blob = await response.blob();
  const filename = parseFilename(response.headers.get("Content-Disposition")) ?? fallbackFilename;
  triggerBrowserDownload(blob, filename);

  if (captureHeaders) {
    const captured: Record<string, string | null> = {};
    for (const name of captureHeaders) {
      captured[name] = response.headers.get(name);
    }
    return captured;
  }
}

/**
 * Feature B (PDF de tracking) — pide un archivo y lo devuelve con su nombre (`Content-Disposition` o
 * `fallbackFilename`) SIN dispararlo en el navegador: quien llama lo guarda con `guardarBlob` (revoke diferido) y
 * puede mostrar el nombre. Mismo JWT, URL y errores que `downloadFile` (el `detail` del servidor tal cual).
 */
export async function obtenerArchivo(
  path: string,
  options: Pick<DownloadOptions, "query" | "signal" | "fallbackFilename">,
): Promise<{ blob: Blob; filename: string }> {
  const response = await pedirArchivo(path, options);
  const blob = await response.blob();
  return { blob, filename: parseFilename(response.headers.get("Content-Disposition")) ?? options.fallbackFilename };
}

/** Extrae el nombre de archivo de un header `Content-Disposition`, si existe. */
function parseFilename(header: string | null): string | null {
  if (!header) return null;
  const utf8 = /filename\*=UTF-8''([^;]+)/i.exec(header);
  if (utf8?.[1]) return decodeURIComponent(utf8[1]);
  const plain = /filename="?([^";]+)"?/i.exec(header);
  return plain?.[1] ?? null;
}

/** Crea un enlace temporal y dispara la descarga del blob. No-op en SSR. */
function triggerBrowserDownload(blob: Blob, filename: string): void {
  if (typeof document === "undefined" || typeof URL.createObjectURL !== "function") return;
  const objectUrl = URL.createObjectURL(blob);
  const anchor = document.createElement("a");
  anchor.href = objectUrl;
  anchor.download = filename;
  document.body.appendChild(anchor);
  anchor.click();
  anchor.remove();
  URL.revokeObjectURL(objectUrl);
}
