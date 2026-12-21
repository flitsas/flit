// Cliente tipado de la API admin OT (HU #10215–#10220).
import { API_BASE_URL, apiFetch, friendlyErrorMessage, getToken } from "./client";
import { sessionAwareBase } from "@/lib/api/base-url";
import { downloadFile } from "./download";
import { ApiError } from "./types";
import { nombreConsolidadoRespaldo } from "@/lib/tramites/consolidado-entrega-ot";
import type { QueryField } from "./queries";
import type { FamiliaCountsResponse } from "./types/procedure-runtime";
import { aErrorDeLote } from "./consolidado-lotes-client";
import type { CrearLoteConsolidadosRequest, LoteConsolidados } from "./types-consolidado-lotes";
import type {
  ConsolidadoEntregaParams,
  ConsolidadoEntregaResult,
  GenerarConsolidadoResult,
} from "./types/procedure-runtime";
import type {
  CreateOtWebhookRequest,
  CreateOtDocumentTagRequest,
  CreateOtRuleRequest,
  DevolucionEstadoDecision,
  DevolucionEstadoDetalle,
  DevolucionEstadoResponse,
  OtApiLogsPagedResult,
  OtApiLogsParams,
  OtBandejaHealth,
  OtClientProcedure,
  OtClientProcedurePagedResult,
  OtActiveRevocationRequestDetail,
  OtBandejaCounters,
  OtClientProceduresParams,
  OtDocumentPrecedenceListResult,
  OtDocumentTag,
  OtDocumentTagsListResult,
  OtFeatureFlag,
  OtProfile,
  OtRequirements,
  OtRevocationRequestDecision,
  OtRevocationRequestListParams,
  OtRevocationRequestListResult,
  OtRule,
  OtRulesListResult,
  OtWebhook,
  OtWebhooksListResult,
  RejectOtClientProcedureRequest,
  UpdateOtDocumentPrecedenceRequest,
  UpdateOtFeatureFlagRequest,
  UpdateOtProfileRequest,
  UpdateOtRequirementsRequest,
  UpdateOtRuleRequest,
  UpdateOtWebhookRequest,
} from "./types-ot";

const base = "/api/v1/admin/ot";

export interface OtApiScope {
  transitOfficeId?: string;
}

export function fetchOtProfile(
  signal?: AbortSignal,
  scope?: OtApiScope,
): Promise<OtProfile> {
  return apiFetch<OtProfile>(`${base}/profile`, {
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
    signal,
  });
}

/**
 * HU #12854 (backend) / HU #12856 — Super Admin debe pasar `scope.transitOfficeId` para no
 * escribir por accidente en su propio tenant "fantasma" en vez del organismo que administra
 * (mismo patrón que `fetchOtRequirements`/`updateOtRequirements`).
 */
export function updateOtProfile(
  body: UpdateOtProfileRequest,
  scope?: OtApiScope,
): Promise<OtProfile> {
  return apiFetch<OtProfile>(`${base}/profile`, {
    method: "PATCH",
    body,
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
  });
}

export function fetchOtRequirements(
  signal?: AbortSignal,
  scope?: OtApiScope,
): Promise<OtRequirements> {
  return apiFetch<OtRequirements>(`${base}/requirements`, {
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
    signal,
  });
}

export function updateOtRequirements(
  body: UpdateOtRequirementsRequest,
  scope?: OtApiScope,
): Promise<OtRequirements> {
  return apiFetch<OtRequirements>(`${base}/requirements`, {
    method: "PUT",
    body,
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
  });
}

/** HU #12854 (backend) / HU #12856 — mismo scope de Super Admin que `updateOtProfile`. */
export function updateOtFeatureFlag(
  id: string,
  body: UpdateOtFeatureFlagRequest,
  scope?: OtApiScope,
): Promise<OtFeatureFlag> {
  return apiFetch<OtFeatureFlag>(`${base}/feature-flags/${id}`, {
    method: "PATCH",
    body,
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
  });
}

