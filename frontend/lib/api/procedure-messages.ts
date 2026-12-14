// Cliente tipado — Épica #14775 (ADR-0091):
// 1. Configuración general de mensajes por trámite (solo SuperAdmin):
//    GET/PUT /api/v1/superadmin/procedure-message-settings
// 2. Muro de mensajes por trámite:
//    - Lado OT:         GET/POST /api/v1/admin/ot/client-procedures/{id}/messages (+ PATCH /{messageId})
//    - Lado SuperAdmin: GET/POST /api/v1/superadmin/tramites/instances/{id}/messages (+ PATCH /{messageId})
import { apiBaseForPageRoot, sessionAwareBase } from "@/lib/api/base-url";
import { getToken } from "./client";

export type ProcedureMessageAuthorSide = "SUPER_ADMIN" | "OT";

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

export interface ProcedureMessageRevisionItem {
  id: string;
  revisionNumber: number;
  previousBody: string;
  previousRecordedAt: string;
  editedAt: string;
  editedBy: string;
}

export interface ProcedureMessageItem {
  id: string;
  procedureInstanceId: string;
  authorSide: ProcedureMessageAuthorSide;
  authorUserId: string;
  authorDisplayName: string;
  body: string;
  isEdited: boolean;
  createdAt: string;
  editedAt: string | null;
  isOwnMessage: boolean;
  revisions: ProcedureMessageRevisionItem[];
}

export interface ProcedureMessageThreadResult {
  procedureInstanceId: string;
  referenceNumber: string;
  transitOfficeId: string | null;
  transitOfficeName: string | null;
  maxCharacters: number;
  canPublish: boolean;
  cannotPublishReason: string | null;
  counterpartHasRecipients: boolean;
  counterpartRecipientsCount: number;
  messages: ProcedureMessageItem[];
}

export type ProcedureMessageSurface = "ot" | "superadmin";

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

async function requestJson<T>(path: string, init?: RequestInit): Promise<T> {
  const token = getToken();
  const headers = new Headers(init?.headers);
  if (token) headers.set("Authorization", `Bearer ${token}`);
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

    const code =
      typeof body?.code === "string"
        ? body.code
        : typeof body?.error === "string" && res.status === 409
          ? body.error
          : null;
    const errors = Array.isArray(body?.errors)
      ? body.errors.filter((x): x is string => typeof x === "string")
      : [];
    const msg =
      (typeof body?.detail === "string" && body.detail) ||
      (typeof body?.error === "string" && body.error) ||
      (typeof body?.title === "string" && body.title) ||
      `Error HTTP ${res.status}`;

    throw new ProcedureMessagesApiError(res.status, code, errors, msg);
  }

  return (await res.json()) as T;
}

function messagesBasePath(
  surface: ProcedureMessageSurface,
  procedureInstanceId: string,
  transitOfficeId?: string | null,
): string {
  if (surface === "superadmin") {
    return `/api/v1/superadmin/tramites/instances/${encodeURIComponent(procedureInstanceId)}/messages`;
  }
  const query = transitOfficeId
    ? `?transitOfficeId=${encodeURIComponent(transitOfficeId)}`
    : "";
  return `/api/v1/admin/ot/client-procedures/${encodeURIComponent(procedureInstanceId)}/messages${query}`;
}

function messageItemPath(
  surface: ProcedureMessageSurface,
  procedureInstanceId: string,
  messageId: string,
  transitOfficeId?: string | null,
): string {
  if (surface === "superadmin") {
    return `/api/v1/superadmin/tramites/instances/${encodeURIComponent(procedureInstanceId)}/messages/${encodeURIComponent(messageId)}`;
  }
  const query = transitOfficeId
    ? `?transitOfficeId=${encodeURIComponent(transitOfficeId)}`
    : "";
  return `/api/v1/admin/ot/client-procedures/${encodeURIComponent(procedureInstanceId)}/messages/${encodeURIComponent(messageId)}${query}`;
}

export const procedureMessagesApi = {
  getSettings(): Promise<ProcedureMessageSettingsSnapshot> {
    return requestJson<ProcedureMessageSettingsSnapshot>(
      "/api/v1/superadmin/procedure-message-settings",
    );
  },

  updateSettings(
    payload: UpdateProcedureMessageSettingsPayload,
  ): Promise<ProcedureMessageSettingsSnapshot> {
    return requestJson<ProcedureMessageSettingsSnapshot>(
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
    transitOfficeId?: string | null,
  ): Promise<ProcedureMessageThreadResult> {
    return requestJson<ProcedureMessageThreadResult>(
      messagesBasePath(surface, procedureInstanceId, transitOfficeId),
    );
  },

  publishMessage(
    surface: ProcedureMessageSurface,
    procedureInstanceId: string,
    body: string,
    transitOfficeId?: string | null,
  ): Promise<ProcedureMessageItem> {
    return requestJson<ProcedureMessageItem>(
      messagesBasePath(surface, procedureInstanceId, transitOfficeId),
      {
        method: "POST",
        body: JSON.stringify({ body }),
      },
    );
  },

  editMessage(
    surface: ProcedureMessageSurface,
    procedureInstanceId: string,
    messageId: string,
    body: string,
    transitOfficeId?: string | null,
  ): Promise<ProcedureMessageItem> {
    return requestJson<ProcedureMessageItem>(
      messageItemPath(surface, procedureInstanceId, messageId, transitOfficeId),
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
