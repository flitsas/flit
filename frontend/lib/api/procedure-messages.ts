// Cliente tipado — Épica #14775 (ADR-0091) + ola muro-gestor (F#15070 / F#15071, ADR-0102):
// 1. Configuración general de mensajes por trámite (solo SuperAdmin):
//    GET/PUT /api/v1/superadmin/procedure-message-settings
// 2. Muro de mensajes por trámite, un hilo por canal (`thread`, contrato-api.md §1):
//    - Gestor (R1-R3):      GET/POST /api/v1/tramites/instances/{id}/messages (+ PATCH /{messageId})
//    - Cabeza de red (R4):  GET      /api/v1/tramites/network/instances/{id}/messages (solo lectura)
//    - Lado OT (R5-R7):     GET/POST /api/v1/admin/ot/client-procedures/{id}/messages (+ PATCH /{messageId})
//    - SuperAdmin (R8-R10): GET/POST /api/v1/superadmin/tramites/instances/{id}/messages (+ PATCH /{messageId})
import { apiBaseForPageRoot, sessionAwareBase } from "@/lib/api/base-url";
import { getToken } from "./client";
import { tenantHeader } from "./tramites-client";

export type ProcedureMessageAuthorSide = "SUPER_ADMIN" | "OT" | "GESTOR";

/** Hilo del muro: mismo literal en BD, API, URL (`hilo=`) y `data-testid` (contrato §0). */
export type ProcedureMessageThreadId = "organismo-plataforma" | "gestor-organismo" | "gestor-plataforma";

export const PROCEDURE_MESSAGE_THREAD_IDS: readonly ProcedureMessageThreadId[] = [
  "organismo-plataforma",
  "gestor-organismo",
  "gestor-plataforma",
];

/**
 * Valida el parámetro `hilo` de un enlace profundo contra el enum, con comparación exacta (sin trim ni
 * mayúsculas). Cualquier otro valor ⇒ `null`: la tarjeta abre su pestaña por defecto (A-25, SP-24).
 */
export function parseProcedureMessageThreadId(
  raw: string | null | undefined,
): ProcedureMessageThreadId | null {
  return typeof raw === "string" && (PROCEDURE_MESSAGE_THREAD_IDS as readonly string[]).includes(raw)
    ? (raw as ProcedureMessageThreadId)
    : null;
}

export type ProcedureMessageCannotPublishCode = "organismo_no_asignado" | "hilo_solo_lectura";

export interface TransitOfficeMessageRecipientItem {
  transitOfficeId: string;
  code: string;
  name: string;
  cityName: string | null;
  departmentName: string | null;
  emails: string[];
  updatedAt: string | null;
}

export interface ProcedureMessageSettingsSnapshot {
  superAdminEmails: string[];
  maxCharacters: number;
  rowVersion: number;
  updatedAt: string | null;
  updatedBy: string | null;
  transitOffices: TransitOfficeMessageRecipientItem[];
}

export interface UpdateProcedureMessageSettingsPayload {
  superAdminEmails: string[];
  maxCharacters: number;
  transitOffices: Array<{
    transitOfficeId: string;
    emails: string[];
  }>;
  rowVersion?: number;
}

/** Contrato §3.2: se retiró `editedBy` (SP-11). */
export interface ProcedureMessageRevisionItem {
  id: string;
  revisionNumber: number;
  previousBody: string;
  previousRecordedAt: string;
  editedAt: string;
}

/** Contrato §3.2: se retiró `authorUserId` (SP-11); el FE usa `isOwnMessage`. */
export interface ProcedureMessageItem {
  id: string;
  procedureInstanceId: string;
  thread: ProcedureMessageThreadId;
  authorSide: ProcedureMessageAuthorSide;
  authorDisplayName: string;
  /** Organismo (OT) o empresa (GESTOR); `null` para SUPER_ADMIN (la UI pone «Plataforma»). */
  authorEntityName: string | null;
  body: string;
  isEdited: boolean;
  createdAt: string;
  editedAt: string | null;
  isOwnMessage: boolean;
  revisions: ProcedureMessageRevisionItem[];
  /** Solo en la respuesta 201 del POST (estado «publicado sin destinatario», A-13). */
  dispatchStatus: "pendiente" | "omitido" | null;
}