export function fetchOtClientProcedures(
  params: OtClientProceduresParams = {},
  signal?: AbortSignal,
  scope?: OtApiScope,
): Promise<OtClientProcedurePagedResult> {
  // Las condiciones NO caben en una query string y este endpoint no las acepta: van por
  // `searchOtClientProcedures`. Se descartan aquí explícitamente para que llamar al GET con ellas
  // sea un filtro que no se aplica y no un 400 raro a mitad de pantalla.
  const { condiciones, ...enQueryString } = params;
  void condiciones;

  return apiFetch<OtClientProcedurePagedResult>(`${base}/client-procedures`, {
    query: {
      ...enQueryString,
      ...(scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : {}),
    },
    signal,
  });
}

/**
 * HU #12217 — por qué puede filtrar el organismo su bandeja. El panel de filtros se pinta a partir
 * de esta respuesta, así que un campo nuevo aparece en pantalla sin desplegar frontend.
 */
export function fetchOtBandejaFilterFields(
  signal?: AbortSignal,
  scope?: OtApiScope,
): Promise<QueryField[]> {
  return apiFetch<QueryField[]>(`${base}/client-procedures/fields`, {
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
    signal,
  });
}

/**
 * HU #12217 — la MISMA bandeja que `fetchOtClientProcedures`, por POST y aceptando condiciones.
 *
 * <p>Es POST y no más parámetros del GET porque placa, VIN y radicado admiten pegar una lista
 * completa desde Excel, y unos cientos de valores no caben en una query string. Lo usan la tabla y
 * el recorrido del export, así que un filtro nuevo llega a los dos a la vez.</p>
 */
export function searchOtClientProcedures(
  params: OtClientProceduresParams = {},
  signal?: AbortSignal,
  scope?: OtApiScope,
): Promise<OtClientProcedurePagedResult> {
  return apiFetch<OtClientProcedurePagedResult>(`${base}/client-procedures/search`, {
    method: "POST",
    body: params,
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
    signal,
  });
}

/**
 * HU #13394 (Feature #13308, contrato de #13391) — cuerpo de `POST /consolidados/lotes` de la
 * bandeja: siempre el consolidado MAESTRO y la selección de `useSeleccionLote` sobre el filtro de la
 * bandeja sin orden ni página (o los ids marcados).
 */
export type CrearLoteConsolidadosOtRequest = Omit<
  CrearLoteConsolidadosRequest<OtClientProceduresParams>,
  "tipoDocumento"
> & { tipoDocumento: "consolidado_maestro" };

/**
 * HU #13394 — crea el lote de descarga masiva de consolidados maestros desde la bandeja (202). El
 * SuperAdmin manda `?transitOfficeId` (CF-10); el ot_admin lo trae del token y el servidor lo
 * ignora. Lanza `ConsolidadoLotesApiError` (409 `lote_activo` con su id, 422, 403, 503, red) para
 * que la confirmación compartida (#13381) lo interprete igual que en el Gestor.
 */
export async function crearLoteConsolidadosOt(
  body: CrearLoteConsolidadosOtRequest,
  signal?: AbortSignal,
  scope?: OtApiScope,
): Promise<LoteConsolidados> {
  try {
    return await apiFetch<LoteConsolidados>(`${base}/consolidados/lotes`, {
      method: "POST",
      body,
      query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
      signal,
    });
  } catch (err) {
    throw aErrorDeLote(err);
  }
}

/**
 * Contadores de la cabecera (GET /client-procedures/counters). Van en su propia llamada y no en la
 * respuesta del listado porque cuentan el UNIVERSO, mientras que el listado trae una página.
 */
export function fetchOtBandejaCounters(
  signal?: AbortSignal,
  scope?: OtApiScope,
): Promise<OtBandejaCounters> {
  return apiFetch<OtBandejaCounters>(`${base}/client-procedures/counters`, {
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
    signal,
  });
}

/**
 * Epic #12686 (HU #12803) — los mismos contadores, bajo los filtros de la tabla (familia, búsqueda,
 * condiciones, periodo). Por POST porque las condiciones no caben en una query string. El servidor
 * ignora el estado, la revocatoria, el orden y la página: cada tarjeta cuenta su propia clase.
 */
export function searchOtBandejaCounters(
  params: OtClientProceduresParams = {},
  signal?: AbortSignal,
  scope?: OtApiScope,
): Promise<OtBandejaCounters> {
  return apiFetch<OtBandejaCounters>(`${base}/client-procedures/counters`, {
    method: "POST",
    body: params,
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
    signal,
  });
}

