// Cliente HTTP base contra el Gateway FLIT (HU #10194). Resuelve el token JWT,
// adjunta el header Authorization y normaliza errores 422 a ApiValidationError.
import { TOKEN_COOKIE, TOKEN_STORAGE_KEY } from "@/lib/auth/jwt";
import { isReauthenticating } from "@flit/auth/client";
import { clearToken, emitSessionExpired } from "@/lib/auth/session";
import { apiBaseForPageRoot, resolveApiBase } from "./base-url";
import { ApiError, ApiValidationError, type ValidationErrorResponse } from "./types";

// Con la raíz de la página: en app.flitsas.com la API es api.flitsas.com (ver apiBaseForPageRoot).
export const API_BASE_URL =
  apiBaseForPageRoot(process.env.NEXT_PUBLIC_API_BASE_URL ?? "");

/**
 * Arma una URL absoluta contra el API a partir de un `path` que ya trae el prefijo completo
 * (p. ej. `/api/v1/public/banners/{id}/image`). Usa `new URL(path, origin)` en vez de
 * concatenar strings: si `API_BASE_URL` trae un sufijo de path (como en DEV/QA/PDN, donde el
 * CD arma `NEXT_PUBLIC_API_BASE_URL=https://api.<env>.flitsas.online/api/v1`), un `path`
 * absoluto (con `/` inicial) reemplaza ese sufijo en vez de duplicarlo — concatenar a mano
 * produjo `/api/v1/api/v1/...` (404) en banners promocionales.
 *
 * HU #12419 — `resolveApiBase` devuelve "" en un host de red (el borde ya enruta `/api/v1/*` al
 * Gateway en el MISMO origen, #12421), así que el `origin` cae al fallback de `window.location`
 * de abajo, exactamente como en dev local sin `NEXT_PUBLIC_API_BASE_URL`. En host FLIT el
 * comportamiento es IDÉNTICO al de siempre (AC7).
 */
export function resolveApiUrl(path: string): string {
  const configuredBase = resolveApiBase(API_BASE_URL);
  const origin =
    configuredBase || (typeof window !== "undefined" ? window.location.origin : "http://localhost:3000");
  return new URL(path, origin).toString();
}

/**
 * Obtiene el JWT en cliente: primero cookie `flit_token`, luego localStorage
 * `flit:jwt`. En SSR/edge devuelve `null` (el middleware ya gobierna el acceso).
 */
export function getToken(): string | null {
  if (typeof document !== "undefined") {
    const fromCookie = readCookie(TOKEN_COOKIE);
    if (fromCookie) {
      return fromCookie;
    }
  }

  if (typeof window !== "undefined") {
    return window.localStorage.getItem(TOKEN_STORAGE_KEY);
  }

  return null;
}

/** Helper de desarrollo/tests: inyecta un JWT SuperAdmin mock en cookie + storage. */
export function setDevSuperAdminToken(sub = "11111111-1111-1111-1111-111111111111"): void {
  const header = base64Url(JSON.stringify({ alg: "none", typ: "JWT" }));
  const payload = base64Url(JSON.stringify({ sub, role: "SuperAdmin" }));
  const token = `${header}.${payload}.`;

  if (typeof document !== "undefined") {
    document.cookie = `${TOKEN_COOKIE}=${token}; path=/`;
  }
  if (typeof window !== "undefined") {
    window.localStorage.setItem(TOKEN_STORAGE_KEY, token);
  }
}

export interface RequestOptions {
  method?: string;
  body?: unknown;
  /** Los arrays se serializan repitiendo el parámetro (`userIds=a&userIds=b`), que es lo que espera el binding de Minimal API. */
  query?: Record<string, string | number | boolean | string[] | undefined | null>;
  headers?: Record<string, string>;
  signal?: AbortSignal;
  /** Recibe la respuesta cruda antes de interpretarla (p. ej. para leer cabeceras de un 204). */
  onResponse?: (response: Response) => void;
}

/**
 * Ejecuta una petición JSON contra la API. Lanza ApiValidationError en 422
 * (con `errors[]`), Error genérico en el resto de fallos. Devuelve `undefined`
 * en 204.
 */