export interface ProcedureMessageThreadCapability {
  thread: ProcedureMessageThreadId;
  readOnly: boolean;
  canPublish: boolean;
  cannotPublishCode: ProcedureMessageCannotPublishCode | null;
}

export interface ProcedureMessageThreadResult {
  procedureInstanceId: string;
  referenceNumber: string;
  thread: ProcedureMessageThreadId;
  /** Solo a OT y SA; al gestor y a la red siempre `null` (SP-11). */
  transitOfficeId: string | null;
  transitOfficeName: string | null;
  companyName: string | null;
  maxCharacters: number;
  canPublish: boolean;
  readOnly: boolean;
  cannotPublishCode: ProcedureMessageCannotPublishCode | null;
  cannotPublishReason: string | null;
  counterpartHasRecipients: boolean;
  /** Solo para el viewer SuperAdmin; `null` para el resto (G7/G8). */
  counterpartRecipientsCount: number | null;
  /** Pestañas que puede ver quien llama, en el orden de spec-ui §1 (SP-24). */
  availableThreads: ProcedureMessageThreadCapability[];
  messages: ProcedureMessageItem[];
}

/** Ruta que consume la tarjeta: `red` es la de la cabeza de red (solo lectura, R4). */
export type ProcedureMessageSurface = "gestor" | "red" | "ot" | "superadmin";

/** La cabeza nunca escribe: no existe POST ni PATCH bajo `/network` (contrato §1). */
export type ProcedureMessageWritableSurface = Exclude<ProcedureMessageSurface, "red">;

export interface ProcedureMessageRequestOptions {
  /** Hilo pedido; sin él el servidor usa el de por defecto de la ruta. */
  thread?: ProcedureMessageThreadId;
  /** Organismo explícito cuando el SuperAdmin consulta desde el hub OT (solo superficie `ot`). */
  transitOfficeId?: string | null;
}

const BASE_URL = apiBaseForPageRoot(
  process.env.NEXT_PUBLIC_API_BASE_URL ?? process.env.NEXT_PUBLIC_API_URL ?? "",
);

function resolveBase(): string {
  return (
    sessionAwareBase(BASE_URL) ||
    (typeof window !== "undefined" ? window.location.origin : "http://localhost:3000")
  );
}

export class ProcedureMessagesApiError extends Error {
  constructor(
    readonly status: number,
    readonly code: string | null,
    readonly details: string[],
    msg: string,
  ) {
    super(msg);
    this.name = "ProcedureMessagesApiError";
  }
}

/**
 * Código de error del cuerpo (contrato §0): `body.code` o, para los filtros que responden
 * `{ error: "<code>" }` (`network_write_forbidden`…), `body.error` si tiene forma de código.
 */
export function procedureMessageErrorCode(body: Record<string, unknown> | null): string | null {
  if (typeof body?.code === "string") return body.code;
  if (typeof body?.error === "string" && /^[a-z_]+$/.test(body.error)) return body.error;
  return null;
}

function authHeaders(surface: ProcedureMessageSurface): Headers {
  // El gestor lleva X-Tenant-Id como el resto de llamadas per-instance de trámites; la red, OT y SA
  // solo el Bearer (el alcance va en el JWT o en la query del hub).
  if (surface === "gestor") return new Headers(tenantHeader());
  const headers = new Headers();
  const token = getToken();
  if (token) headers.set("Authorization", `Bearer ${token}`);
  return headers;
}

async function requestJson<T>(
  surface: ProcedureMessageSurface | null,
  path: string,
  init?: RequestInit,
): Promise<T> {
  const headers = surface ? authHeaders(surface) : authHeaders("superadmin");
  if (init?.body && !headers.has("Content-Type")) {
    headers.set("Content-Type", "application/json");
  }

  const res = await fetch(`${resolveBase()}${path}`, {
    ...init,
    headers,
    credentials: "include",
  });

  if (!res.ok) {
    let body: Record<string, unknown> | null = null;
    try {
      body = (await res.json()) as Record<string, unknown>;
    } catch {
      body = null;
    }

    const errors = Array.isArray(body?.errors)
      ? body.errors.filter((x): x is string => typeof x === "string")
      : [];
    const msg =
      (typeof body?.detail === "string" && body.detail) ||
      (typeof body?.error === "string" && body.error) ||
      (typeof body?.title === "string" && body.title) ||
      `Error HTTP ${res.status}`;

    throw new ProcedureMessagesApiError(res.status, procedureMessageErrorCode(body), errors, msg);
  }

  return (await res.json()) as T;
}