/**
 * Totales por familia de las pestañas (POST /client-procedures/familia-counts). Mismo cuerpo que el
 * conteo por estado, sin el filtro de familia: cada pestaña cuenta la suya. Si el servicio no existe o
 * falla devuelve `null` y las pestañas se pintan sin números.
 */
export async function searchOtBandejaFamiliaCounts(
  params: OtClientProceduresParams = {},
  signal?: AbortSignal,
  scope?: OtApiScope,
): Promise<FamiliaCountsResponse | null> {
  try {
    const { familia: _familia, ...sinFamilia } = params;
    void _familia;
    return await apiFetch<FamiliaCountsResponse>(`${base}/client-procedures/familia-counts`, {
      method: "POST",
      body: sinFamilia,
      query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
      signal,
    });
  } catch {
    return null;
  }
}

/** Detalle de un trámite de cliente (GET /client-procedures/{id}). */
export function fetchOtClientProcedure(
  id: string,
  signal?: AbortSignal,
  scope?: OtApiScope,
): Promise<OtClientProcedure> {
  return apiFetch<OtClientProcedure>(`${base}/client-procedures/${id}`, {
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
    signal,
  });
}

/** Diagnóstico de la bandeja OT (HU #10541 / R09): entregados con/sin grant vigente. */
export function fetchOtBandejaHealth(
  signal?: AbortSignal,
  scope?: OtApiScope,
): Promise<OtBandejaHealth> {
  return apiFetch<OtBandejaHealth>(`${base}/client-procedures/health`, {
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
    signal,
  });
}

/**
 * Aprueba un trámite entregado. ADR-0036 §D9 (HU #10916): si el trámite exige mandato y hay varios
 * mandatarios sin cotejo, el backend responde 409 con `{ error: "mandatario_requerido" }` (ApiError,
 * status 409); el llamador debe reintentar pasando `mandateSignerId` con el mandatario elegido.
 * SuperAdmin debe pasar `scope.transitOfficeId` (mismo override que list/consolidado).
 */
export function approveOtClientProcedure(
  id: string,
  mandateSignerId?: string,
  scope?: OtApiScope,
): Promise<OtClientProcedure> {
  return apiFetch<OtClientProcedure>(`${base}/client-procedures/${id}/approve`, {
    method: "POST",
    body: mandateSignerId ? { mandateSignerId } : undefined,
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
  });
}

export function rejectOtClientProcedure(
  id: string,
  body: RejectOtClientProcedureRequest,
  scope?: OtApiScope,
): Promise<OtClientProcedure> {
  return apiFetch<OtClientProcedure>(`${base}/client-procedures/${id}/reject`, {
    method: "POST",
    body,
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
  });
}


/**
 * HU #12577 (Feature #12565) — aprueba la solicitud de revocatoria ACTIVA del trámite (reutiliza
 * íntegro el Aprobado→Revocado de HU #12166 en el backend). Motivo OPCIONAL (auditoría, mismo
 * criterio que la revocación de HU #12166). 404 si el trámite no existe o si no hay una solicitud
 * activa (`solicitada`/`en_revision`) para decidir; 409 `INVALID_STATE` si el trámite ya no está
 * Aprobado.
 */
export function approveOtRevocationRequest(
  id: string,
  reason?: string,
  scope?: OtApiScope,
): Promise<OtRevocationRequestDecision> {
  return apiFetch<OtRevocationRequestDecision>(
    `${base}/client-procedures/${id}/revocation-requests/approve`,
    {
      method: "POST",
      body: reason?.trim() ? { reason: reason.trim() } : undefined,
      query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
    },
  );
}

/**
 * HU #12577 (Feature #12565) — rechaza la solicitud de revocatoria ACTIVA del trámite; este
 * permanece Aprobado y el gestor puede reintentar (HU #12572). Motivo OBLIGATORIO — el backend
 * responde 422 `motivo_requerido` sin él (AC2), pero el formulario ya bloquea el envío en cliente
 * antes de llamar aquí.
 */
