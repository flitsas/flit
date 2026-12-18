// Cliente de la revisión manual de identidad (Épica #13202, Feature C). Solo Super Admin.
// Contrato: docs/design/EPICA-13202-contrato-api.md §3. Por defecto usa el cliente HTTP REAL
// (mismo origen/rewrite y token en cabecera que `apiFetch`; sin X-Tenant-Id: el backend resuelve el tenant desde la fila).
// El adaptador SIMULADO (datos sintéticos) solo se activa con `NEXT_PUBLIC_MANUAL_REVIEW_MOCK=true`.
import { apiFetch, friendlyErrorMessage, getToken, resolveApiUrl } from './client';
import { ApiError } from './types';
import { createMockManualReviewClient } from './manual-review-mock';
import type {
  ManualDetail,
  ManualGalleryKind,
  ManualImageKind,
  ManualApproveResult,
  ManualListParams,
  ManualListResponse,
  ManualRejectResult,
} from './types/manual-review';

export interface ManualReviewClient {
  listManual(params: ManualListParams, signal?: AbortSignal): Promise<ManualListResponse>;
  getManualDetail(id: string, signal?: AbortSignal): Promise<ManualDetail>;
  /** Imagen protegida como Blob: el JWT viaja en la cabecera, nunca en la URL. */
  getManualImage(id: string, kind: ManualGalleryKind, signal?: AbortSignal): Promise<Blob>;
  approveManual(id: string): Promise<ManualApproveResult>;
  rejectManual(id: string, reasonCode: string): Promise<ManualRejectResult>;
}

const BASE = '/api/v1/tramites/biometric-validations';

/** Imagen protegida: el JWT viaja en la cabecera (nunca en la URL) y la respuesta no se guarda en storage. */
async function fetchImageBlob(path: string, signal?: AbortSignal): Promise<Blob> {
  const token = getToken();
  const response = await fetch(resolveApiUrl(path), {
    headers: token ? { Authorization: `Bearer ${token}` } : {},
    signal,
  });
  if (!response.ok) {
    let body: { error?: unknown; detail?: unknown; title?: unknown } | null = null;
    try {
      body = (await response.json()) as typeof body;
    } catch {
      body = null;
    }
    throw new ApiError(response.status, friendlyErrorMessage(body), body);
  }
  return response.blob();
}

/**
 * HU #14952 — captura del certificado del proveedor (Kyverum o manual), solo Super Admin.
 * `GET /biometric-validations/{id}/provider-images/{kind}`; 404 si el proveedor no la devolvió.
 */
export function getProviderImage(id: string, kind: ManualImageKind, signal?: AbortSignal): Promise<Blob> {
  return fetchImageBlob(`${BASE}/${encodeURIComponent(id)}/provider-images/${kind}`, signal);
}

export const manualReviewHttpClient: ManualReviewClient = {
  async listManual(params, signal) {
    const res = await apiFetch<ManualListResponse>(`${BASE}/manual`, {
      query: {
        page: params.page,
        pageSize: params.pageSize,
        status: params.status || undefined,
        origin: params.origin || undefined,
        q: params.q?.trim() || undefined,
      },
      signal,
    });
    return res ?? { items: [], total: 0, page: params.page, pageSize: params.pageSize };
  },

  getManualDetail: (id, signal) =>
    apiFetch<ManualDetail>(`${BASE}/${encodeURIComponent(id)}/manual-detail`, { signal }),

  getManualImage: (id, kind, signal) =>
    fetchImageBlob(`${BASE}/${encodeURIComponent(id)}/manual-images/${kind}`, signal),

  approveManual: (id) =>
    apiFetch<ManualApproveResult>(`${BASE}/${encodeURIComponent(id)}/manual-approve`, { method: 'POST' }),

  rejectManual: (id, reasonCode) =>
    apiFetch<ManualRejectResult>(`${BASE}/${encodeURIComponent(id)}/manual-reject`, {
      method: 'POST',
      body: { reasonCode },
    }),
};

/** `true` solo si `NEXT_PUBLIC_MANUAL_REVIEW_MOCK` es exactamente «true»; sin variable se usa el backend real. */
export function manualReviewMockActivo(): boolean {
  return process.env.NEXT_PUBLIC_MANUAL_REVIEW_MOCK === 'true';
}

let mockSingleton: ManualReviewClient | null = null;

/** Cliente que usa la UI: HTTP real por defecto, simulado solo con la variable en «true». */
export function getManualReviewClient(): ManualReviewClient {
  if (!manualReviewMockActivo()) return manualReviewHttpClient;
  mockSingleton ??= createMockManualReviewClient();
  return mockSingleton;
}