function surfaceRoot(surface: ProcedureMessageSurface, procedureInstanceId: string): string {
  const id = encodeURIComponent(procedureInstanceId);
  switch (surface) {
    case "gestor":
      return `/api/v1/tramites/instances/${id}/messages`;
    case "red":
      return `/api/v1/tramites/network/instances/${id}/messages`;
    case "superadmin":
      return `/api/v1/superadmin/tramites/instances/${id}/messages`;
    case "ot":
      return `/api/v1/admin/ot/client-procedures/${id}/messages`;
  }
}

function buildQuery(surface: ProcedureMessageSurface, options?: ProcedureMessageRequestOptions): string {
  const params = new URLSearchParams();
  if (surface === "ot" && options?.transitOfficeId) {
    params.set("transitOfficeId", options.transitOfficeId);
  }
  if (options?.thread) params.set("thread", options.thread);
  const qs = params.toString();
  return qs ? `?${qs}` : "";
}

export const procedureMessagesApi = {
  getSettings(): Promise<ProcedureMessageSettingsSnapshot> {
    return requestJson<ProcedureMessageSettingsSnapshot>(
      null,
      "/api/v1/superadmin/procedure-message-settings",
    );
  },

  updateSettings(
    payload: UpdateProcedureMessageSettingsPayload,
  ): Promise<ProcedureMessageSettingsSnapshot> {
    return requestJson<ProcedureMessageSettingsSnapshot>(
      null,
      "/api/v1/superadmin/procedure-message-settings",
      {
        method: "PUT",
        body: JSON.stringify(payload),
      },
    );
  },

  listMessages(
    surface: ProcedureMessageSurface,
    procedureInstanceId: string,
    options?: ProcedureMessageRequestOptions,
  ): Promise<ProcedureMessageThreadResult> {
    return requestJson<ProcedureMessageThreadResult>(
      surface,
      `${surfaceRoot(surface, procedureInstanceId)}${buildQuery(surface, options)}`,
    );
  },

  publishMessage(
    surface: ProcedureMessageWritableSurface,
    procedureInstanceId: string,
    body: string,
    options?: ProcedureMessageRequestOptions,
  ): Promise<ProcedureMessageItem> {
    return requestJson<ProcedureMessageItem>(
      surface,
      `${surfaceRoot(surface, procedureInstanceId)}${buildQuery(surface, options)}`,
      {
        method: "POST",
        body: JSON.stringify({ body }),
      },
    );
  },

  editMessage(
    surface: ProcedureMessageWritableSurface,
    procedureInstanceId: string,
    messageId: string,
    body: string,
    options?: ProcedureMessageRequestOptions,
  ): Promise<ProcedureMessageItem> {
    return requestJson<ProcedureMessageItem>(
      surface,
      `${surfaceRoot(surface, procedureInstanceId)}/${encodeURIComponent(messageId)}${buildQuery(surface, options)}`,
      {
        method: "PATCH",
        body: JSON.stringify({ body }),
      },
    );
  },
};

const BASIC_EMAIL_REGEX = /^[^@\s,;]+@[^@\s,;]+\.[^@\s,;]+$/;

/**
 * Divide una cadena de correos separados por coma o punto y coma y valida su formato
 * en cliente (espejo de `ProcedureMessageSettingsRules` en backend).
 */
export function parseAndValidateEmailsInput(raw: string): {
  emails: string[];
  invalid: string[];
} {
  const parts = raw
    .split(/[,;]+/)
    .map((p) => p.trim())
    .filter((p) => p.length > 0);

  const emails: string[] = [];
  const invalid: string[] = [];
  const seen = new Set<string>();

  for (const part of parts) {
    if (part.length > 320 || !BASIC_EMAIL_REGEX.test(part)) {
      invalid.push(part);
      continue;
    }
    const lower = part.toLowerCase();
    if (!seen.has(lower)) {
      seen.add(lower);
      emails.push(lower);
    }
  }

  return { emails, invalid };
}