export function rejectOtRevocationRequest(
  id: string,
  reason: string,
  scope?: OtApiScope,
): Promise<OtRevocationRequestDecision> {
  return apiFetch<OtRevocationRequestDecision>(
    `${base}/client-procedures/${id}/revocation-requests/reject`,
    {
      method: "POST",
      body: { reason: reason.trim() },
      query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
    },
  );
}

/**
 * Feature #12565 — motivo + documento de soporte de la solicitud de revocatoria ACTIVA, para que el
 * modal "Decidir revocatoria" los muestre antes de aprobar/rechazar. 404 (mapeado a excepción por
 * `apiFetch`) si el trámite no tiene una solicitud activa — el caller solo la llama al abrir ese modal,
 * cuando ya se sabe que la hay (indicativo de la bandeja, `revocationRequestStatus`).
 */
export function fetchActiveOtRevocationRequestDetail(
  id: string,
  scope?: OtApiScope,
): Promise<OtActiveRevocationRequestDetail> {
  return apiFetch<OtActiveRevocationRequestDetail>(
    `${base}/client-procedures/${id}/revocation-requests/active`,
    {
      query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
    },
  );
}

/**
 * HU #12578 (Feature #12565) — vista dedicada "Revocatorias" del lado OT: TODOS los intentos de
 * solicitud de revocatoria de los trámites del organismo, en cualquier sub-estado. `scope` sigue el
 * MISMO mecanismo que el resto de la bandeja (`?transitOfficeId=` para el override de SuperAdmin; para
 * Admin OT el backend resuelve su organismo desde el perfil). `statuses` viaja como `estado`
 * separado por comas — un solo valor de querystring, no repetido (a diferencia de `apiFetch` con
 * arrays), porque el binding del backend es `[FromQuery] string? estado`.
 */
export function fetchOtRevocationRequests(
  params: OtRevocationRequestListParams = {},
  signal?: AbortSignal,
  scope?: OtApiScope,
): Promise<OtRevocationRequestListResult> {
  const { statuses, ...rest } = params;
  return apiFetch<OtRevocationRequestListResult>(`${base}/revocation-requests`, {
    query: {
      ...rest,
      ...(statuses?.length ? { estado: statuses.join(",") } : {}),
      ...(scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : {}),
    },
    signal,
  });
}

// ─── HU #15124 / #15125 — devolución de estado ──────────────────────────────

/**
 * HU #15124 — el organismo (ot_admin) solicita devolver el estado del trámite.
 * El backend comprueba el RUNT en el momento del envío y resuelve el tenant del trámite a partir del
 * grant del organismo (por eso no viaja `X-Tenant-Id`, igual que aprobar/rechazar).
 * Errores esperados:
 *  - 409 `RUNT_ALREADY_REGISTERED` → trámite ya confirmado en el RUNT (bloqueante, no reintentar).
 *  - 503 / red → fallo técnico del RUNT (no es un rechazo; se puede reintentar).
 */
export function pedirDevolucionEstado(
  procedureId: string,
  observaciones: string,
  scope?: OtApiScope,
): Promise<DevolucionEstadoResponse> {
  return apiFetch<DevolucionEstadoResponse>(
    `${base}/client-procedures/${procedureId}/devolucion-estado`,
    {
      method: "POST",
      body: { observaciones },
      query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
    },
  );
}

/**
 * HU #15125 — obtiene el detalle de la solicitud de devolución de estado activa (super admin).
 * 404 si el trámite no tiene solicitud pendiente.
 */
export async function fetchDevolucionEstadoDetalle(
  procedureId: string,
  scope?: OtApiScope,
  tenantId?: string,
): Promise<DevolucionEstadoDetalle> {
  // La API nombra los campos como el registro (requesterObservations, requestedByName, requestedAt).
  const raw = await apiFetch<{
    status: DevolucionEstadoDetalle["status"];
    requesterObservations?: string | null;
    observaciones?: string | null;
    requestedByName?: string | null;
    solicitadoPorNombre?: string | null;
    requestedAt?: string | null;
    solicitadoEn?: string | null;
  }>(`/api/v1/tramites/instances/${procedureId}/devolucion-estado`, {
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
    headers: tenantId ? { "X-Tenant-Id": tenantId } : undefined,
  });
  return {
    status: raw.status,
    observaciones: (raw.observaciones ?? raw.requesterObservations ?? "").trim(),
    solicitadoPorNombre: raw.solicitadoPorNombre ?? raw.requestedByName ?? null,
    solicitadoEn: raw.solicitadoEn ?? raw.requestedAt ?? null,
  };
}

