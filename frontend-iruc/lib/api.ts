// Cliente HTTP de IRUC. El navegador siempre habla con este mismo host: /api/v1/* pasa por el proxy de @flit/auth
// (app/api/v1/[...path]), que pone el Bearer de la sesión de IRUC y lo reenvía al gateway. Las rutas de negocio las
// nombra cada módulo en lib/<módulo>/api.ts. Patrón de frontend-impuestos (lib/api.ts), sin su lógica de empresa.

export class ApiError extends Error {
  constructor(
    readonly status: number,
    message: string,
    readonly code?: string,
    /** Errores por campo (ValidationProblem): `{ campo: ["mensaje"] }`. */
    readonly errores?: Readonly<Record<string, string[]>>,
    /** Texto de `mensaje` de los errores `{ codigo, mensaje }` de core-iruc. */
    readonly detalle?: string,
  ) {
    super(message);
    this.name = "ApiError";
  }
}

export interface RequestOptions {
  method?: "GET" | "POST" | "PUT" | "PATCH" | "DELETE";
  body?: unknown;
  signal?: AbortSignal;
  /** Base de la ruta. Por defecto el API de IRUC; el listado de compañías vive en /api/v1/admin. */
  base?: string;
}

export const API_PREFIX = "/api/v1/iruc";

export async function apiFetch<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const { method = "GET", body, signal, base = API_PREFIX } = options;
  // Un FormData (archivos) viaja tal cual: el navegador pone el Content-Type multipart con su separador.
  const esFormulario = typeof FormData !== "undefined" && body instanceof FormData;
  const response = await fetch(`${base}${path}`, {
    method,
    headers: body === undefined || esFormulario ? undefined : { "Content-Type": "application/json" },
    body: body === undefined ? undefined : esFormulario ? (body as FormData) : JSON.stringify(body),
    signal,
    cache: "no-store",
  });
  if (response.status === 204) return undefined as T;

  const data = (await safeJson(response)) as CuerpoError | null;
  if (response.ok) return data as T;
  throw errorDeApi(response.status, data);
}

/**
 * Descarga un archivo de la API. Va por `fetch` (y no con un enlace directo) para que la petición lleve la sesión y los
 * errores se puedan explicar en pantalla.
 */
export async function apiArchivo(path: string): Promise<ArrayBuffer> {
  const response = await fetch(`${API_PREFIX}${path}`, { cache: "no-store" });
  if (!response.ok) throw errorDeApi(response.status, (await safeJson(response)) as CuerpoError | null);
  return response.arrayBuffer();
}

type CuerpoError = { code?: string; title?: string; message?: string; detail?: string; errors?: Record<string, string[]>; mensaje?: string } & Record<string, unknown>;

function errorDeApi(status: number, data: CuerpoError | null): ApiError {
  const mensaje = data?.title ?? data?.message ?? data?.detail ?? `Error ${status}`;
  return new ApiError(status, mensaje, data?.code, data?.errors, data?.mensaje);
}

/** POST que devuelve un archivo (p. ej. el PDF del resumen). Los errores salen como `ApiError`, igual que `apiFetch`. */
export async function apiFetchBlob(path: string, body: unknown, options: { base?: string; signal?: AbortSignal } = {}): Promise<Blob> {
  const { base = API_PREFIX, signal } = options;
  const response = await fetch(`${base}${path}`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
    signal,
    cache: "no-store",
  });
  if (response.ok) return response.blob();
  const data = (await safeJson(response)) as ({ code?: string; codigo?: string; title?: string; message?: string; mensaje?: string; detail?: string } & Record<string, unknown>) | null;
  const mensaje = data?.mensaje ?? data?.title ?? data?.message ?? data?.detail ?? `Error ${response.status}`;
  throw new ApiError(response.status, mensaje, data?.codigo ?? data?.code);
}

async function safeJson(response: Response): Promise<unknown> {
  try {
    return await response.json();
  } catch {
    return null;
  }
}
