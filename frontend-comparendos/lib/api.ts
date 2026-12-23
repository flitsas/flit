// Cliente HTTP de Comparendos. El navegador siempre habla con este mismo host: /api/v1/* pasa por el proxy de
// @flit/auth (app/api/v1/[...path]), que pone el Bearer de la sesión y lo reenvía al gateway.
import { isReauthenticating, reauthenticate } from "@flit/auth/client";

export class ApiError extends Error {
  constructor(
    readonly status: number,
    message: string,
    readonly code?: string,
    readonly data?: unknown,
  ) {
    super(message);
    this.name = "ApiError";
  }
}

export type Query = Record<string, string | number | boolean | string[] | undefined | null>;

export interface RequestOptions {
  method?: "GET" | "POST" | "PUT" | "PATCH" | "DELETE";
  body?: unknown;
  query?: Query;
  signal?: AbortSignal;
}

export const API_PREFIX = "/api/v1/comparendos";

/** URL relativa con la query serializada (los arrays repiten el parámetro, como espera Minimal API). */
export function buildUrl(path: string, query?: Query): string {
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(query ?? {})) {
    if (value === undefined || value === null || value === "") continue;
    if (Array.isArray(value)) value.forEach((item) => params.append(key, item));
    else params.set(key, String(value));
  }
  const qs = params.toString();
  return `${API_PREFIX}${path}${qs ? `?${qs}` : ""}`;
}

export async function apiFetch<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const { method = "GET", body, query, signal } = options;
  if (isReauthenticating()) return waitForReload<T>();

  const isForm = typeof FormData !== "undefined" && body instanceof FormData;
  const response = await fetch(buildUrl(path, query), {
    method,
    headers: body === undefined || isForm ? undefined : { "Content-Type": "application/json" },
    body: body === undefined ? undefined : isForm ? body : JSON.stringify(body),
    signal,
  });
  return readResponse<T>(response);
}

/** Resultado de una descarga: el archivo ya se entregó, o la API la aceptó para generarla en segundo plano (202). */
export interface ResultadoDescarga {
  aceptado: boolean;
  mensaje?: string;
}

/** Descarga un archivo (Excel, PDF) de la API y lo entrega al navegador con el nombre que diga el servidor. */
/** `nombreFijo` gana sobre el nombre que manda el servidor (las partes de la exportación de la bandeja lo arman aquí). */
export async function apiDownload(path: string, fallbackName: string, query?: Query, nombreFijo = false): Promise<ResultadoDescarga> {
  const response = await fetch(buildUrl(path, query));
  if (response.status === 202) {
    const data = (await safeJson(response)) as { mensaje?: string } | null;
    return { aceptado: true, mensaje: data?.mensaje };
  }
  if (!response.ok) await readResponse<never>(response);
  const blob = await response.blob();
  const disposition = response.headers.get("content-disposition") ?? "";
  const match = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(disposition);
  const name = match && !nombreFijo ? decodeURIComponent(match[1]) : fallbackName;
  const url = URL.createObjectURL(blob);
  const link = document.createElement("a");
  link.href = url;
  link.download = name;
  link.click();
  URL.revokeObjectURL(url);
  return { aceptado: false };
}

/** POST que devuelve un archivo (p. ej. la vista previa en PDF de una plantilla) como Blob. */
export async function apiPostBlob(path: string, body: unknown, signal?: AbortSignal): Promise<Blob> {
  const response = await fetch(buildUrl(path), {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
    signal,
  });
  if (!response.ok) await readResponse<never>(response);
  return response.blob();
}

/** GET que devuelve un archivo (p. ej. la vista previa en PDF de un DP) como Blob, para mostrarlo dentro de la página. */
export async function apiGetBlob(path: string, query?: Query, signal?: AbortSignal): Promise<Blob> {
  const response = await fetch(buildUrl(path, query), { signal });
  if (!response.ok) await readResponse<never>(response);
  return response.blob();
}

/**
 * GET que devuelve un archivo con el nombre que dice el servidor (`Content-Disposition`) o, si no llega, `fallbackName`.
 * A diferencia de `apiDownload` no lo entrega al navegador: quien llama decide (y puede mostrar el nombre). El `detail`
 * de un error del servidor sale tal cual en el mensaje.
 */