/**
 * HU #15125 — el super admin decide la solicitud de devolución de estado (aprobar o rechazar).
 * `observaciones` es obligatorio en el frontend; el backend igual valida.
 */
export function decidirDevolucionEstado(
  procedureId: string,
  decision: "aprobar" | "rechazar",
  observaciones: string,
  scope?: OtApiScope,
  tenantId?: string,
): Promise<DevolucionEstadoDecision> {
  return apiFetch<DevolucionEstadoDecision>(
    `/api/v1/admin/tramites/${procedureId}/devolucion-estado/decision`,
    {
      method: "POST",
      body: { decision, observaciones },
      query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
      headers: tenantId ? { "X-Tenant-Id": tenantId } : undefined,
    },
  );
}

// ─────────────────────────────────────────────────────────────────────────────

/** Adjunto devuelto por los endpoints de expediente OT (shape del AttachmentDto de trámites). */
export interface OtProcedureAttachment {
  id: string;
  tipo: string;
  filename: string;
  mimetype: string;
  sizeBytes: number;
  sha256: string;
  source: string;
  uploadedAt: string;
  /** Bug #14604 — versión anterior reemplazada por una carga del admin (ausente = vigente). */
  isHistorico?: boolean;
}

/** Genera (o regenera) el expediente consolidado de un trámite de cliente OT. */
export function generarOtConsolidado(
  id: string,
  scope?: OtApiScope,
): Promise<{ document: { attachmentId: string; tipo: string; filename: string; sha256: string } }> {
  return apiFetch(`${base}/client-procedures/${id}/consolidado`, {
    method: "POST",
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
  });
}

/** Descarga el PDF del consolidado más reciente de un trámite de cliente OT. */
export function descargarOtConsolidado(
  id: string,
  referenceNumber?: string,
  scope?: OtApiScope,
): Promise<void> {
  return downloadFile(`${base}/client-procedures/${id}/consolidado`, {
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
    fallbackFilename: nombreConsolidadoRespaldo("consolidado", referenceNumber, null),
  });
}

/**
 * Épica #14781 — descarga el PDF del tracking de un trámite de cliente OT (mismas filas que la línea
 * de tiempo del detalle). El SuperAdmin pasa `scope.transitOfficeId` para el organismo que administra.
 */
export function descargarOtTrackingPdf(
  id: string,
  scope?: OtApiScope,
): Promise<void> {
  return downloadFile(`${base}/client-procedures/${id}/tracking/pdf`, {
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
    fallbackFilename: `tracking-${id}.pdf`,
  });
}

/**
 * Adjunta la Licencia de Tránsito (LT) al trámite de un cliente OT (multipart —
 * `apiFetch` es JSON-only, así que se usa fetch directo con FormData).
 */
/**
 * Resultado de adjuntar la LT. HU #11996 — el backend verifica el documento por OCR y devuelve el
 * análisis junto al adjunto. `ocr` viene null cuando no se pudo analizar (proveedor caído, sin key,
 * archivo mayor de 10 MB): eso NO es un rechazo, es «no analizado», y el adjunto se creó igual.
 */
export interface AdjuntarLtResult {
  attachment: OtProcedureAttachment;
  ocr: { ok: boolean; tipo: string; data: Record<string, unknown> | null } | null;
}

