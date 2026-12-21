// Épica #12718 (ADR-0060) + #14791 (ADR-0103) — rutas de DR. FLIT en core-api: chat con LLM, casos de
// soporte, consentimiento, sesión de asistente y visibilidad por producto. Todas viajan por el cliente
// propio del paquete (`createDrFlitHttpClient`), con las cabeceras que la app le dé.
import type {
  DrFlitChatRequest,
  DrFlitChatResponse,
  DrFlitConsentStatus,
  DrFlitSupportAttachment,
  DrFlitSupportCaseCreated,
} from "./chat-types";
import type {
  DrFlitProductCode,
  DrFlitSessionRequest,
  DrFlitSessionResponse,
  DrFlitVisibility,
} from "./contracts";
import { DrFlitHttpError, type DrFlitHttpClient } from "./http";

/** Máximo de turnos previos que acepta el backend (`history.maxItems` del contrato). */
export const DR_FLIT_CHAT_MAX_HISTORY = 12;

/** Máximo de caracteres por mensaje y por turno (`maxLength` del contrato). */
export const DR_FLIT_CHAT_MAX_LENGTH = 2000;

/**
 * `POST /api/v1/dr-flit/chat`. El LLM caído o el tope alcanzado NO son errores: llegan como 200 con
 * `status` degraded/rate_limited. Lanza solo ante fallos HTTP o de red; quien llama los trata como
 * degradado y responde con el buscador local.
 */
export function postDrFlitChat(
  http: DrFlitHttpClient,
  request: DrFlitChatRequest,
  signal?: AbortSignal,
): Promise<DrFlitChatResponse> {
  return http.request<DrFlitChatResponse>("/dr-flit/chat", { method: "POST", json: request, signal });
}

/**
 * Feature #12917 — límites de adjuntos del caso de soporte. Son los defaults de
 * `DrFlit:SupportCase:*` del backend, que es quien manda: si allí se cambian, el backend rechaza con
 * 400 igual. Aquí sirven para avisar al usuario antes de subir (HU #12929 AC4).
 */
export const DR_FLIT_SUPPORT_MAX_ATTACHMENTS = 5;
export const DR_FLIT_SUPPORT_MAX_FILE_BYTES = 20 * 1024 * 1024;
export const DR_FLIT_SUPPORT_ALLOWED_EXTENSIONS = [".png", ".jpg", ".jpeg", ".webp", ".pdf", ".txt"] as const;

/** Error de radicación con el `code` del backend (p. ej. `support_unavailable` en el 502). */
export class DrFlitSupportCaseError extends DrFlitHttpError {
  constructor(status: number, message: string, code: string | null, body?: unknown) {
    super(status, message, code, body);
    this.name = "DrFlitSupportCaseError";
  }
}

/** `POST /api/v1/dr-flit/support-cases/attachments` (multipart). */
export function uploadSupportAttachment(http: DrFlitHttpClient, file: File): Promise<DrFlitSupportAttachment> {
  const form = new FormData();
  form.append("file", file, file.name);
  return http.request<DrFlitSupportAttachment>("/dr-flit/support-cases/attachments", { method: "POST", form });
}

/** Cuerpo de `POST /api/v1/dr-flit/support-cases` (contrato §5.2). */
export interface DrFlitSupportCaseRequest {
  nombre: string;
  email: string;
  telefono: string | null;
  compania: string;
  detalle: string;
  resultadoEsperado: string;
  frecuencia: string;
  titulo: string;
  prioridad: string;
  affectedModule: string | null;
  attachmentIds: string[];
}

/**
 * `POST /api/v1/dr-flit/support-cases`. Solo se llama tras el clic explícito en «Confirmar y radicar
 * caso» (guardarraíl ADR-0060 §8.2.3). Lanza {@link DrFlitSupportCaseError} con el `code` del backend.
 */
export async function createSupportCase(
  http: DrFlitHttpClient,
  request: DrFlitSupportCaseRequest,
): Promise<DrFlitSupportCaseCreated> {
  try {
    return await http.request<DrFlitSupportCaseCreated>("/dr-flit/support-cases", { method: "POST", json: request });
  } catch (err) {
    if (err instanceof DrFlitHttpError) throw new DrFlitSupportCaseError(err.status, err.message, err.code, err.body);
    throw err;
  }
}

/** HU #12931 — versión vigente del tratamiento de datos y si el usuario ya la aceptó. */
export function getDrFlitConsent(http: DrFlitHttpClient): Promise<DrFlitConsentStatus> {
  return http.request<DrFlitConsentStatus>("/dr-flit/consent");
}

/**
 * HU #12931 — registra la aceptación de la versión que el usuario leyó. Si el texto cambió entretanto,
 * el backend responde 409 con la versión vigente en `body.version`.
 */
export function acceptDrFlitConsent(http: DrFlitHttpClient, version: string): Promise<DrFlitConsentStatus> {
  return http.request<DrFlitConsentStatus>("/dr-flit/consent", { method: "POST", json: { version } });
}

/** `true` si el backend rechazó por falta de consentimiento (428 `consent_required`). */
export function isConsentRequiredError(err: unknown): boolean {
  return err instanceof DrFlitHttpError && err.status === 428;
}

/** Épica #14791 (Feature C) — `POST /api/v1/dr-flit/session`: modo de transporte y capacidades. */
export function postDrFlitSession(
  http: DrFlitHttpClient,
  request: DrFlitSessionRequest,
  signal?: AbortSignal,
): Promise<DrFlitSessionResponse> {
  return http.request<DrFlitSessionResponse>("/dr-flit/session", { method: "POST", json: request, signal });
}

/** Épica #14791 — `GET /api/v1/dr-flit/ui?producto=<code>` (solo lectura). */
export function getDrFlitUi(
  http: DrFlitHttpClient,
  product: DrFlitProductCode,
  signal?: AbortSignal,
): Promise<DrFlitVisibility> {
  return http.request<DrFlitVisibility>(`/dr-flit/ui?producto=${encodeURIComponent(product)}`, { signal });
}