export async function apiGetArchivo(path: string, fallbackName: string, query?: Query, signal?: AbortSignal): Promise<{ blob: Blob; filename: string }> {
  const response = await fetch(buildUrl(path, query), { signal });
  if (!response.ok) await errorDeArchivo(response);
  const blob = await response.blob();
  const match = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(response.headers.get("content-disposition") ?? "");
  let filename = fallbackName;
  if (match) {
    try {
      filename = decodeURIComponent(match[1]);
    } catch {
      filename = match[1];
    }
  }
  return { blob, filename };
}

/**
 * Error de una descarga (Feature B, alineado con Impuestos y Diagnóstico). Texto del servidor en este orden: `detail` →
 * `message` → el primero de `errors` → `error` (solo si es una frase, no un código) → `title`. Con 5xx solo `detail` (el
 * H-1 del PDF): un 502 del gateway trae `title` en inglés («Bad Gateway») que no se muestra. Sin texto: un 403 dice que
 * falta permiso; lo demás va vacío y el botón pone su mensaje («No se pudo generar el PDF …»).
 */
async function errorDeArchivo(response: Response): Promise<never> {
  if (response.status === 401) {
    reauthenticate({ silent: true });
    if (isReauthenticating()) return waitForReload<never>();
  }
  const data = (await safeJson(response)) as Record<string, unknown> | null;
  const frase = (v: unknown): v is string => typeof v === "string" && v.trim() !== "";
  const errores = data?.errors;
  const primerError = Array.isArray(errores)
    ? (errores as Array<{ message?: unknown }>)[0]?.message
    : errores && typeof errores === "object"
      ? Object.values(errores as Record<string, unknown>).flat()[0]
      : undefined;
  const errorFrase = frase(data?.error) && /\s/.test(data.error.trim()) ? data.error : undefined;
  const candidatos = response.status >= 500 ? [data?.detail] : [data?.detail, data?.message, primerError, errorFrase, data?.title];
  const texto = candidatos.find(frase) ?? (response.status === 403 ? "No tienes permiso para descargar este PDF." : "");
  throw new ApiError(response.status, texto, typeof data?.code === "string" ? data.code : undefined, data as never);
}

/** Abre en otra pestaña un PDF que entrega la API por GET (vistas previas). La pestaña se pide antes del fetch para que
 * el navegador no la bloquee como ventana emergente. */
export async function apiAbrirPdf(path: string, query?: Query): Promise<void> {
  const ventana = window.open("", "_blank");
  try {
    const response = await fetch(buildUrl(path, query));
    if (!response.ok) await readResponse<never>(response);
    const url = URL.createObjectURL(await response.blob());
    if (ventana) ventana.location.href = url;
    else window.open(url, "_blank");
    setTimeout(() => URL.revokeObjectURL(url), 60_000);
  } catch (e) {
    ventana?.close();
    throw e;
  }
}

async function readResponse<T>(response: Response): Promise<T> {
  if (response.status === 204) return undefined as T;

  const data = (await safeJson(response)) as
    | { code?: string; error?: string; detail?: string; title?: string; errors?: Record<string, string[]> }
    | null;
  if (response.ok) return data as T;

  if (response.status === 401) {
    // La sesión venció o la revocaron: se pide una nueva al hub y la página se recarga sola.
    reauthenticate({ silent: true });
    if (isReauthenticating()) return waitForReload<T>();
  }

  throw new ApiError(response.status, friendlyMessage(response.status, data), data?.code, data);
}

function friendlyMessage(
  status: number,
  data: { error?: string; detail?: string; title?: string; errors?: Record<string, string[]> } | null,
): string {
  // DP 2.0: una ruta acordada que aún no está. El servidor nombra la pieza del sprint; a la gestora no le dice nada.
  if (status === 501) return "Esta función todavía no está disponible.";
  const validation = data?.errors ? Object.values(data.errors).flat()[0] : undefined;
  const message = data?.error ?? data?.detail ?? validation ?? data?.title;
  if (message) return message;
  if (status === 403) return "No tienes permiso para esta acción.";
  if (status === 404) return "No se encontró lo que buscas.";
  if (status >= 500) return "El servicio de comparendos no respondió. Intenta de nuevo en un momento.";
  return "No se pudo completar la acción.";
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