export async function adjuntarOtLicenciaTransito(
  id: string,
  file: File,
  scope?: OtApiScope,
  /**
   * HU #12042 — análisis que el frontend YA hizo al seleccionar el archivo, para enseñárselo al OT
   * antes de que decida. Se manda para que el backend no lo repita: además de no pagar dos veces,
   * garantiza que lo que queda registrado en el trámite sea exactamente lo que el usuario vio.
   */
  ocrData?: Record<string, unknown> | null,
): Promise<AdjuntarLtResult> {
  const origin =
    sessionAwareBase(API_BASE_URL) || (typeof window !== "undefined" ? window.location.origin : "http://localhost:3000");
  const url = new URL(`${base}/client-procedures/${id}/attachments`, origin);
  if (scope?.transitOfficeId) {
    url.searchParams.set("transitOfficeId", scope.transitOfficeId);
  }

  const formData = new FormData();
  formData.append("file", file);
  if (ocrData) formData.append("ocr", JSON.stringify(ocrData));

  const token = getToken();
  const response = await fetch(url.toString(), {
    method: "POST",
    headers: token ? { Authorization: `Bearer ${token}` } : {},
    body: formData,
  });

  if (!response.ok) {
    let detail: unknown = null;
    try {
      detail = await response.json();
    } catch {
      /* error sin cuerpo JSON */
    }
    // Mensaje desde el ProblemDetails del backend, nunca la ruta/status crudos (Bug #11626).
    throw new ApiError(response.status, friendlyErrorMessage(detail as Record<string, unknown> | null), detail);
  }

  return (await response.json()) as AdjuntarLtResult;
}

/** Lista documentos del expediente OT (HU #10704/#10705). Respuesta BE: data + flags consolidado. */
export function fetchOtDocuments(
  id: string,
  scope?: OtApiScope,
): Promise<{
  data: OtProcedureAttachment[];
  consolidado: boolean;
  consolidado_maestro: boolean;
}> {
  return apiFetch<{
    data: OtProcedureAttachment[];
    consolidado: boolean;
    consolidado_maestro: boolean;
  }>(`${base}/client-procedures/${id}/documents`, {
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
  });
}

/** URL presignada de previsualización inline para un adjunto de trámite OT (ADR-0029). */
export function fetchOtAttachmentPreviewUrl(
  id: string,
  attachmentId: string,
  scope?: OtApiScope,
): Promise<{ url: string; expiresAt: string; filename?: string | null; visorUrl?: string | null }> {
  return apiFetch<{ url: string; expiresAt: string; filename?: string | null; visorUrl?: string | null }>(
    `${base}/client-procedures/${id}/documents/${attachmentId}/preview-url`,
    {
      query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
    },
  );
}

/**
 * Genera (o reutiliza) el expediente consolidado maestro de un trámite OT — botón único
 * (Feature #10701). El backend es idempotente por la marca `consolidado_maestro_vigente`: si el
 * consolidado está vigente lo devuelve sin regenerar (`regenerado: false`); si no lo reconstruye
 * (`regenerado: true`). La marca la baja cualquier cambio del expediente (adjuntar o borrar un
 * documento, editar datos, decisión del OT, transición de estado…).
 *
 * `force` la ignora y reconstruye siempre: es la salida manual del organismo —el equivalente del
 * `force` que el asistente ya usaba— para no depender de que el servidor haya invalidado bien.
 */
export function generarOtConsolidadoMaestro(
  id: string,
  scope?: OtApiScope,
  force = false,
): Promise<GenerarConsolidadoResult> {
  return apiFetch(`${base}/client-procedures/${id}/consolidado-maestro`, {
    method: "POST",
    query: {
      ...(scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : {}),
      // Solo se manda cuando se fuerza: omitido es el camino normal (ver el comentario del endpoint).
      ...(force ? { force: true } : {}),
    },
  });
}

/**
 * HU #12785/#12787 — ruta de ENTREGA del consolidado de un trámite de cliente OT:
 * `GET /admin/ot/client-procedures/{id}/consolidado/entrega` (maestro por defecto). Reconstruye
 * solo si la bandera de vigencia está abajo; en estado final sirve el definitivo
 * (`definitivoPorEstadoFinal: true`); un OT en modo Quipux read-only que no puede generar recibe el
 * adjunto tal cual (`modo: "solo_lectura"`). `soloLectura=true` sirve el adjunto sin mirar la
 * bandera (404 `consolidado_no_generado` si no existe). Devuelve metadatos: el PDF se baja por
 * `/documents/{attachmentId}/download` o `preview-url`. Parámetros omitidos no viajan.
 */