export async function apiFetch<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const { method = "GET", body, query, headers: extraHeaders, signal, onResponse } = options;
  const configuredBase = resolveApiBase(API_BASE_URL);
  const base =
    configuredBase || (typeof window !== "undefined" ? window.location.origin : "http://localhost:3000");
  const url = new URL(path, base);

  if (query) {
    for (const [key, value] of Object.entries(query)) {
      if (value === undefined || value === null || value === "") {
        continue;
      }

      if (Array.isArray(value)) {
        for (const item of value) {
          url.searchParams.append(key, item);
        }
        continue;
      }

      url.searchParams.set(key, String(value));
    }
  }

  // Si la app ya va camino al hub por una sesión nueva, no se llama a nadie: la página está por recargarse.
  if (isReauthenticating()) return waitForReload<T>();

  const token = getToken();
  const headers: Record<string, string> = { "Content-Type": "application/json", ...extraHeaders };
  if (token) {
    headers.Authorization = `Bearer ${token}`;
  }

  const response = await fetch(url.toString(), {
    method,
    headers,
    body: body === undefined ? undefined : JSON.stringify(body),
    signal,
  });
  onResponse?.(response);

  if (response.status === 204) {
    return undefined as T;
  }

  if (response.status === 422) {
    const data = (await safeJson(response)) as
      | (ValidationErrorResponse & { detail?: string; title?: string })
      | null;
    // ProblemDetails (RFC 7807) con `detail`: no es el diccionario de validación de modelo.
    // Antes se convertía en ApiValidationError vacío y la UI perdía el motivo (p.ej. placa).
    if (typeof data?.detail === "string" && data.detail.trim()) {
      throw new ApiError(422, data.detail, data);
    }
    throw new ApiValidationError(data?.errors ?? [], 422);
  }

  if (!response.ok) {
    // Se lee el cuerpo una sola vez y se adjunta al ApiError para que el caller pueda
    // reaccionar a errores con detalle (p. ej. el 409 del soft-delete con `procedureTypes`).
    const data = (await safeJson(response)) as
      | { code?: string; reason?: string; error?: string; detail?: string; title?: string }
      | null;
    if (response.status === 401 && data?.code === "SESSION_EXPIRED") {
      // HU #10172 AC2 — sesión expirada: limpia el token y avisa al modal global.
      clearToken();
      emitSessionExpired(typeof data.reason === "string" ? data.reason : undefined);
      // HU #13004 — con la sesión de la suite el aviso pide una sesión nueva al hub y la página se recarga: la llamada
      // queda esperando en vez de fallar, así ninguna pantalla pinta «Tu sesión expiró» un instante antes de recargar.
      if (isReauthenticating()) return waitForReload<T>();
      throw new ApiError(401, "SESSION_EXPIRED");
    }
    if (response.status === 401 && data?.error === "SESSION_DOMAIN_MISMATCH") {
      // HU #12422 AC5 / #12424 (ADR-0060 D3) — el JWT se emitió para un dominio distinto del
      // sellado en esta petición (`DomainBindingMiddleware`). Se trata igual que una sesión
      // expirada: limpiar y volver al login, sin exponer nada de la red al usuario.
      clearToken();
      emitSessionExpired();
      throw new ApiError(401, "SESSION_DOMAIN_MISMATCH", data);
    }
    throw new ApiError(response.status, friendlyErrorMessage(data), data);
  }

  return (await safeJson(response)) as T;
}

/** Promesa que no se resuelve: la llamada «espera» hasta que la página se recarga con la sesión nueva. */
function waitForReload<T>(): Promise<T> {
  return new Promise<T>(() => {});
}

/**
 * Precedencia única del mensaje amigable de un error HTTP no-ok, compartida por `apiFetch` y por
 * los clientes ad-hoc que no pueden usarlo (multipart, descargas binarias): el motivo en español
 * que ya manda el backend ({ error } de los Results.Conflict/BadRequest/NotFound "a mano",
 * { detail } de un ProblemDetails con Results.Problem, o — a falta de ambos — { title } del
 * propio ProblemDetails). Sin ninguno, cae a un mensaje genérico que NUNCA filtra la ruta/status
 * técnico a quien lo ve en pantalla: un componente que hace `catch { setError(e.message) }` sin
 * más se volvería un "Error 500 al llamar /api/v1/..." ilegible para el usuario (Bug #11626).
 */
export function friendlyErrorMessage(
  data: { error?: unknown; detail?: unknown; title?: unknown } | null | undefined,
): string {
  for (const candidate of [data?.error, data?.detail, data?.title]) {
    if (typeof candidate === "string" && candidate.trim()) {
      return candidate;
    }
  }
  return "No se pudo completar la solicitud. Inténtalo de nuevo.";
}

async function safeJson(response: Response): Promise<unknown> {
  const text = await response.text();
  if (!text) return null;
  try {
    return JSON.parse(text);
  } catch {
    // HU #10797 (AC5) — una respuesta no-JSON (p. ej. la página HTML de error de desarrollo:
    // "Microsoft.EntityFrameworkCore...") no debe romper el cliente con "Unexpected token". Se
    // ignora el cuerpo no parseable; el caller recibe un ApiError con el status (mensaje legible).
    return null;
  }
}

function readCookie(name: string): string | null {
  const prefix = `${name}=`;
  for (const part of document.cookie.split(";")) {
    const trimmed = part.trimStart();
    if (trimmed.startsWith(prefix)) {
      return decodeURIComponent(trimmed.slice(prefix.length));
    }
  }
  return null;
}

function base64Url(value: string): string {
  const b64 =
    typeof btoa === "function"
      ? btoa(value)
      : Buffer.from(value, "utf8").toString("base64");
  return b64.replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}