export function entregarOtConsolidado(
  id: string,
  scope?: OtApiScope,
  params: ConsolidadoEntregaParams = {},
): Promise<ConsolidadoEntregaResult> {
  return apiFetch<ConsolidadoEntregaResult>(`${base}/client-procedures/${id}/consolidado/entrega`, {
    query: {
      ...(scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : {}),
      ...(params.tipo ? { tipo: params.tipo } : {}),
      ...(params.force ? { force: true } : {}),
      ...(params.soloLectura ? { soloLectura: true } : {}),
    },
  });
}

export function fetchOtWebhooks(signal?: AbortSignal): Promise<OtWebhooksListResult> {
  return apiFetch<OtWebhooksListResult>(`${base}/webhooks`, { signal });
}

export function createOtWebhook(body: CreateOtWebhookRequest): Promise<OtWebhook> {
  return apiFetch<OtWebhook>(`${base}/webhooks`, { method: "POST", body });
}

export function updateOtWebhook(id: string, body: UpdateOtWebhookRequest): Promise<OtWebhook> {
  return apiFetch<OtWebhook>(`${base}/webhooks/${id}`, { method: "PATCH", body });
}

export function fetchOtApiLogs(
  params: OtApiLogsParams = {},
  signal?: AbortSignal,
): Promise<OtApiLogsPagedResult> {
  return apiFetch<OtApiLogsPagedResult>(`${base}/api-logs`, { query: { ...params }, signal });
}

/**
 * HU #12854 (backend) / HU #12856 — Reglas resuelve el organismo por `?transitOfficeId` cuando
 * el caller es Super Admin (mismo patrón que Requisitos). `scope` omitido conserva el
 * comportamiento vigente de `ot_admin` (su propio tenant).
 */
export function fetchOtRules(signal?: AbortSignal, scope?: OtApiScope): Promise<OtRulesListResult> {
  return apiFetch<OtRulesListResult>(`${base}/rules`, {
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
    signal,
  });
}

export function createOtRule(body: CreateOtRuleRequest, scope?: OtApiScope): Promise<OtRule> {
  return apiFetch<OtRule>(`${base}/rules`, {
    method: "POST",
    body,
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
  });
}

export function updateOtRule(
  id: string,
  body: UpdateOtRuleRequest,
  scope?: OtApiScope,
): Promise<OtRule> {
  return apiFetch<OtRule>(`${base}/rules/${id}`, {
    method: "PATCH",
    body,
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
  });
}

/**
 * HU #12861 (Feature #12848) / HU-C1 (backend) — Prelación resuelve el organismo por
 * `?transitOfficeId` cuando el caller es Super Admin (mismo patrón que Requisitos/Reglas).
 * `scope` omitido conserva el comportamiento vigente de `ot_admin` (su propio tenant).
 */
export function fetchOtDocumentPrecedence(
  procedureTypeId: string,
  signal?: AbortSignal,
  scope?: OtApiScope,
): Promise<OtDocumentPrecedenceListResult> {
  return apiFetch<OtDocumentPrecedenceListResult>(`${base}/document-precedence`, {
    query: {
      procedureTypeId,
      ...(scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : {}),
    },
    signal,
  });
}

export function updateOtDocumentPrecedence(
  body: UpdateOtDocumentPrecedenceRequest,
  scope?: OtApiScope,
): Promise<OtDocumentPrecedenceListResult> {
  return apiFetch<OtDocumentPrecedenceListResult>(`${base}/document-precedence`, {
    method: "PATCH",
    body,
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
  });
}

/** HU #12861 (Feature #12848) / HU-C1 (backend) — mismo scope de Super Admin que Prelación. */
export function fetchOtDocumentTags(
  signal?: AbortSignal,
  scope?: OtApiScope,
): Promise<OtDocumentTagsListResult> {
  return apiFetch<OtDocumentTagsListResult>(`${base}/document-tags`, {
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
    signal,
  });
}

export function createOtDocumentTag(
  body: CreateOtDocumentTagRequest,
  scope?: OtApiScope,
): Promise<OtDocumentTag> {
  return apiFetch<OtDocumentTag>(`${base}/document-tags`, {
    method: "POST",
    body,
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
  });
}

export function deleteOtDocumentTag(id: string, scope?: OtApiScope): Promise<void> {
  return apiFetch<void>(`${base}/document-tags/${id}`, {
    method: "DELETE",
    query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
  });
}
