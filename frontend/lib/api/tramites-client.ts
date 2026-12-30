import { resolverGrupoPlaca } from '@/lib/tramites/plate-format';
import type { QueryField } from '@/lib/api/queries';
import type { ProcedureTypeSummary } from './types/procedure-parametrization';
import { apiBaseForPageRoot } from './base-url';
import { uploadFileToPresignedUrl } from './presigned-upload';
import type { DocumentosRedRespuesta } from './types-consolidado-lotes';
import type {
  AceptarConsentimientoResult,
  ActorContactLookupInput,
  ActorContactLookupResult,
  ActorsResponse,
  CamaraComercioRequirement,
  AttachmentOcrVerdict,
  AttachmentsResponse,
  BiometriaPublicView,
  BiometricParte,
  BiometricValidation,
  BiometricValidationsResponse,
  FirmaBaulActorCoberturaDto,
  ChecklistView,
  CommercialData,
  SuggestedCommercialValue,
  CompletarBiometriaResult,
  ConsultaVehiculoInput,
  ForzarMatriculaResult,
  ConsultationProvidersConfig,
  ConsultationResult,
  CreateFromConsultaResult,
  CreateInstanceRequest,
  PreflightPreviewResult,
  BatchOcrResult,
  DocumentOcrResult,
  PersistOcrFieldsResult,
  EditarPrevalidacionRequest,
  EditarPrevalidacionResult,
  GuardarActoresResult,
  ReenviarPrevalidacionResult,
  EnsureIdentityResult,
  FieldValueInput,
  FinalizarPortalResult,
  GenerarFurResult,
  FurTemplateFormatResult,
  GenerarConsolidadoResult,
  ConsolidadoEntregaParams,
  ConsolidadoEntregaResult,
  GenerarImprontaAttachmentResult,
  IdentityAuditResponse,
  IdentityValidationAlertsResponse,
  IniciarPrevalidacionRequest,
  IniciarPrevalidacionResult,
  PrendaData,
  PrendaInput,
  RequestRevocationInput,
  RequestRevocationResult,
  InstanceSummary,
  InstanceEstadoCountsResponse,
  FamiliaCountsResponse,
  InstancesResponse,
  ListInstancesParams,
  MandateSignerPrevisto,
  TransitOfficeOption,
  TransitOfficesResponse,
  VehicleServiceTypeOption,
  VehicleServiceTypesResponse,
  RuesPreviewInput,
  RuesPreviewResult,
  IniciarBiometriaInput,
  IniciarBiometriaResult,
  InvitarParticipanteInput,
  InvitarParticipanteResult,
  Participant,
  ParticipantsResponse,
  PortalFirmaUrl,
  PortalView,
  FineDetail,
  PreflightSnapshot,
  PresignAttachmentResponse,
  ProcedureActor,
  DocumentoVersionAnterior,
  ProcedureAttachment,
  ProcedureConfiguration,
  ProcedureInstanceDetail,
  FurObservacionesResult,
  ReconcileIdentityResult,
  ActivarIdentidadManualResult,
  SincronizarKyverumResult,
  RegenerarEnlaceManualResult,
  CopiarEnlaceManualResult,
  ProcedureInstanceSummary,
  EnviarAlOtResult,
  RuntPersonLookupInput,
  RuntPersonLookupResult,
  RuntPersonManualConfirmationInput,
  ValidateSoatResult,
  RuesPersonLookupInput,
  RuesPersonLookupResult,
  ActiveDeed,
  LegalRepresentativeLookupResult,
  Signature,
  SignaturesResponse,
  SimularFirmaResult,
  SolicitarFirmaInput,
  StatusHistoryPage,
  NotificationDispatchesResponse,
  TenantBiometricValidationsResponse,
  TenantBiometricValidationFilters,
  TenantBiometricPersonsResponse,
  TenantBiometricPersonFilters,
  PersonBiometricValidationsResponse,
  StuckIdentityValidationsResponse,
  WizardModalidad,
  WizardState,
  DocumentoInformativoPreviewItem,
} from './types/procedure-runtime';

/**
 * Espejo del PreflightSnapshotDto del backend. Forma casi idéntica a
 * PreflightSnapshot (UI) salvo `provider` y que `message` puede faltar;
 * se mapea a PreflightSnapshot para reusar el PreflightPanel existente.
 */
interface PreflightSnapshotDto {
  overall: PreflightSnapshot['overall'];
  checks: Array<{
    key: string;
    label: string;
    status: PreflightSnapshot['checks'][number]['status'];
    source: string;
    message?: string;
    details?: FineDetail[] | null;
  }>;
  provider?: string;
  createdAt: string;
}

/** Espejo del PreflightPreviewDto del backend (CF-02): snapshot del paso 1 + token de reúso. */
interface PreflightPreviewDto extends PreflightSnapshotDto {
  previewToken: string;
  vehicleFields?: Array<{ fieldKey: string; valueText?: string | null; valueJson?: string | null }>;
  /** Epic #12550 — `corta` | `larga` en matrícula inicial; ausente/null en el resto. */
  route?: string | null;
  transitOffice?: { id: string; code: string; name: string; cityName?: string | null } | null;
  /** HU9 — grupo de placa de la clase consultada (catálogo del backend). */
  grupoPlaca?: string | null;
}

function mapChecks(dtos: PreflightSnapshotDto['checks']): PreflightSnapshot['checks'] {
  return dtos.map((c) => ({
    key: c.key,
    label: c.label,
    status: c.status,
    source: c.source,
    message: c.message ?? '',
    details: c.details ?? null,
  }));
}

function mapPreflight(dto: PreflightSnapshotDto): PreflightSnapshot {
  return {
    overall: dto.overall,
    checks: mapChecks(dto.checks),
    createdAt: dto.createdAt,
  };
}
import type {
  RevocationRequestListItem,
  RevocationRequestListParams,
  RevocationRequestListResponse,
} from './types/revocation-requests';
import { DEV_TENANT_ID, DEV_USER_ID } from './dev-constants';
import { getToken } from './client';
import { esFirmaPendiente, mensajeFirmaPendiente } from '@/lib/tramites/firma-pendiente';
import { resolveApiBase } from './base-url';
import { decodeJwtPayload, isSuperAdmin } from '@/lib/auth/jwt';
import { ocultarManualAlCliente } from '@/lib/identity/ocultar-manual';
import { buildListInstancesSearchParams } from '@/lib/tramites/list-instances-query';
import type {
  NetworkChildFilter,
  NetworkInstanceDetail,
  NetworkInstanceSummary,
} from '@/lib/tramites/network-scope';

export { DEV_TENANT_ID, DEV_USER_ID };

/** Sobre de `GET /api/v1/tramites/network/instances/{id}` (`NetworkProcedureDetailResponse`). */
interface NetworkProcedureDetailResponse {
  tenantId: string;
  tenantName?: string | null;
  instance: ProcedureInstanceDetail;
}

/**
 * Aplana el sobre del detalle de red al shape del detalle propio. Tolera una respuesta ya plana
 * (sin `instance`) para no romper a un backend que aún no envuelva — el sobre es la forma canónica.
 */
export function desenvolverDetalleDeRed(
  res: NetworkProcedureDetailResponse | (ProcedureInstanceDetail & { tenantName?: string | null }),
): NetworkInstanceDetail {
  const sobre = res as Partial<NetworkProcedureDetailResponse>;
  const instance: ProcedureInstanceDetail =
    sobre.instance && typeof sobre.instance === 'object'
      ? sobre.instance
      : (res as ProcedureInstanceDetail);
  const tenantId = sobre.tenantId ?? instance.tenantId;
  return {
    ...instance,
    tenantId,
    tenantName: sobre.tenantName ?? '',
    fromNetwork: true,
  };
}

/** Hijo de la red visible para el selector de alcance (id + nombre; HU #12555/#12556). */
export interface NetworkChildItem {
  id: string;
  nombre: string;
}

/**
 * Hijos de la red para el selector de alcance — ruta no-admin (HU #12555/#12556).
 *
 * `GET /api/v1/tramites/network/children`: mismo grupo `network/**` que el resto de esta capa
 * (`GroupHeadReadFilter` + `NetworkAccessAuditFilter`), así que NO manda tenant en la ruta ni
 * `X-Tenant-Id` — el servidor resuelve la cabeza desde el JWT. `200 []` si la cabeza no tiene hijos;
 * `403` (`network_scope_required`) si quien llama no es cabeza de grupo. Ese 403 ya NO es un fallo
 * de red — es responsabilidad del llamador (ver `useNetworkScope`) decidir qué hacer con él.
 */
export function fetchNetworkChildren(signal?: AbortSignal): Promise<NetworkChildItem[]> {
  return request<NetworkChildItem[]>('/api/v1/tramites/network/children', { signal });
}

/**
 * HU #13419 AC5 — ¿la cabeza tiene encendidos los documentos de red? (`GET
 * /api/v1/tramites/network/documentos` → `200 { documentosRed }`). Mismas puertas y 403 que
 * `/network/children`: el 403 se propaga como `TramitesApiError` y decide el llamador. Fail-closed:
 * cualquier respuesta sin el booleano `true` cuenta como apagado.
 */
export async function fetchNetworkDocumentos(signal?: AbortSignal): Promise<boolean> {
  const res = await request<DocumentosRedRespuesta | undefined>('/api/v1/tramites/network/documentos', {
    signal,
  });
  return res?.documentosRed === true;
}

// La API vive en otro origen (api.<env>.flitsas.online); el CD inyecta
// NEXT_PUBLIC_API_BASE_URL (la MISMA variable que usa lib/api/client.ts). Sin variable
// en dev local, las peticiones van al origen del frontend (localhost:3000) y Next.js
// las reescribe a core-api (:4003) vía next.config.ts — no hace falta levantar el gateway.
// Con la raíz de la página: en app.flitsas.com la API es api.flitsas.com (ver apiBaseForPageRoot).
const BASE_URL =
  apiBaseForPageRoot(process.env.NEXT_PUBLIC_API_BASE_URL ?? process.env.NEXT_PUBLIC_API_URL ?? '');

// Único constructor de URLs del cliente. El path absoluto (/api/v1/...) toma solo el
// ORIGEN de la base e ignora su path, así un BASE_URL con sufijo /api/v1 (el que inyecta
// el CD) NO se duplica (`…/api/v1/api/v1/…` → 404). Mismo patrón que lib/api/client.ts.
// Usarlo SIEMPRE; no concatenar `${BASE_URL}${path}` (rompe cuando el base trae sufijo).
//
// HU #12419 — `resolveApiBase` devuelve "" en un host de red (el borde ya enruta `/api/v1/*`
// al Gateway en el MISMO origen, #12421): el fallback de `window.location.origin` de abajo
// arma la URL same-origin. En host FLIT, comportamiento IDÉNTICO al de siempre (AC7).
export const apiUrl = (path: string): string => {
  const configuredBase = resolveApiBase(BASE_URL);
  const base =
    configuredBase ||
    (typeof window !== 'undefined' ? window.location.origin : 'http://localhost:3000');
  return new URL(path, base).toString();
};

const JSON_HEADERS: HeadersInit = {
  'Content-Type': 'application/json',
};

/**
 * Returns true only for transient network failures that are safe to retry
 * (ECONNRESET, DNS/TCP drops, generic fetch failure).
 * 4xx/5xx responses are NOT network errors — their messages start with the
 * HTTP status code (e.g. "400 Bad Request") so they never match here.
 */
function isNetworkError(err: unknown): boolean {
  if (!(err instanceof Error)) return false;
  const msg = err.message.toLowerCase();
  return (
    msg.includes('econnreset') ||
    msg.includes('fetch failed') ||
    msg.includes('failed to fetch') ||
    msg.includes('networkerror') ||
    msg.includes('network error') ||
    (msg.includes('network') && !msg.match(/^\d{3}/))
  );
}

/**
 * Executes `fn` and, if it throws a transient network error, waits 300 ms
 * and retries exactly once. Non-network errors (4xx/5xx) propagate immediately.
 */
async function withRetry<T>(fn: () => Promise<T>): Promise<T> {
  try {
    return await fn();
  } catch (err) {
    if (!isNetworkError(err)) throw err;
    await new Promise<void>((resolve) => setTimeout(resolve, 300));
    return fn();
  }
}

/**
 * Mensaje de error legible a partir de una respuesta fallida. Si el cuerpo es un
 * ProblemDetails (RFC 7807) con `detail`/`title` (lo que responde nuestra API), usa ese texto
 * tal cual (p. ej. "La compañía no tiene habilitada la matrícula inicial."). Si NO es JSON
 * (p. ej. el HTML crudo de un gateway/ingress ante un 502/503/504) NUNCA se vuelca al usuario:
 * se traduce a un mensaje amigable según el tipo de fallo.
 */
function problemMessage(res: Response, body: string): string {
  if (body) {
    try {
      const problem = JSON.parse(body) as { detail?: string; title?: string };
      const msg = problem.detail || problem.title;
      if (msg) return msg;
    } catch {
      // body no es JSON (HTML de gateway, texto plano) → mensaje amigable abajo.
    }
  }
  // Servicio no disponible / timeout de gateway: sin conexión (status 0) o 502/503/504.
  if (res.status === 0 || res.status === 502 || res.status === 503 || res.status === 504)
    return 'El servicio no está disponible en este momento. Vuelve a intentarlo en unos minutos.';
  if (res.status >= 500)
    return 'Ocurrió un error en el servidor. Vuelve a intentarlo en unos minutos.';
  return 'No se pudo completar la solicitud. Revisa los datos e inténtalo de nuevo.';
}

/**
 * Cuerpo ProblemDetails (RFC 7807) parseado, si la respuesta de error trae JSON. `title` viaja
 * como código de error en varios endpoints de trámites (p. ej. `DUPLICATE_ACTIVE_PROCEDURE`); las
 * `extensions` del backend (p. ej. `procedureInstanceId`) se serializan como miembros adicionales
 * a nivel raíz.
 */
function parseProblem(body: string): Record<string, unknown> | null {
  if (!body) return null;
  try {
    const parsed = JSON.parse(body) as unknown;
    return parsed && typeof parsed === 'object' ? (parsed as Record<string, unknown>) : null;
  } catch {
    return null;
  }
}

/**
 * Error de una llamada a la API de trámites: conserva el `status` HTTP y el ProblemDetails
 * parseado (`problem`) además del mensaje legible que ya consumen los callers existentes
 * (`err.message`, vía `err instanceof Error`). Los callers que solo necesitan el mensaje siguen
 * funcionando sin cambios; los que necesitan reaccionar a un código de error concreto (p. ej. AC1
 * de HU #10882, 409 `DUPLICATE_ACTIVE_PROCEDURE`) leen `.status` / `.problem`.
 */
/** Bug #14604 — tipo de documento habilitado para la carga administrativa. */
export interface AdminTipoDocumento {
  tipo: string;
  nombre: string;
}

/** Bug #14604 — respuesta 201 de la carga administrativa de un documento. */
export interface AdminCargarDocumentoResult {
  attachmentId: string;
  tipo: string;
  filename: string;
  previousAttachmentIds: string[];
}

export class TramitesApiError extends Error {
  constructor(
    public readonly status: number,
    message: string,
    public readonly problem: Record<string, unknown> | null,
  ) {
    super(message);
    this.name = 'TramitesApiError';
  }
}

/** Bug #15315 — 409 de «Limpiar consolidado»: hay un PDF cargado a mano y falta confirmar que se descarta. */
export function esConsolidadoManualSinConfirmar(err: unknown): boolean {
  return err instanceof TramitesApiError && err.problem?.error === 'consolidado_manual_sin_confirmar';
}

/**
 * Duck-typing — 409 informativo de precedencia de envío de identidad (HU #11264/#11267).
 * El cuerpo trae `motivo` (IdentitySendConflictDto), no un ProblemDetails clásico.
 */
export function getIdentitySendConflict(err: unknown): {
  motivo: string;
  status: string | null;
  validatedAt: string | null;
  validUntil: string | null;
  validationId: string | null;
  origen: string | null;
} | null {
  if (!err || typeof err !== 'object') return null;
  const { status, problem } = err as { status?: unknown; problem?: unknown };
  if (status !== 409 || !problem || typeof problem !== 'object') return null;
  const p = problem as Record<string, unknown>;
  if (typeof p.motivo !== 'string' || !p.motivo) return null;
  return {
    motivo: p.motivo,
    status: typeof p.status === 'string' ? p.status : null,
    validatedAt: typeof p.validatedAt === 'string' ? p.validatedAt : null,
    validUntil: typeof p.validUntil === 'string' ? p.validUntil : null,
    validationId: typeof p.validationId === 'string' ? p.validationId : null,
    origen: typeof p.origen === 'string' ? p.origen : null,
  };
}

/**
 * AC1 (HU #10882) — detecta el bloqueo de duplicidad de trámite en curso (409
 * `DUPLICATE_ACTIVE_PROCEDURE`, HU #10876) que puede devolver el preflight de consulta de
 * vehículo y extrae el id del trámite existente para ofrecer "Retomar" (AC2). Devuelve `null`
 * para cualquier otro error (incluidos otros 409, p. ej. el de creación por tipo no publicado).
 *
 * Duck-typing sobre `{ status, problem }` (en vez de `instanceof TramitesApiError`): la función
 * queda desacoplada de la identidad exacta de la clase, así sigue funcionando igual sobre
 * cualquier error con esa forma (p. ej. en tests que mockean `@/lib/api/tramites-client`).
 */
export function getDuplicateActiveProcedureId(err: unknown): string | null {
  if (!err || typeof err !== 'object') return null;
  const { status, problem } = err as { status?: unknown; problem?: unknown };
  if (status !== 409 || !problem || typeof problem !== 'object') return null;
  const { title, procedureInstanceId } = problem as { title?: unknown; procedureInstanceId?: unknown };
  if (title !== 'DUPLICATE_ACTIVE_PROCEDURE' || typeof procedureInstanceId !== 'string') return null;
  return procedureInstanceId;
}

/** Detalle del bloqueo registral CF-03 (HU #10877) extraído de las extensions RFC7807 del 422. */
export interface VehicleStateBlockInfo {
  vehicleStatus: string;
  procedureType: string;
  /**
   * Paridad FLIT 1 — `true` solo cuando el bloqueo es forzable Y quien consulta es SuperAdmin (el
   * backend decide el rol). Con `true` el wizard ofrece "Forzar matrícula" / "Ir a traspaso"; sin
   * él (ausente o `false`) queda el banner de bloqueo de siempre.
   */
  canForce?: boolean;
  /** Organismo donde está matriculado hoy el vehículo, si el proveedor lo informa. */
  transitOfficeName?: string | null;
  /** Fecha de registro de la matrícula existente (`yyyy-MM-dd` o formato crudo del proveedor). */
  registrationDate?: string | null;
  /**
   * Token de la consulta guardada por el backend en el 422 «ya matriculado». Reenviarlo con
   * `forzarMatricula` evita repetir la consulta (paga) al RUNT. `null` si no viene.
   */
  previewToken?: string | null;
}

/**
 * AC1/AC2 (HU #10884) — detecta el bloqueo DURO "vehículo ya matriculado" (422
 * `VEHICLE_STATE_INVALID_FOR_TYPE`, CF-03 de HU #10877) que puede devolver el preflight de
 * consulta de vehículo y extrae `vehicleStatus`/`procedureType` para diferenciar el mensaje:
 * `ACTIVO` (el RUNT reporta el vehículo ya matriculado) y `APROBADO_FLIT` (ya existe una
 * matrícula APROBADA en FLIT para el mismo VIN) ⇒ AC1 "ya matriculado"; `DESCONOCIDO` (el RUNT no
 * respondió o no trajo el dato) ⇒ AC2 "RUNT sin dato". A diferencia del check informativo (HU
 * #10538) o del "riesgo aceptado" sobre un fail clásico de `estado_vehiculo`, este bloqueo NO es
 * subsanable: no se ofrece continuar.
 *
 * Duck-typing sobre `{ status, problem }`, mismo patrón que `getDuplicateActiveProcedureId`.
 */
export function getVehicleStateBlock(err: unknown): VehicleStateBlockInfo | null {
  if (!err || typeof err !== 'object') return null;
  const { status, problem } = err as { status?: unknown; problem?: unknown };
  if (status !== 422 || !problem || typeof problem !== 'object') return null;
  const { title, vehicleStatus, procedureType, canForce, transitOfficeName, registrationDate, previewToken } =
    problem as {
      title?: unknown;
      vehicleStatus?: unknown;
      procedureType?: unknown;
      canForce?: unknown;
      transitOfficeName?: unknown;
      registrationDate?: unknown;
      previewToken?: unknown;
    };
  if (title !== 'VEHICLE_STATE_INVALID_FOR_TYPE' || typeof vehicleStatus !== 'string') return null;
  const texto = (v: unknown) => (typeof v === 'string' && v.trim() !== '' ? v.trim() : null);
  return {
    vehicleStatus,
    procedureType: typeof procedureType === 'string' ? procedureType : '',
    canForce: canForce === true,
    transitOfficeName: texto(transitOfficeName),
    registrationDate: texto(registrationDate),
    previewToken: texto(previewToken),
  };
}

/**
 * HU #11199 (AC3) / HU #11200 (AC2/AC3) — detecta el bloqueo del organismo de tránsito (422
 * `TRANSIT_OFFICE_NOT_AVAILABLE`): el organismo no está activo en FLIT o no está habilitado para la
 * compañía gestora. En matrícula inicial es la secretaría que el gestor eligió; en traspaso es el
 * organismo donde el RUNT dice que está matriculado el vehículo. Como en ambos casos lo que el gestor
 * debe hacer es lo mismo (pedirle al administrador que lo active y lo habilite), no se distingue el
 * motivo: la señal es booleana a propósito.
 *
 * Duck-typing sobre `{ status, problem }`, mismo patrón que `getVehicleStateBlock`.
 */
/**
 * Detecta el bloqueo DURO «el vehículo no tiene carrocería que cambiar» (422
 * `VEHICLE_BODY_TYPE_MISSING`) que devuelven la consulta previa del paso 1 y el preflight al crear
 * el trámite. Booleano a propósito: solo aplica a un tipo de trámite (el cambio de carrocería) y lo
 * que el gestor debe hacer es siempre lo mismo —escoger otro tipo—, así que no hay variantes de
 * mensaje que distinguir como sí las tiene {@link getVehicleStateBlock}.
 *
 * Duck-typing sobre `{ status, problem }`, mismo patrón que {@link isTransitOfficeUnavailable}.
 */
export function isVehicleBodyTypeMissing(err: unknown): boolean {
  if (!err || typeof err !== 'object') return false;
  const { status, problem } = err as { status?: unknown; problem?: unknown };
  if (status !== 422 || !problem || typeof problem !== 'object') return false;
  return (problem as { title?: unknown }).title === 'VEHICLE_BODY_TYPE_MISSING';
}

/**
 * Epic #12550 — Ruta Corta ante un organismo que la compañía no tiene habilitado (422
 * `organismo_runt_no_habilitado`). Devuelve el nombre del organismo que reporta el RUNT, o `null` si
 * el error es otro. No es subsanable desde el trámite: la matrícula se radica ante ese organismo o no
 * se crea.
 */
export function getOrganismoRuntNoHabilitado(err: unknown): string | null {
  if (!err || typeof err !== 'object') return null;
  const { status, problem } = err as { status?: unknown; problem?: unknown };
  if (status !== 422 || !problem || typeof problem !== 'object') return null;
  const { title, transitOfficeName } = problem as { title?: unknown; transitOfficeName?: unknown };
  if (title !== 'organismo_runt_no_habilitado') return null;
  return typeof transitOfficeName === 'string' && transitOfficeName.trim() !== ''
    ? transitOfficeName
    : 'el organismo reportado por el RUNT';
}

export function isTransitOfficeUnavailable(err: unknown): boolean {
  if (!err || typeof err !== 'object') return false;
  const { status, problem } = err as { status?: unknown; problem?: unknown };
  if (status !== 422 || !problem || typeof problem !== 'object') return false;
  return (problem as { title?: unknown }).title === 'TRANSIT_OFFICE_NOT_AVAILABLE';
}

/**
 * Consulta RUES sin trámite (paso 1, empresa vinculadora del tipo de servicio PÚBLICO) — distingue el
 * fallo transitorio del proveedor (503, NO es culpa del operador: se ofrece reintentar) del caso
 * "el proveedor respondió y el NIT no existe" (200 con `found:false`, que no lanza excepción).
 *
 * Duck-typing sobre `{ status }`, mismo patrón que `isTransitOfficeUnavailable`.
 */
export function isRuesPreviewUnavailable(err: unknown): boolean {
  if (!err || typeof err !== 'object') return false;
  const { status } = err as { status?: unknown };
  return status === 503;
}

/**
 * Nombre de archivo de una cabecera `Content-Disposition` (`filename="x.pdf"` o
 * `filename*=UTF-8''x%20y.pdf`). Cadena vacía si no viene.
 */
export function parseContentDispositionFilename(cd: string | null | undefined): string {
  const header = cd ?? '';
  const star = /filename\*=(?:UTF-8'')?([^;]+)/i.exec(header);
  const plain = /filename="?([^";]+)"?/i.exec(header);
  const raw = (star?.[1] ?? plain?.[1] ?? '').trim();
  if (!raw) return '';
  try {
    return decodeURIComponent(raw);
  } catch {
    // raw no era URI-encoded; se usa tal cual.
    return raw;
  }
}

/**
 * GET binario con token: devuelve blob + filename/mimetype resueltos de la respuesta. Lo comparten
 * la descarga propia (`downloadAttachment`) y la de red (`downloadNetworkAttachment`, HU #12411).
 * Un fallo lleva `status` para que quien llama distinga rechazo de alcance (403/404) de error técnico.
 */
async function downloadBinary(
  path: string,
  headers: HeadersInit,
  fallbackFilename: string,
): Promise<{ blob: Blob; filename: string; mimetype: string }> {
  const res = await fetch(apiUrl(path), { headers });
  if (!res.ok) {
    const body = await res.text().catch(() => '');
    throw new TramitesApiError(
      res.status,
      `${res.status} ${res.statusText}${body ? ': ' + body : ''}`,
      parseProblem(body),
    );
  }
  const blob = await res.blob();
  const mimetype = res.headers.get('content-type') ?? 'application/octet-stream';
  const filename = parseContentDispositionFilename(res.headers.get('content-disposition'));
  return { blob, filename: filename || fallbackFilename, mimetype };
}

/**
 * GET de un PDF generado por el servidor (tracking del trámite, trazabilidad de identidad). A diferencia de
 * `downloadBinary`, el mensaje del error es el `detail` del ProblemDetails tal cual (los textos H-1/H-2
 * del contrato llegan listos para el usuario) y, sin cuerpo JSON, un texto amable: nunca el HTML de un gateway.
 */
async function downloadPdfBinary(
  path: string,
  headers: HeadersInit,
  fallbackFilename: string,
): Promise<{ blob: Blob; filename: string; mimetype: string }> {
  const res = await fetch(apiUrl(path), { headers });
  if (!res.ok) {
    const body = await res.text().catch(() => '');
    throw new TramitesApiError(res.status, problemMessage(res, body), parseProblem(body));
  }
  const blob = await res.blob();
  const mimetype = res.headers.get('content-type') ?? 'application/pdf';
  const filename = parseContentDispositionFilename(res.headers.get('content-disposition'));
  return { blob, filename: filename || fallbackFilename, mimetype };
}

// Exportado para que otros clientes del mismo dominio (p. ej. lib/api/ui-preferences.ts)
// reutilicen el mismo manejo de errores/JSON en vez de reimplementarlo.
export async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const token = getToken();
  const res = await fetch(apiUrl(path), {
    ...init,
    headers: {
      ...JSON_HEADERS,
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
      ...init?.headers,
    },
  });
  if (!res.ok) {
    const body = await res.text().catch(() => '');
    const problem = parseProblem(body);
    // Bug #13194 (P4) — el gate de firma tiene copy propio (partes + correo de VID); el resto, el detail.
    const message = esFirmaPendiente(problem)
      ? mensajeFirmaPendiente(problem)
      : problemMessage(res, body);
    throw new TramitesApiError(res.status, message, problem);
  }

  if (res.status === 204) {
    return undefined as T;
  }

  const contentLength = res.headers.get('content-length');
  if (contentLength === '0') {
    return undefined as T;
  }

  const text = await res.text();
  if (!text.trim()) {
    return undefined as T;
  }

  // Lo «manual» del flujo de identidad solo lo ve el Super Admin FLIT: para el resto es una validación biométrica normal.
  return ocultarManualAlCliente(JSON.parse(text) as T, isSuperAdmin(decodeJwtPayload(token)));
}

/**
 * Tenant "activo" para llamadas per-instance (#1). El backend deriva el tenant del JWT para
 * usuarios de compañía; un SuperAdmin que abre el trámite de OTRA compañía fija aquí el tenant de
 * esa fila para que las llamadas per-instance lo lleven en X-Tenant-Id. Lo setea la página del
 * wizard desde el query param `?t=` (ver app/tramites/[instanceId]).
 */
let activeTramitesTenant: string | undefined;

/** Fija (o limpia) el tenant activo para las llamadas per-instance de trámites. */
export function setActiveTramitesTenant(tenantId: string | undefined): void {
  activeTramitesTenant = tenantId;
}

/** tenant_id del JWT en cookie (company-user). `undefined` si no hay token o claim. */
function jwtTenantId(): string | undefined {
  return decodeJwtPayload(getToken())?.tenant_id ?? undefined;
}

/** Epic #12543 — documento de T&C vigente (GET /terms-acceptances/current). */
export interface ProcedureTermsInfo {
  url: string;
}

/** Epic #12543 — aceptación registrada (POST /terms-acceptances → 201). */
export interface ProcedureTermsAcceptance {
  id: string;
  procedureTypeCode: string;
  termsUrl: string;
  acceptedAt: string;
}

/**
 * Headers de runtime: Bearer del JWT + X-Tenant-Id resuelto. La resolución del tenant es:
 * explícito → tenant activo (superadmin abriendo otra compañía) → tenant del JWT (company-user).
 * Para un company-user el backend igual lo sobrescribe desde el token (defensa); enviarlo solo
 * mantiene la llamada coherente. NO es el header X-Flit-SuperAdmin de parametrización.
 */
// Exportado por el mismo motivo que `request`: es el único lugar que resuelve Bearer +
// X-Tenant-Id (explícito → tenant activo → JWT), y otros clientes (ui-preferences.ts) lo
// necesitan tal cual, sin duplicar la resolución de tenant.
/** Solo `Authorization`, sin `X-Tenant-Id`: para las rutas `network/**` (el alcance va en el JWT). */
function authOnlyHeader(): HeadersInit {
  const token = getToken();
  return token ? { Authorization: `Bearer ${token}` } : {};
}

/**
 * HU #12706 — «todas las compañías»: pasado como tenant a una lectura transversal (p. ej. el listado de
 * Validación de Identidad), la petición sale SIN `X-Tenant-Id`. Solo tiene efecto para un SuperAdmin: el
 * backend decide «todas» por el rol del token, nunca por la ausencia del header, y a cualquier otro rol
 * el middleware le impone su compañía. Sin este modo, `tenantHeader` caería al tenant del JWT y el
 * SuperAdmin vería solo su propia compañía interna.
 */
export const ALL_TENANTS = '*';

/**
 * Query string de la grilla por persona de Validación de Identidad: la usan la ruta propia y la de red
 * (HU #12709), para que un mismo filtro viaje igual por las dos. Vacíos/undefined no se envían;
 * `standalone` es booleano explícito (no se pierde `false`).
 */
function biometricPersonParams(filters: TenantBiometricPersonFilters): URLSearchParams {
  const params = new URLSearchParams();
  const add = (key: string, value: string | number | undefined) => {
    if (value === undefined) return;
    const s = typeof value === 'number' ? String(value) : value.trim();
    if (s !== '') params.set(key, s);
  };
  add('name', filters.name);
  add('documentType', filters.documentType);
  add('documentNumber', filters.documentNumber);
  add('referenceNumber', filters.referenceNumber);
  add('status', filters.status);
  add('createdFrom', filters.createdFrom);
  add('createdTo', filters.createdTo);
  add('vigenciaEstado', filters.vigenciaEstado);
  add('expiraDesde', filters.expiraDesde);
  add('expiraHasta', filters.expiraHasta);
  add('venceEnDias', filters.venceEnDias);
  add('page', filters.page);
  add('pageSize', filters.pageSize);
  if (filters.standalone !== undefined) {
    params.set('standalone', String(filters.standalone));
  }
  return params;
}

async function leerCertificadoPdf(
  res: Response,
  validationId: string,
): Promise<{ blob: Blob; filename: string; mimetype: string }> {
  if (!res.ok) {
    const body = await res.text().catch(() => '');
    throw new Error(problemMessage(res, body));
  }
  const blob = await res.blob();
  const mimetype = res.headers.get('content-type') ?? 'application/pdf';
  const cd = res.headers.get('content-disposition') ?? '';
  const star = /filename\*=(?:UTF-8'')?([^;]+)/i.exec(cd);
  const plain = /filename="?([^";]+)"?/i.exec(cd);
  const raw = star?.[1] ?? plain?.[1] ?? '';
  let filename = raw.trim();
  try {
    filename = raw ? decodeURIComponent(raw.trim()) : '';
  } catch {
    // raw no era URI-encoded; se usa tal cual.
  }
  return {
    blob,
    filename: filename || `certificado_identidad_${validationId}.pdf`,
    mimetype,
  };
}

export function tenantHeader(tenantId?: string): HeadersInit {
  const headers: Record<string, string> = {};
  const token = getToken();
  if (token) headers.Authorization = `Bearer ${token}`;
  if (tenantId === ALL_TENANTS) return headers;
  const resolved = tenantId ?? activeTramitesTenant ?? jwtTenantId();
  if (resolved) headers['X-Tenant-Id'] = resolved;
  return headers;
}

/**
 * SHA-256 del archivo en hex minúsculas. En la subida directa a S3 el binario no pasa por el API,
 * así que el hash de integridad lo calcula el navegador (Web Crypto, requiere contexto seguro:
 * https o localhost) y se envía al registrar la metadata del adjunto.
 */
async function sha256Hex(file: File): Promise<string> {
  const buffer = await file.arrayBuffer();
  const digest = await crypto.subtle.digest('SHA-256', buffer);
  return Array.from(new Uint8Array(digest))
    .map((b) => b.toString(16).padStart(2, '0'))
    .join('');
}


/**
 * Una página del listado de trámites, con el `total` del universo filtrado.
 *
 * Los defaults de los campos async (HU #10350 / #11056) se aplican AQUÍ y no en cada llamador: un
 * backend que todavía no exponga una columna deja la tabla funcionando en vez de romper el render.
 */
/** Cuerpo y cabeceras del camino POST. El tenant sigue viajando por cabecera, no por el cuerpo. */
function searchPayload(params: ListInstancesParams) {
  const headers: Record<string, string> = {};
  if (params.filterTenantId) headers['X-Tenant-Id'] = params.filterTenantId;
  const { filterTenantId: _tenant, ...body } = params;
  return { headers, body };
}

/**
 * Una página del listado con `total`, por POST y con condiciones.
 *
 * Comparte con {@link listInstancesPage} la normalización de los campos async: se aplica en
 * {@link normalizeInstances} para que las dos rutas no puedan divergir en qué defaults ponen.
 */
async function searchInstances(
  params: ListInstancesParams,
): Promise<{ items: InstanceSummary[]; total: number }> {
  const { headers, body } = searchPayload(params);
  const res = await request<InstancesResponse>('/api/v1/tramites/instances/search', {
    method: 'POST',
    headers,
    body: JSON.stringify(body),
  });
  const items = normalizeInstances(res?.items);
  return { items, total: res?.total ?? items.length };
}

/**
 * HU #12194 — historial operativo de una placa.
 *
 * <p>Endpoint propio y no `listInstances({ placa })` porque el alcance NO es el mismo: el historial
 * lo resuelve el servidor por rol (SuperAdmin ve la placa en todas las compañías; el resto solo en
 * la suya) y fija el orden cronológico descendente. El cliente no manda `sortBy` ni tenant: si los
 * mandara, estaría reproduciendo una decisión que ya es del servidor y podría divergir de ella.</p>
 *
 * <p>Una placa sin trámites responde `200` con lista vacía, nunca `404`: el vacío es un resultado,
 * no un error, y quien llama debe pintarlo como estado vacío.</p>
 */
async function listPlateHistory(params: {
  placa: string;
  skip?: number;
  take?: number;
}): Promise<{ items: InstanceSummary[]; total: number }> {
  const qs = new URLSearchParams();
  // La normalización canónica la hace el servidor (Trim + upper); aquí solo se evita mandar
  // espacios de sobra que ensucian la URL.
  qs.set('placa', params.placa.trim());
  if (params.skip !== undefined) qs.set('skip', String(params.skip));
  if (params.take !== undefined) qs.set('take', String(params.take));

  const res = await request<InstancesResponse>(
    `/api/v1/tramites/instances/plate-history?${qs.toString()}`,
  );
  const items = normalizeInstances(res?.items);
  return { items, total: res?.total ?? items.length };
}

/**
 * HU #12578 (Feature #12565) — vista dedicada "Revocatorias" del lado gestor.
 * `GET /api/v1/tramites/revocation-requests`, tenant-scoped por `X-Tenant-Id` (mismo patrón que el
 * resto de `/api/v1/tramites/...`). `statuses` viaja como `estado` separado por comas (mismo criterio
 * tolerante que `ParseEstados` del backend); vacío/omitido = todos los sub-estados.
 */
async function listRevocationRequests(
  params: RevocationRequestListParams = {},
  tenantId?: string,
): Promise<RevocationRequestListResponse> {
  const qs = new URLSearchParams();
  if (params.statuses?.length) qs.set('estado', params.statuses.join(','));
  if (params.requestedFrom) qs.set('requestedFrom', params.requestedFrom);
  if (params.requestedTo) qs.set('requestedTo', params.requestedTo);
  if (params.transitOfficeId) qs.set('transitOfficeId', params.transitOfficeId);
  if (params.skip !== undefined) qs.set('skip', String(params.skip));
  if (params.take !== undefined) qs.set('take', String(params.take));
  const query = qs.toString();

  const res = await request<RevocationRequestListResponse>(
    `/api/v1/tramites/revocation-requests${query ? `?${query}` : ''}`,
    { headers: tenantHeader(tenantId) },
  );
  const items: RevocationRequestListItem[] = res?.items ?? [];
  return {
    items,
    total: res?.total ?? items.length,
    skip: res?.skip ?? params.skip ?? 0,
    take: res?.take ?? params.take ?? 20,
  };
}

async function listInstancesPage(
  params: ListInstancesParams,
): Promise<{ items: InstanceSummary[]; total: number }> {
  const headers: Record<string, string> = {};
  if (params.filterTenantId) headers['X-Tenant-Id'] = params.filterTenantId;

  const { filterTenantId: _tenant, ...query } = params;
  const qs = buildListInstancesSearchParams(query).toString();
  const path = qs ? `/api/v1/tramites/instances?${qs}` : '/api/v1/tramites/instances';

  const res = await request<InstancesResponse>(path, { headers });

  const items = normalizeInstances(res?.items);

  // Sin `total` (ruta histórica, sin paginación) el respaldo es el tamaño de la página: nunca
  // promete filas que no existen, que es el error que sí se notaría al exportar.
  return { items, total: res?.total ?? items.length };
}

/**
 * Defaults seguros de los campos async (HU #10350 / #11056): un backend que aún no exponga una
 * columna deja la tabla funcionando en vez de romper el render.
 */
function normalizeInstances(items: InstanceSummary[] | undefined): InstanceSummary[] {
  return (items ?? []).map((item) => ({
    ...item,
    draftFinalizedAt: item.draftFinalizedAt ?? null,
    identityValidationStatus: item.identityValidationStatus ?? null,
    signaturePending: item.signaturePending ?? false,
    canSubmit: item.canSubmit ?? false,
    prioritario: item.prioritario ?? false,
    // HU #11056 — mismo criterio: un backend que aún no exponga estas columnas deja la tabla
    // funcionando. `fuente` cae a 'dashboard' (el origen por defecto), y los estados de "Firmado" a
    // null = "no aplica", que es la lectura conservadora: no inventa un estado que no se conoce.
    updatedAt: item.updatedAt ?? null,
    gestorNombre: item.gestorNombre ?? null,
    fuente: item.fuente ?? 'dashboard',
    firmaVendedorEstado: item.firmaVendedorEstado ?? null,
    firmaCompradorEstado: item.firmaCompradorEstado ?? null,
    consolidadoAttachmentId: item.consolidadoAttachmentId ?? null,
    // HU #12791 — backend anterior al campo ⇒ null (la UI no infiere vigencia).
    consolidadoWizard: item.consolidadoWizard ?? null,
  }));
}

export const tramitesClient = {
  // AC1 — selector solo published. Sin header de tenant.
  listPublishedProcedureTypes: () =>
    request<ProcedureTypeSummary[]>(
      '/api/v1/tramites/procedure-types?publicationStatus=published',
    ),

  // AC2 — config pública por code (string).
  getConfiguration: (code: string) =>
    request<ProcedureConfiguration>(
      `/api/v1/procedure-types/${encodeURIComponent(code)}/configuration`,
    ),

  // POST create — tenant viaja en el BODY (inconsistencia documentada del contrato).
  createInstance: (body: CreateInstanceRequest) =>
    request<ProcedureInstanceSummary>('/api/v1/tramites/instances', {
      method: 'POST',
      body: JSON.stringify(body),
    }),

  // Slice M6 — listado de instancias para la tabla "Trámites en curso".
  // GET devuelve { items, total? }; se desempaqueta al arreglo para el consumidor.
  // #1 — El tenant lo deriva el backend del JWT: company-user ve solo su compañía. El SuperAdmin
  // ve TODO; solo se manda X-Tenant-Id si elige una compañía (filterTenantId).
  // Acepta string legacy (= filterTenantId) o un objeto con filtros/orden server-side.
  listInstances: async (
    filterTenantIdOrParams?: string | ListInstancesParams,
  ): Promise<InstanceSummary[]> => {
    const params: ListInstancesParams =
      typeof filterTenantIdOrParams === 'string'
        ? { filterTenantId: filterTenantIdOrParams }
        : (filterTenantIdOrParams ?? {});
    return (await listInstancesPage(params)).items;
  },

  /**
   * HU #12104 — el MISMO listado pero conservando el `total`, que es cuántos trámites cumplen los
   * filtros en el universo entero y no cuántos vinieron en esta página.
   *
   * <p>Existe porque `listInstances` desempaqueta al arreglo y ese número se perdía. Quien exporta
   * necesita saber cuándo parar de pedir páginas: sin el total tendría que seguir pidiendo hasta
   * recibir una vacía, que es una petición de más en cada exportación y no distingue «ya no hay»
   * de «esta página falló».</p>
   *
   * <p>Ojo con el contrato del endpoint: el `total` SOLO viaja por el camino filtrado/ordenado, y
   * ese camino se activa con cualquier parámetro —incluidos `skip`/`take`—. Un recorrido que no
   * mande paginación cae en la ruta histórica (top-N sin filtros) y se queda sin total; por eso el
   * respaldo es el tamaño de la página, que al menos nunca promete filas que no existen.</p>
   */
  listInstancesPage: (params: ListInstancesParams = {}) => listInstancesPage(params),

  /**
   * HU #12194 — historial de trámites de una placa, paginado y con el `total` del universo.
   *
   * <p>El alcance por compañía y el orden (createdAt desc) los decide el servidor según el rol de
   * quien consulta; por eso la firma solo admite placa y paginación.</p>
   */
  listPlateHistory: (params: { placa: string; skip?: number; take?: number }) =>
    listPlateHistory(params),

  /**
   * Feature B — PDF del historial de una placa: TODOS sus trámites (la pantalla pagina). Mismo alcance que
   * `plate-history`: solo el JWT (sin `X-Tenant-Id`), como `listPlateHistory`.
   * `GET /api/v1/tramites/instances/plate-history/pdf?placa=`.
   */
  downloadPlateHistoryPdf: (placa: string): Promise<{ blob: Blob; filename: string; mimetype: string }> =>
    downloadPdfBinary(
      `/api/v1/tramites/instances/plate-history/pdf?placa=${encodeURIComponent(placa.trim())}`,
      tenantHeader(ALL_TENANTS),
      // Sin la placa en el nombre (REX/JULES, como el servidor): historial-placa-{aaaammdd}.pdf, fecha de Colombia.
      `historial-placa-${new Intl.DateTimeFormat('en-CA', { timeZone: 'America/Bogota' }).format(new Date()).replaceAll('-', '')}.pdf`,
    ),

  /**
   * HU #12106 — el listado por POST, que es el ÚNICO camino que admite condiciones.
   *
   * <p>Lo usan la tabla y el recorrido del export, así que un filtro nuevo llega a los dos a la vez.
   * Es POST y no un GET con más parámetros porque placa, VIN y radicado aceptan pegar una lista
   * completa desde Excel, y unos cientos de valores no caben en una query string.</p>
   */
  searchInstances: (params: ListInstancesParams = {}) => searchInstances(params),

  /**
   * HU #12578 (Feature #12565) — vista dedicada "Revocatorias" del lado gestor: listado filtrado a
   * trámites con solicitud de revocatoria en cualquier sub-estado (AC1), con los mismos filtros del
   * listado general (fecha, OT, estado).
   */
  listRevocationRequests: (params: RevocationRequestListParams = {}, tenantId?: string) =>
    listRevocationRequests(params, tenantId),

  // ── HU #12362 / #12358 — lectura consolidada de la red (cabeza de grupo) ──────────────────────
  //
  // Mismo shape que las rutas propias más `tenantId`/`tenantName` del dueño de cada fila. NO viaja
  // `X-Tenant-Id`: el alcance («yo + mis hijas») lo resuelve el servidor desde el JWT y una cabecera
  // de tenant aquí sería una forma de pedir «otra compañía», que es justo lo que estas rutas no
  // admiten. Cada ítem sale marcado `fromNetwork: true` para que `isNetworkReadOnly` lo reconozca
  // por PROCEDENCIA aunque coincida el tenant. Sin tipos OpenAPI regenerados (encargo).
  //
  // HU #12363 — `childTenantId` (un hijo concreto) viaja en el CUERPO y es lo único de alcance que
  // el cliente manda: el servidor lo intersecta con la red del JWT, así que un id ajeno devuelve
  // cero filas, nunca datos de otra compañía (AC7). No se manda lista de tenants ni cabecera.

  /** Listado consolidado de la red. `POST /api/v1/tramites/network/instances/search`. */
  searchNetworkInstances: async (
    params: ListInstancesParams & NetworkChildFilter = {},
  ): Promise<{ items: NetworkInstanceSummary[]; total: number }> => {
    const { filterTenantId: _tenant, ...body } = params;
    const res = await request<{ items?: NetworkInstanceSummary[]; total?: number }>(
      '/api/v1/tramites/network/instances/search',
      { method: 'POST', body: JSON.stringify(body) },
    );
    const items = normalizeInstances(res?.items).map((it) => ({
      ...(it as NetworkInstanceSummary),
      tenantName: (it as NetworkInstanceSummary).tenantName ?? it.companiaNombre ?? '',
      fromNetwork: true as const,
    }));
    return { items, total: res?.total ?? items.length };
  },

  /** Conteo por estado del universo consolidado. Vacío ante fallo, como su gemelo propio. */
  searchNetworkEstadoCounts: async (
    params: ListInstancesParams & NetworkChildFilter = {},
  ): Promise<Record<string, number>> => {
    const { filterTenantId: _tenant, ...body } = params;
    try {
      return (
        (await request<Record<string, number>>(
          '/api/v1/tramites/network/instances/estado-counts',
          { method: 'POST', body: JSON.stringify(body) },
        )) ?? {}
      );
    } catch {
      return {};
    }
  },

  /**
   * Totales por familia del universo consolidado (pestañas del listado). `null` ante cualquier fallo
   * —incluido el 404 de un backend que aún no expone la ruta—: las pestañas se pintan sin números.
   */
  searchNetworkFamiliaCounts: async (
    params: ListInstancesParams & NetworkChildFilter = {},
  ): Promise<FamiliaCountsResponse | null> => {
    const { filterTenantId: _tenant, modalidad: _modalidad, ...body } = params;
    try {
      return (
        (await request<FamiliaCountsResponse>('/api/v1/tramites/network/instances/familia-counts', {
          method: 'POST',
          body: JSON.stringify(body),
        })) ?? null
      );
    } catch {
      return null;
    }
  },

  /**
   * Detalle de un trámite de la red. `GET /api/v1/tramites/network/instances/{id}`.
   *
   * El contrato (`NetworkProcedureDetailResponse`, #12358) ENVUELVE el detalle:
   * `{ tenantId, tenantName, instance }`, donde `instance` es el mismo objeto que devuelve
   * `GET /instances/{id}` al propio cliente (actors, fieldValues, statusHistory, events…). Aquí se
   * aplana a `ProcedureInstanceDetail & NetworkOwned` para que el modal y sus secciones lean el
   * MISMO shape en consulta y en propio. Los `tenantId`/`tenantName` del sobre mandan sobre los de
   * `instance` (son el dueño del trámite tal como lo resolvió la cabeza).
   */
  getNetworkInstance: async (id: string): Promise<NetworkInstanceDetail> => {
    const res = await request<NetworkProcedureDetailResponse>(
      `/api/v1/tramites/network/instances/${id}`,
    );
    return desenvolverDetalleDeRed(res);
  },

  /**
   * HU #12106 — por qué se puede filtrar el listado. La barra se pinta a partir de esta respuesta,
   * así que un campo nuevo aparece en pantalla sin desplegar frontend.
   */
  listFilterFields: async (filterTenantId?: string): Promise<QueryField[]> => {
    const headers: Record<string, string> = {};
    if (filterTenantId) headers['X-Tenant-Id'] = filterTenantId;
    return (await request<QueryField[]>('/api/v1/tramites/instances/fields', { headers })) ?? [];
  },

  /** Conteo por estado bajo las mismas condiciones. `estado` se ignora en el servidor. */
  searchEstadoCounts: async (params: ListInstancesParams = {}): Promise<Record<string, number>> => {
    const { headers, body } = searchPayload(params);
    try {
      return (
        (await request<Record<string, number>>('/api/v1/tramites/instances/estado-counts', {
          method: 'POST',
          headers,
          body: JSON.stringify(body),
        })) ?? {}
      );
    } catch {
      // Igual que su gemelo GET: unas tarjetas en blanco son mejor que una pantalla de error. La
      // tabla es lo que el gestor necesita.
      return {};
    }
  },

  /**
   * Totales por familia bajo las mismas condiciones (pestañas del listado). La familia se descarta del
   * cuerpo: cada pestaña dice cuántos hay de SU familia, no de la elegida. `null` si falla o la ruta
   * aún no existe: las pestañas se pintan sin números y no se muestra error.
   */
  searchFamiliaCounts: async (params: ListInstancesParams = {}): Promise<FamiliaCountsResponse | null> => {
    const { headers, body } = searchPayload(params);
    const { modalidad: _modalidad, ...sinFamilia } = body;
    try {
      return (
        (await request<FamiliaCountsResponse>('/api/v1/tramites/instances/familia-counts', {
          method: 'POST',
          headers,
          body: JSON.stringify(sinFamilia),
        })) ?? null
      );
    } catch {
      return null;
    }
  },

  /**
   * Conteo por estado para la tira de KPIs del listado, sobre el UNIVERSO que matchea los filtros
   * —no sobre la página que trae `listInstances`—.
   *
   * `estado` se ignora aunque venga en `params`: las tarjetas dicen cuántos hay de CADA estado bajo
   * el resto de criterios, así que acotarlas al estado ya seleccionado dejaría las otras seis en
   * cero. Se descarta aquí y no en cada llamador para que no se pueda olvidar en uno.
   *
   * Si el backend todavía no expone la ruta, devuelve un objeto vacío en vez de propagar: la tabla
   * es lo que el gestor necesita, y unas tarjetas en blanco son mejor que una pantalla de error.
   */
  listInstanceEstadoCounts: async (
    params: ListInstancesParams = {},
  ): Promise<Record<string, number>> => {
    const headers: Record<string, string> = {};
    if (params.filterTenantId) headers['X-Tenant-Id'] = params.filterTenantId;

    const {
      filterTenantId: _tenant,
      estado: _estado,
      sortBy: _sortBy,
      sortDir: _sortDir,
      skip: _skip,
      take: _take,
      ...query
    } = params;
    const qs = buildListInstancesSearchParams(query).toString();
    const path = qs
      ? `/api/v1/tramites/instances/estado-counts?${qs}`
      : '/api/v1/tramites/instances/estado-counts';

    try {
      const res = await request<InstanceEstadoCountsResponse>(path, { headers });
      return res?.counts ?? {};
    } catch {
      return {};
    }
  },

  // HU #10536 — marca/desmarca el trámite como prioritario (el OT lo revisa con primacía).
  // No cambia el estado del ciclo de vida; solo el flag de ordenamiento de los listados.
  setPriority: (id: string, prioritario: boolean, tenantId?: string) =>
    request<{ id: string; prioritario: boolean }>(
      `/api/v1/tramites/instances/${id}/priority`,
      {
        method: 'PATCH',
        headers: tenantHeader(tenantId),
        body: JSON.stringify({ prioritario }),
      },
    ),

  // ICT (paridad v1 handleChangePausedState) — pausar/reanudar un trámite ICT (solo borradores
  // origin='ict'). No cambia el estado del ciclo de vida; un trámite pausado no radica (guard 409 en submit).
  pauseInstance: (
    id: string,
    paused: boolean,
    observation?: string | null,
    tenantId?: string,
  ) =>
    request<{ id: string; isPaused: boolean; pausedObservation: string | null }>(
      `/api/v1/tramites/instances/${id}/pause`,
      {
        method: 'PUT',
        headers: tenantHeader(tenantId),
        body: JSON.stringify({ paused, observation: observation ?? null }),
      },
    ),

  // ICT (paridad v1 pause-unpause-massive, HU #14668) — pausar/reanudar en lote.
  // observationMode: keep | single | perItem. Backward-compat: ids+paused+observation sin mode.
  pauseInstancesMassive: (
    body:
      | {
          ids: string[];
          paused: boolean;
          observationMode?: 'keep' | 'single' | 'perItem';
          observation?: string | null;
          items?: { id: string; observation: string | null }[];
        }
      | string[],
    pausedOrTenant?: boolean | string,
    observation?: string | null,
    tenantId?: string,
  ) => {
    // Overload legacy: (ids, paused, observation?, tenantId?)
    const payload =
      Array.isArray(body)
        ? {
            ids: body,
            paused: Boolean(pausedOrTenant),
            observation: observation ?? null,
          }
        : {
            ids: body.ids,
            paused: body.paused,
            observationMode: body.observationMode,
            observation: body.observation ?? null,
            items: body.items,
          };
    const tenant =
      typeof body === 'object' && !Array.isArray(body)
        ? (pausedOrTenant as string | undefined)
        : tenantId;
    return request<{
      total: number;
      processed: number;
      detail: { id: string; ok: boolean; error: string | null }[];
    }>(`/api/v1/tramites/instances/pause-massive`, {
      method: 'POST',
      headers: tenantHeader(tenant),
      body: JSON.stringify(payload),
    });
  },

  // #2 — Organismos de tránsito habilitados para la empresa (tenant del header).
  // El operador solo puede elegir/enviar a estos en el FUR.
  listTransitOffices: async (
    tenantId?: string,
  ): Promise<TransitOfficeOption[]> => {
    const res = await request<TransitOfficesResponse>(
      '/api/v1/tramites/transit-offices',
      { headers: tenantHeader(tenantId) },
    );
    return res?.items ?? [];
  },

  // Captura del TIPO DE SERVICIO en el paso 1 (solo matrícula inicial, sección 18 del FUR). Catálogo
  // cerrado (6 valores) y sin tenant-scoping: el backend lo devuelve activos + ordenados por
  // sort_order (orden normativo del FUR); se ordena de nuevo aquí como defensa adicional.
  listVehicleServiceTypes: async (): Promise<VehicleServiceTypeOption[]> => {
    const res = await request<VehicleServiceTypesResponse>('/api/v1/tramites/vehicle-service-types');
    return (res?.items ?? []).slice().sort((a, b) => a.sortOrder - b.sortOrder);
  },

  /** Catálogo RUNT de colores (BD). Búsqueda server-side; no descarga el catálogo completo. */
  searchVehicleColors: async (
    search?: string,
    limit = 50,
    signal?: AbortSignal,
  ): Promise<{ id: string; code: string; name: string }[]> => {
    const params = new URLSearchParams();
    if (search?.trim()) params.set('search', search.trim());
    params.set('limit', String(limit));
    const qs = params.toString();
    const res = await request<{ items: { id: string; code: string; name: string }[] }>(
      `/api/v1/tramites/vehicle-colors${qs ? `?${qs}` : ''}`,
      { signal },
    );
    return res?.items ?? [];
  },

  /** Catálogo RUNT de carrocerías (BD). Con clase: solo esa clase; sin clase: respaldo. */
  searchVehicleBodyworks: async (
    vehicleClass?: string,
    search?: string,
    limit = 200,
    signal?: AbortSignal,
  ): Promise<{ id: string; code: string; name: string; classVehicle: string | null }[]> => {
    const params = new URLSearchParams();
    if (vehicleClass?.trim()) params.set('vehicleClass', vehicleClass.trim());
    if (search?.trim()) params.set('search', search.trim());
    params.set('limit', String(limit));
    const qs = params.toString();
    const res = await request<{
      items: { id: string; code: string; name: string; classVehicle: string | null }[];
    }>(`/api/v1/tramites/vehicle-bodyworks${qs ? `?${qs}` : ''}`, { signal });
    return res?.items ?? [];
  },

  // HU #13146 — quién firmará el mandato (solo lectura). La elección la hace la prelación y, cuando hace
  // falta, el OT al aprobar: no existe PUT para fijarlo.
  getMandateSigner: (id: string, tenantId?: string) =>
    request<MandateSignerPrevisto>(`/api/v1/tramites/instances/${id}/mandate-signer`, {
      headers: tenantHeader(tenantId),
    }),

  getInstance: (id: string, tenantId?: string) =>
    request<ProcedureInstanceDetail>(`/api/v1/tramites/instances/${id}`, {
      headers: tenantHeader(tenantId),
    }),

  // HU #14950 — observación del FUR con el trámite en `entregado` (409 estado_invalido, 422 observacion_demasiado_larga).
  putFurObservaciones: (id: string, observacion: string | null, tenantId?: string) =>
    request<FurObservacionesResult>(`/api/v1/tramites/instances/${id}/fur-observaciones`, {
      method: 'PUT',
      headers: tenantHeader(tenantId),
      body: JSON.stringify({ observacion }),
    }),

  // AC3 — guardar borrador (409 not_draft si ya enviada).
  patchFieldValues: (
    id: string,
    items: FieldValueInput[],
    tenantId?: string,
  ) =>
    request<ProcedureInstanceDetail>(
      `/api/v1/tramites/instances/${id}/field-values`,
      {
        method: 'PATCH',
        headers: tenantHeader(tenantId),
        body: JSON.stringify({ items }),
      },
    ),

  submitInstance: (id: string, tenantId?: string) =>
    request<ProcedureInstanceSummary>(
      `/api/v1/tramites/instances/${id}/submit`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
      },
    ),

  // HU #10350 (AC1) — finalizar el borrador: sella draftFinalizedAt SIN exigir identidad/FUR. El
  // trámite permanece en `draft`; la firma se dispara async cuando el cliente valida su identidad.
  // Distinto de submit (que sí radica a tránsito y exige identidad + gates completos).
  // 409 si la instancia no es draft o faltan datos (actores/documentos/organismo).
  finalizeDraft: (id: string, tenantId?: string) =>
    request<ProcedureInstanceSummary>(
      `/api/v1/tramites/instances/${id}/finalize-draft`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
      },
    ),

  // Slice 2 — actores del trámite. GET devuelve { actors }; se desempaqueta
  // para que los consumidores reciban directamente el arreglo.
  getActors: async (
    instanceId: string,
    tenantId?: string,
  ): Promise<ProcedureActor[]> => {
    const res = await request<ActorsResponse>(
      `/api/v1/tramites/instances/${instanceId}/actors`,
      { headers: tenantHeader(tenantId) },
    );
    return res?.actors ?? [];
  },

  /**
   * HU #12775/#12776 — obligatoriedad del certificado de Cámara de Comercio por actor jurídico.
   *
   * <p>Endpoint propio y no parte de `getActors` a propósito: lo que devuelve depende de la firma
   * del baúl y de las escrituras vigentes del tenant, que pueden cambiar sin que cambie ningún dato
   * del actor. Colgarlo de la respuesta de actores obligaría a recargarlos para refrescarlo.</p>
   *
   * <p>Con `actors` resuelve sobre ese borrador (lo que el gestor tiene en pantalla) en vez de sobre
   * los actores guardados, que solo se persisten con «Continuar y guardar» (HU #12777 AC1 / #12779).
   * No guarda nada.</p>
   *
   * <p>Ante un fallo devuelve `null`, no lanza: sin respuesta el paso se comporta como antes de esta
   * HU —sin buzón— en vez de dejar al gestor con el asistente roto.</p>
   */
  getCamaraComercioRequirements: async (
    instanceId: string,
    tenantId?: string,
    actors?: ProcedureActor[],
  ): Promise<CamaraComercioRequirement[] | null> => {
    const base = `/api/v1/tramites/instances/${instanceId}/camara-comercio-requirements`;
    try {
      const res = actors
        ? await request<{ requirements: CamaraComercioRequirement[] }>(`${base}/preview`, {
            method: 'POST',
            headers: tenantHeader(tenantId),
            body: JSON.stringify({ actors }),
          })
        : await request<{ requirements: CamaraComercioRequirement[] }>(base, {
            headers: tenantHeader(tenantId),
          });
      return res?.requirements ?? [];
    } catch {
      return null;
    }
  },

  // PUT set completo de actores (reemplaza el conjunto guardado).
  // withRetry: 1 reintento tras 300 ms solo si el error es de red (ECONNRESET /
  // fetch failed / network). Errores 4xx/5xx se propagan sin reintentar.
  saveActors: (
    instanceId: string,
    actors: ProcedureActor[],
    tenantId?: string,
  ) =>
    withRetry(() =>
      request<GuardarActoresResult | undefined>(`/api/v1/tramites/instances/${instanceId}/actors`, {
        method: 'PUT',
        headers: tenantHeader(tenantId),
        body: JSON.stringify({ actors }),
      }),
    ),

  // Slice M3 — autopopulado del actor desde RUNT por documento. Siempre 200
  // ante petición válida; `found=false` sin `providerUnavailable` => confirmación manual.
  runtPersonLookup: (
    instanceId: string,
    input: RuntPersonLookupInput,
    tenantId?: string,
  ) =>
    request<RuntPersonLookupResult>(
      `/api/v1/tramites/instances/${instanceId}/runt-person`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
        body: JSON.stringify(input),
      },
    ),

  // Confirmación manual de nombres y apellidos cuando el RUNT no entregó datos de la persona.
  confirmRuntPersonManually: (
    instanceId: string,
    input: RuntPersonManualConfirmationInput,
    tenantId?: string,
  ) =>
    request<RuntPersonLookupResult>(
      `/api/v1/tramites/instances/${instanceId}/runt-person/manual-confirmation`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
        body: JSON.stringify(input),
      },
    ),

  // Autopopulado JURÍDICO del actor desde RUES por NIT (bifurcación del "Consultar RUNT" para
  // persona jurídica). 200 con found=false => NIT inexistente (ingreso manual). 503 => proveedor
  // caído o token inválido (no se confunde con "no encontrado").
  ruesPersonLookup: (
    instanceId: string,
    input: RuesPersonLookupInput,
    tenantId?: string,
  ) =>
    request<RuesPersonLookupResult>(
      `/api/v1/tramites/instances/${instanceId}/rues-lookup`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
        body: JSON.stringify(input),
      },
    ),

  // Consulta RUES SIN trámite (paso 1, empresa vinculadora cuando el tipo de servicio es PÚBLICO):
  // sin instanceId, porque en creación diferida (CF-02) el trámite todavía no existe. `found:false`
  // (200) = el proveedor respondió y el NIT no existe; un 503 (proveedor caído) llega como excepción
  // y se distingue con `isRuesPreviewUnavailable`.
  ruesPreview: (input: RuesPreviewInput, tenantId?: string) =>
    request<RuesPreviewResult>('/api/v1/tramites/rues-preview', {
      method: 'POST',
      headers: tenantHeader(tenantId),
      body: JSON.stringify(input),
    }),

  // HU #10956 (revierte parcialmente HU #10885/#10878, AC2/AC3/AC4/AC5) — precarga SOLO datos de
  // CONTACTO (ciudad/correo/dirección/teléfono) de una persona ya conocida en el tenant, tras
  // resolver su identidad en vivo (RUNT/RUES/directorio). No es un lookup por instancia (no lleva
  // `instanceId` en la ruta): el actor más reciente de esa persona puede venir de CUALQUIER trámite
  // del tenant. Siempre 200; sin antecedentes responde los 4 campos en null (AC4), nunca 404.
  actorContactLookup: (
    input: ActorContactLookupInput,
    tenantId?: string,
  ) =>
    request<ActorContactLookupResult>(
      `/api/v1/tramites/actors/contact-lookup?tipoDocumento=${encodeURIComponent(input.tipoDocumento)}&numeroDocumento=${encodeURIComponent(input.numeroDocumento)}`,
      { headers: tenantHeader(tenantId) },
    ),

  // HU #10903/#10906 — escrituras activas y VIGENTES del tenant, para el collapse del primer paso del
  // wizard. Tenant-scoped por el header X-Tenant-Id (el backend lo impone desde el JWT; un SuperAdmin
  // acota con el tenant activo). GET devuelve { items }; se desempaqueta al arreglo (default seguro).
  fetchActiveDeeds: async (tenantId?: string): Promise<ActiveDeed[]> => {
    const res = await request<{ items: ActiveDeed[] }>(
      '/api/v1/tramites/deeds/active',
      { headers: tenantHeader(tenantId) },
    );
    return res?.items ?? [];
  },

  // HU #10903/#10906 — precarga comprador/vendedor por NIT desde el directorio del tenant. 200 con el
  // match (compañía + representante + firma/identidad vigentes) o 404 → null (el FE cae a RUES/RUNT).
  // Fetch crudo para distinguir el 404 "sin match" (esperado) de un error real; NO usa request()
  // porque su mensaje de error no expone el status para diferenciar el 404.
  lookupLegalRepresentativeByNit: async (
    nit: string,
    tenantId?: string,
  ): Promise<LegalRepresentativeLookupResult | null> => {
    const res = await fetch(
      apiUrl(`/api/v1/tramites/legal-representatives/lookup?nit=${encodeURIComponent(nit)}`),
      { headers: tenantHeader(tenantId) },
    );
    if (res.status === 404) return null;
    if (!res.ok) {
      const body = await res.text().catch(() => '');
      throw new Error(problemMessage(res, body));
    }
    const text = await res.text();
    return text.trim()
      ? (JSON.parse(text) as LegalRepresentativeLookupResult)
      : null;
  },

  // HU #10478 — proveedor primario de consulta resuelto para el tenant (por tipo). El wizard lo
  // consulta para adaptar la UI (ocultar el tipo de documento del propietario si el proveedor de
  // placa es Kyverum RUNT, que lo resuelve solo).
  // Epic #12543 — Términos y Condiciones antes de abrir el asistente. El GET dice qué documento
  // enlazar (la URL vive en el backend para que la evidencia y el enlace no diverjan); el POST
  // deja la aceptación registrada (usuario, fecha UTC, tipo de trámite, IP) y SOLO su 201 habilita
  // el formulario (RN-03). Lleva el tenant activo: el SuperAdmin acota la compañía en la que actúa.
  getCurrentProcedureTerms: () =>
    request<ProcedureTermsInfo>('/api/v1/tramites/terms-acceptances/current', {
      headers: tenantHeader(),
    }),

  acceptProcedureTerms: (procedureTypeCode: string) =>
    request<ProcedureTermsAcceptance>('/api/v1/tramites/terms-acceptances', {
      method: 'POST',
      headers: tenantHeader(),
      body: JSON.stringify({ procedureTypeCode }),
    }),

  getConsultationConfig: (tenantId?: string) =>
    request<ConsultationProvidersConfig>(
      `/api/v1/tramites/consultation-config`,
      { headers: tenantHeader(tenantId) },
    ),

  // #10201 — consulta real de fuentes externas (RUNT/SIMIT). Mapea
  // ConsultationResult del backend al shape PreflightSnapshot del panel.
  // HU #10885 (Feature #10862, CF-04): `forceRefresh` (AC2, botón "Actualizar") viaja como query
  // param opcional — default false (cero regresión) — y salta el reúso de caché en el backend
  // (ADR-0030). `fromCache`/`queriedAt` (AC1) viajan tal cual del DTO al PreflightSnapshot.
  runConsultation: async (
    instanceId: string,
    templateCode: string,
    tenantId?: string,
    forceRefresh = false,
  ): Promise<PreflightSnapshot> => {
    const query = forceRefresh ? '?forceRefresh=true' : '';
    const result = await request<ConsultationResult>(
      `/api/v1/tramites/instances/${instanceId}/consultations/${templateCode}${query}`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
      },
    );
    return {
      overall: result.overall,
      // El mapeo enumera campo por campo, así que todo lo que el servidor añada al check se pierde
      // aquí en silencio si no se agrega también. Le pasó a `datos` —el respaldo del proveedor:
      // vencimiento del SOAT, póliza, aseguradora, CDA—: el backend lo mandaba y el panel no lo veía
      // nunca, porque este `map` lo dejaba fuera. `details` llevaba el mismo tiempo perdido, y con él
      // el listado de comparendos bajo la advertencia de multas.
      checks: result.checks.map((c) => ({
        key: c.key,
        label: c.label,
        status: c.status,
        source: c.source,
        message: c.message ?? '',
        details: c.details ?? null,
        datos: c.datos ?? null,
      })),
      createdAt: new Date().toISOString(),
      fromCache: result.fromCache ?? false,
      queriedAt: result.queriedAt ?? null,
    };
  },

  // HU #10611 (Feature #10587) — valida el SOAT re-consultando el RUNT del vehículo con el trámite
  // en 'asignado'. El backend marca soat_estado (vigente/vencido/unknown) sin cambiar de estado.
  validateSoatViaRunt: (instanceId: string, tenantId?: string) =>
    request<ValidateSoatResult>(
      `/api/v1/tramites/instances/${instanceId}/soat/validate-runt`,
      { method: 'POST', headers: tenantHeader(tenantId) },
    ),

  /**
   * ADR-0059 — «Enviar al OT»: gestor en Asignado marca los checks opcionales (SOAT / impuesto) y el
   * trámite pasa a Entregado para la decisión del organismo.
   *
   * El trámite puede avanzar CON salvedades (p. ej. la compañía permite continuar sin SOAT vigente):
   * en ese caso llega `warningMessage` y la UI debe mostrarlo aunque la operación haya salido bien.
   */
  enviarAlOt: (
    instanceId: string,
    body: { soatPagado?: boolean; impuestoDepartamentalPagado?: boolean } = {},
    tenantId?: string,
  ) =>
    request<EnviarAlOtResult>(
      `/api/v1/tramites/instances/${instanceId}/enviar-al-ot`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
        body: JSON.stringify(body),
      },
    ),

  // ── Documentos / checklist (Slice 3) ────────────────────────────
  // Checklist guiado por la tipología: qué docTipos exige el trámite y
  // cuáles ya están satisfechos.
  getChecklist: (instanceId: string, tenantId?: string) =>
    request<ChecklistView>(
      `/api/v1/tramites/instances/${instanceId}/checklist`,
      { headers: tenantHeader(tenantId) },
    ),

  // GET adjuntos. Devuelve { attachments }; se desempaqueta al arreglo.
  getAttachments: async (
    instanceId: string,
    tenantId?: string,
  ): Promise<ProcedureAttachment[]> => {
    const res = await request<AttachmentsResponse>(
      `/api/v1/tramites/instances/${instanceId}/attachments`,
      { headers: tenantHeader(tenantId) },
    );
    return res?.attachments ?? [];
  },

  // HU #12034 — qué tipos de documento tienen OCR, según el backend. Es la fuente de verdad: sustituye
  // a la lista por modalidad que el frontend mantenía a mano y que podía contradecir a la BD en silencio.
  // Estático y sin inquilino, así que no manda X-Tenant-Id. Lanza si la respuesta no es OK; quien llama
  // decide qué hacer con el fallo (y en el hook la decisión es fallar ABIERTO: intentar el análisis).
  listOcrTipos: async (): Promise<readonly string[]> => {
    const res = await fetch(apiUrl('/api/v1/tramites/ocr/tipos'), { method: 'GET' });
    if (!res.ok) {
      const body = await res.text().catch(() => '');
      throw new Error(problemMessage(res, body));
    }
    const json = JSON.parse(await res.text()) as { tipos?: readonly string[] };
    return json.tipos ?? [];
  },

  // OCR semántico de un documento ANTES de subirlo al expediente. Multipart POST a través del API
  // (a diferencia de uploadAttachment, que sube el binario directo a S3). Devuelve el JSON extraído y,
  // en PDFs multi-documento, el recorte en base64. Lanza si la respuesta no es OK (proveedor caído/
  // timeout/tipo o archivo inválido) → el hook aborta la subida y ofrece carga manual.
  analyzeDocument: async (
    tipo: string,
    file: File,
    tenantId?: string,
  ): Promise<DocumentOcrResult> => {
    const form = new FormData();
    form.append('file', file);
    // Sin Content-Type manual: el navegador fija el boundary del multipart. tenantHeader añade Bearer + X-Tenant-Id.
    const res = await fetch(
      apiUrl(`/api/v1/tramites/ocr/${encodeURIComponent(tipo)}`),
      { method: 'POST', headers: tenantHeader(tenantId), body: form },
    );
    if (!res.ok) {
      const body = await res.text().catch(() => '');
      throw new Error(problemMessage(res, body));
    }
    return JSON.parse(await res.text()) as DocumentOcrResult;
  },

  // Cargue masivo: manda uno o varios archivos (o un .zip, que expande el backend) y devuelve las tres
  // listas de la pantalla de revisión. No sube nada: las piezas confirmadas las sube después el hook
  // por el flujo presign→S3→register de siempre. Lanza sólo si falla el lote entero (sin tipos, sin
  // archivos, topes excedidos); los fallos de un archivo suelto vienen dentro, en `errores`.
  analyzeBatch: async (
    tipos: readonly string[],
    files: readonly File[],
    tenantId?: string,
  ): Promise<BatchOcrResult> => {
    const form = new FormData();
    form.append('tipos', tipos.join(','));
    for (const file of files) form.append('files', file, file.name);

    const res = await fetch(apiUrl('/api/v1/tramites/ocr/lote'), {
      method: 'POST',
      headers: tenantHeader(tenantId),
      body: form,
    });
    if (!res.ok) {
      const body = await res.text().catch(() => '');
      throw new Error(problemMessage(res, body));
    }
    return JSON.parse(await res.text()) as BatchOcrResult;
  },

  /**
   * HU #10975 (Feature #10972) — persiste en `field_values` los campos que el OCR ya extrajo del
   * documento (p. ej. número de póliza y fechas del SOAT), que antes se pintaban en el panel de
   * validación y se descartaban. El backend aplica su propia whitelist por tipo y la regla de
   * precedencia (el dato de una consulta al RUNT manda sobre el de un PDF), así que aquí se manda
   * el JSON del OCR tal cual.
   */
  persistOcrFields: async (
    instanceId: string,
    tipo: string,
    fields: Record<string, unknown>,
    tenantId?: string,
  ): Promise<PersistOcrFieldsResult> => {
    // Solo los escalares de texto/número interesan: el backend descarta lo que no esté en su
    // whitelist, pero enviar arrays/objetos (paginas_documento, alertas…) solo infla el request.
    const planos: Record<string, string> = {};
    for (const [k, v] of Object.entries(fields)) {
      if (typeof v === 'string' && v.trim() !== '') planos[k] = v.trim();
      else if (typeof v === 'number') planos[k] = String(v);
    }

    const res = await fetch(
      apiUrl(`/api/v1/tramites/instances/${instanceId}/ocr-fields`),
      {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', ...tenantHeader(tenantId) },
        body: JSON.stringify({ tipo, fields: planos }),
      },
    );
    if (!res.ok) {
      const body = await res.text().catch(() => '');
      // Bug #13194 (P3) — en 'asignado' el 409 `soporte_soat_requerido` tiene que poder distinguirse.
      throw new TramitesApiError(res.status, problemMessage(res, body), parseProblem(body));
    }
    return JSON.parse(await res.text()) as PersistOcrFieldsResult;
  },

  // Subida directa navegador→storage (presigned, ADR-0057):
  //   1) presign  → el API registra el archivo en el file-manager y devuelve url + method + fields.
  //   2) PUT o POST al storage → el navegador sube el binario (PUT crudo en Contabo; POST policy en MinIO/S3).
  //   3) register → el API persiste la metadata del adjunto (incl. el sha256 que calcula el cliente).
  // Bug #14559 — `ocr` (opcional): veredicto OCR ya calculado en el cliente; viaja en el register como
  // códigos cerrados para que el adjunto lo conserve al volver al paso. Informativo (ADR-0085).
  uploadAttachment: async (
    instanceId: string,
    tipo: string,
    file: File,
    tenantId?: string,
    ocr?: AttachmentOcrVerdict,
  ): Promise<ProcedureAttachment> => {
    const mimetype = file.type || 'application/octet-stream';
    const filename = file.name || 'file';
    const sha256 = await sha256Hex(file);

    // 1) presign
    const presign = await request<PresignAttachmentResponse>(
      `/api/v1/tramites/instances/${instanceId}/attachments/presign`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
        body: JSON.stringify({ tipo, filename, mimetype, sizeBytes: file.size }),
      },
    );

    // 2) storage (PUT|POST según file-manager / ADR-0057)
    await uploadFileToPresignedUrl(presign, file);

    // 3) register
    return request<ProcedureAttachment>(
      `/api/v1/tramites/instances/${instanceId}/attachments/register`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
        body: JSON.stringify({
          tipo,
          filename,
          mimetype,
          sizeBytes: file.size,
          sha256,
          storagePath: presign.storagePath,
          ...(ocr ? { ocrStatus: ocr.status } : {}),
          ...(ocr?.reason ? { ocrReason: ocr.reason } : {}),
        }),
      },
    );
  },

  // GET descarga binaria de un adjunto. Devuelve el blob + filename/mimetype
  // (resueltos del Content-Disposition / Content-Type de la respuesta) para que
  // el consumidor dispare la descarga del navegador (blob → objectURL → anchor).
  downloadAttachment: (
    instanceId: string,
    attachmentId: string,
    tenantId?: string,
    fallbackFilename?: string,
  ): Promise<{ blob: Blob; filename: string; mimetype: string }> =>
    downloadBinary(
      `/api/v1/tramites/instances/${instanceId}/attachments/${attachmentId}/download`,
      tenantHeader(tenantId),
      fallbackFilename || attachmentId,
    ),

  // ── HU #12411 — documentos de un trámite de la red (cabeza de grupo), solo lectura ─────────────
  //
  // contrato B5 #12410. Mismas reglas que el resto de `network/**`: NO viaja `X-Tenant-Id` (el
  // alcance lo resuelve el servidor desde el JWT) y no existe `preview-url` de red: «Ver» se hace
  // con el MISMO binario de `download` re-empaquetado como blob en el navegador. Un 403
  // (`network_documents_disabled` / `network_scope_required`) o un 404 (`not_found`,
  // anti-enumeración) llegan como `TramitesApiError` con `status`, que `isScopeRejection` reconoce.

  /** Adjuntos de un trámite de la red. `GET /api/v1/tramites/network/instances/{id}/attachments`. */
  getNetworkAttachments: async (instanceId: string): Promise<ProcedureAttachment[]> => {
    // contrato B5 #12410 — `AttachmentDto[]` sin `previewUrl`. Se admite también el sobre
    // `{ attachments }` de la ruta propia por si el servidor los unifica.
    const res = await request<ProcedureAttachment[] | AttachmentsResponse | undefined>(
      `/api/v1/tramites/network/instances/${instanceId}/attachments`,
    );
    if (Array.isArray(res)) return res;
    return res?.attachments ?? [];
  },

  /**
   * Binario de un adjunto de la red.
   * `GET /api/v1/tramites/network/instances/{id}/attachments/{attachmentId}/download`.
   */
  downloadNetworkAttachment: (
    instanceId: string,
    attachmentId: string,
    fallbackFilename?: string,
  ): Promise<{ blob: Blob; filename: string; mimetype: string }> =>
    // contrato B5 #12410 — `Content-Disposition: attachment; filename=…`, sin `X-Tenant-Id`.
    downloadBinary(
      `/api/v1/tramites/network/instances/${instanceId}/attachments/${attachmentId}/download`,
      authOnlyHeader(),
      fallbackFilename || attachmentId,
    ),

  /**
   * Épica #14781 — PDF del tracking del trámite, con las mismas filas que la línea de tiempo.
   * `GET /api/v1/tramites/instances/{id}/tracking/pdf`. Manda `X-Tenant-Id` (`tenantHeader`) para que el
   * SuperAdmin descargue el de la compañía dueña; sin él el servidor respondería 404 de alcance.
   */
  downloadTrackingPdf: (
    instanceId: string,
    tenantId?: string,
    fallbackFilename?: string,
  ): Promise<{ blob: Blob; filename: string; mimetype: string }> =>
    downloadPdfBinary(
      `/api/v1/tramites/instances/${instanceId}/tracking/pdf`,
      tenantHeader(tenantId),
      fallbackFilename || `tracking-${instanceId}.pdf`,
    ),

  /**
   * Épica #14781 — PDF de la trazabilidad de identidad de una validación (la misma bitácora que
   * `getBiometricAuditByValidation`). `GET /api/v1/tramites/biometric-validations/{id}/audit/pdf`.
   */
  downloadIdentityAuditPdf: (
    validationId: string,
    tenantId?: string,
  ): Promise<{ blob: Blob; filename: string; mimetype: string }> =>
    downloadPdfBinary(
      `/api/v1/tramites/biometric-validations/${validationId}/audit/pdf`,
      tenantHeader(tenantId),
      `trazabilidad-identidad-${validationId}.pdf`,
    ),

  // GET URL presignada de previsualización inline (ADR-0029). TTL ~10 min.
  // El backend valida tenant + ownership antes de emitir { url, expiresAt }.
  fetchAttachmentPreviewUrl: (
    instanceId: string,
    attachmentId: string,
    tenantId?: string,
  ) =>
    request<{ url: string; expiresAt: string; filename?: string | null; visorUrl?: string | null }>(
      `/api/v1/tramites/instances/${instanceId}/attachments/${attachmentId}/preview-url`,
      { headers: tenantHeader(tenantId) },
    ),

  // HU #15255 — versiones anteriores, solo Super Admin (otro rol: 404). Más reciente primero.
  getDocumentoVersiones: async (
    instanceId: string,
    tenantId?: string,
  ): Promise<DocumentoVersionAnterior[]> => {
    const res = await request<{ versiones: DocumentoVersionAnterior[] }>(
      `/api/v1/admin/tramites/${instanceId}/documentos/versiones`,
      { headers: tenantHeader(tenantId) },
    );
    return res?.versiones ?? [];
  },

  fetchDocumentoVersionPreviewUrl: (instanceId: string, versionId: string, tenantId?: string) =>
    request<{ url: string; expiresAt: string; filename?: string | null }>(
      `/api/v1/admin/tramites/${instanceId}/documentos/versiones/${versionId}/preview-url`,
      { headers: tenantHeader(tenantId) },
    ),

  downloadDocumentoVersion: (
    instanceId: string,
    versionId: string,
    tenantId?: string,
    fallbackFilename?: string,
  ): Promise<{ blob: Blob; filename: string; mimetype: string }> =>
    downloadBinary(
      `/api/v1/admin/tramites/${instanceId}/documentos/versiones/${versionId}/download`,
      tenantHeader(tenantId),
      fallbackFilename || versionId,
    ),

  // DELETE adjunto -> 204. HU #15250: el Super Admin envía el motivo en el cuerpo (sin él, 409
  // `motivo_requerido`); los demás roles no mandan cuerpo.
  deleteAttachment: (
    instanceId: string,
    attachmentId: string,
    tenantId?: string,
    motivo?: string,
  ) =>
    request<void>(
      `/api/v1/tramites/instances/${instanceId}/attachments/${attachmentId}`,
      {
        method: 'DELETE',
        headers: tenantHeader(tenantId),
        ...(motivo ? { body: JSON.stringify({ motivo }) } : {}),
      },
    ),

  // ── Wizard server-driven (Slice 4b) ─────────────────────────────
  // El backend decide modalidad, pasos, status, razones y blockers.
  getWizardState: (instanceId: string, tenantId?: string) =>
    request<WizardState>(
      `/api/v1/tramites/instances/${instanceId}/wizard`,
      { headers: tenantHeader(tenantId) },
    ),

  // ── Preflight (semáforo legal) — Slice 4b/5 ─────────────────────
  // POST corre la consulta; GET trae el último snapshot. Ambos mapean
  // al shape PreflightSnapshot que consume el PreflightPanel.
  runPreflight: async (
    instanceId: string,
    tenantId?: string,
  ): Promise<PreflightSnapshot> => {
    const dto = await request<PreflightSnapshotDto>(
      `/api/v1/tramites/instances/${instanceId}/preflight`,
      { method: 'POST', headers: tenantHeader(tenantId) },
    );
    return mapPreflight(dto);
  },

  // Paridad FLIT 1 — el SuperAdmin fuerza la matrícula de un vehículo que ya figura matriculado.
  // 403 FORZAR_MATRICULA_SOLO_SUPERADMIN, 422 FORZAR_MATRICULA_NO_APLICA, 409 not_draft /
  // DUPLICATE_ACTIVE_PROCEDURE. Tras el 200 el semáforo queda amarillo con el check `matricula_forzada`.
  forzarMatricula: async (
    instanceId: string,
    tenantId?: string,
  ): Promise<ForzarMatriculaResult & { preflight: PreflightSnapshot | null }> => {
    const dto = await request<{
      id: string;
      forzada: boolean;
      preflight?: PreflightSnapshotDto | null;
    }>(`/api/v1/tramites/instances/${instanceId}/forzar-matricula`, {
      method: 'POST',
      headers: tenantHeader(tenantId),
    });
    return {
      id: dto.id,
      forzada: dto.forzada === true,
      preflight: dto.preflight ? mapPreflight(dto.preflight) : null,
    };
  },

  // CF-02 (HU #10879 AC3 / #10883 AC3) — consulta del vehículo del PASO 1 SIN crear el trámite.
  // Devuelve el mismo semáforo que el preflight de una instancia (y los mismos bloqueos 409/422),
  // más el token con el que la creación posterior reusa esta consulta.
  runPreflightPreview: async (
    input: ConsultaVehiculoInput,
    tenantId?: string,
  ): Promise<PreflightPreviewResult> => {
    const dto = await request<PreflightPreviewDto>('/api/v1/tramites/preflight-preview', {
      method: 'POST',
      headers: tenantHeader(tenantId),
      body: JSON.stringify({
        tenantId: tenantId ?? jwtTenantId() ?? DEV_TENANT_ID,
        modalidad: input.modalidad,
        procedureTypeCode: input.procedureTypeCode ?? null,
        vin: input.vin ?? null,
        plate: input.plate ?? null,
        ownerDocumentType: input.ownerDocumentType ?? null,
        ownerDocumentNumber: input.ownerDocumentNumber ?? null,
        // `||`, no `??`: mientras no se elige, el organismo viaja como cadena vacía (se elige DESPUÉS
        // de consultar). El backend lo lee como `Guid?` y un `""` lo rechaza el binder con un 400 sin
        // cuerpo, antes de que el handler pueda explicar nada. Sin elegir es null, no "".
        transitOfficeId: input.transitOfficeId || null,
        // Solo viaja cuando el SuperAdmin lo confirmó: así el cuerpo normal no cambia.
        ...(input.forzarMatricula ? { forzarMatricula: true } : {}),
        // Consulta guardada del 422 «ya matriculado»: el backend la reusa sin ir al RUNT.
        ...(input.previewToken ? { previewToken: input.previewToken } : {}),
      }),
    });
    return {
      previewToken: dto.previewToken,
      preflight: mapPreflight(dto),
      vehicleFields: (dto.vehicleFields ?? []).map((f) => ({
        formFieldId: '',
        fieldKey: f.fieldKey,
        valueText: f.valueText ?? null,
        valueJson: f.valueJson ?? null,
        source: 'consultation',
      })),
      route: dto.route === 'corta' || dto.route === 'larga' ? dto.route : null,
      transitOffice: dto.transitOffice
        ? {
            id: dto.transitOffice.id,
            code: dto.transitOffice.code,
            name: dto.transitOffice.name,
            cityName: dto.transitOffice.cityName ?? null,
          }
        : null,
      // HU9 — solo los cuatro grupos válidos; cualquier otro valor (o ausente) queda null.
      grupoPlaca: resolverGrupoPlaca(dto.grupoPlaca, null),
    };
  },

  // CF-02 (HU #10879 AC5 / #10883 AC4) — crea el trámite AL AVANZAR al paso 2, ya con el vehículo
  // consultado: es el único punto del flujo que da de alta el registro. `previewToken` evita repetir
  // la consulta al proveedor externo; si expiró, el backend consulta de nuevo (no falla).
  createInstanceFromConsulta: async (
    input: ConsultaVehiculoInput & {
      /**
       * ADR-0050 — `code` del tipo elegido en el catálogo. Manda sobre `modalidad`, que queda como
       * familia para el bloqueo por compañía. Sin él no hay forma de crear un trámite de OTROS: por
       * modalidad todos caían en matrícula inicial.
       */
      procedureTypeCode?: string | null;
      previewToken?: string | null;
      /** Tipo de servicio elegido en el paso 1 (solo matrícula inicial, sección 18 del FUR). */
      tipoServicioCode?: string | null;
      /** NIT/razón social de la empresa vinculadora, solo cuando `tipoServicioCode` es PUBLICO. */
      empresaVinculadoraNit?: string | null;
      empresaVinculadoraRazonSocial?: string | null;
    },
    tenantId?: string,
  ): Promise<CreateFromConsultaResult> => {
    const payload = decodeJwtPayload(getToken());
    const dto = await request<{
      instance: ProcedureInstanceSummary;
      preflight: PreflightSnapshotDto | null;
    }>('/api/v1/tramites/instances/from-consulta', {
      method: 'POST',
      headers: tenantHeader(tenantId),
      body: JSON.stringify({
        tenantId: tenantId ?? payload?.tenant_id ?? DEV_TENANT_ID,
        createdByUserId: payload?.sub ?? DEV_USER_ID,
        modalidad: input.modalidad,
        procedureTypeCode: input.procedureTypeCode ?? null,
        vin: input.vin ?? null,
        plate: input.plate ?? null,
        ownerDocumentType: input.ownerDocumentType ?? null,
        ownerDocumentNumber: input.ownerDocumentNumber ?? null,
        previewToken: input.previewToken ?? null,
        // HU #11199 — la secretaría elegida en el paso 1 viaja a la creación: es lo que la vuelve
        // permanente y lo que hace que el paso del FUR ya no tenga que preguntarla.
        transitOfficeId: input.transitOfficeId ?? null,
        // Tipo de servicio (paso 1, matrícula inicial): igual patrón que transitOfficeId — se elige
        // antes de que el trámite exista y viaja explícito a la creación.
        tipoServicioCode: input.tipoServicioCode ?? null,
        empresaVinculadoraNit: input.empresaVinculadoraNit ?? null,
        empresaVinculadoraRazonSocial: input.empresaVinculadoraRazonSocial ?? null,
        ...(input.forzarMatricula ? { forzarMatricula: true } : {}),
      }),
    });
    return {
      instance: dto.instance,
      preflight: dto.preflight ? mapPreflight(dto.preflight) : null,
    };
  },

  // CF-02 (HU #10883, AC3) — esqueleto de pasos para pintar el wizard en el paso 1 mientras el
  // trámite aún no existe. Mismos pasos/etiquetas que el wizard real, con el resto bloqueado.
  getWizardPreview: (procedureTypeCode: string) =>
    request<WizardState>(
      `/api/v1/tramites/wizard-preview?procedureTypeCode=${encodeURIComponent(procedureTypeCode)}`,
    ),

  /** Guía informativa de documentos (paso 1, sin instancia). */
  /**
   * ADR-0050 — el checklist informativo se pide por `code` del tipo. Antes se pedía por modalidad,
   * así que cualquier trámite de la familia OTROS recibía los documentos de un traspaso.
   */
  fetchDocumentRequirementsPreview: async (
    procedureTypeCode: string,
    transitOfficeId?: string,
  ): Promise<DocumentoInformativoPreviewItem[]> => {
    const qs = new URLSearchParams({ procedureTypeCode });
    if (transitOfficeId) qs.set('transitOfficeId', transitOfficeId);
    const res = await request<{ items?: DocumentoInformativoPreviewItem[] }>(
      `/api/v1/tramites/document-requirements/preview?${qs.toString()}`,
    );
    return res?.items ?? [];
  },

  // HU #10879/#10883 — autosave del avance del wizard: persiste la `key` del paso donde quedó el
  // operador para retomar ahí al reabrir el borrador (AC2). PATCH /instances/{id}/current-step; el
  // backend valida internamente que el trámite esté en borrador y que la consulta del vehículo ya
  // esté completa (409 en otro caso) — el caller (AC1) trata cualquier fallo como no bloqueante
  // (autosave silencioso, no debe interrumpir la navegación del wizard).
  setCurrentStep: (instanceId: string, step: string, tenantId?: string) =>
    request<{ id: string; currentStep: string | null }>(
      `/api/v1/tramites/instances/${instanceId}/current-step`,
      {
        method: 'PATCH',
        headers: tenantHeader(tenantId),
        body: JSON.stringify({ step }),
      },
    ),

  getPreflight: async (
    instanceId: string,
    tenantId?: string,
  ): Promise<PreflightSnapshot | null> => {
    // DS-4B-3: el 404 significa "sin snapshot todavía" → null explícito.
    // Cualquier otro error (5xx, red) se propaga para no enmascarar fallos.
    let dto: PreflightSnapshotDto | undefined;
    try {
      dto = await request<PreflightSnapshotDto>(
        `/api/v1/tramites/instances/${instanceId}/preflight`,
        { headers: tenantHeader(tenantId) },
      );
    } catch (err) {
      if (err instanceof Error && err.message.startsWith('404')) {
        return null;
      }
      throw err;
    }
    return dto ? mapPreflight(dto) : null;
  },

  // ── RNMC (FEATURE 05) — consulta desacoplada del pre-vuelo ──────
  // POST corre la consulta RNMC por cada actor natural (con su fecha de expedición) y persiste;
  // GET trae el último resultado. Ambos devuelven la lista de checks (rnmc_{rol}_medidas_correctivas).
  runRnmc: async (instanceId: string, tenantId?: string): Promise<PreflightSnapshot['checks']> => {
    const dtos = await request<PreflightSnapshotDto['checks']>(
      `/api/v1/tramites/instances/${instanceId}/rnmc`,
      { method: 'POST', headers: tenantHeader(tenantId) },
    );
    return mapChecks(dtos ?? []);
  },

  getRnmc: async (instanceId: string, tenantId?: string): Promise<PreflightSnapshot['checks']> => {
    const dtos = await request<PreflightSnapshotDto['checks']>(
      `/api/v1/tramites/instances/${instanceId}/rnmc`,
      { headers: tenantHeader(tenantId) },
    );
    return mapChecks(dtos ?? []);
  },

  // ── Datos comerciales (traspaso) — GET/PUT /commercial ──────────
  getCommercial: (instanceId: string, tenantId?: string) =>
    request<CommercialData>(
      `/api/v1/tramites/instances/${instanceId}/commercial`,
      { headers: tenantHeader(tenantId) },
    ),

  putCommercial: (
    instanceId: string,
    data: CommercialData,
    tenantId?: string,
  ) =>
    request<CommercialData>(
      `/api/v1/tramites/instances/${instanceId}/commercial`,
      {
        method: 'PUT',
        headers: tenantHeader(tenantId),
        body: JSON.stringify(data),
      },
    ),

  // ── Avalúo comercial (Feature #10707) — GET /commercial/suggested-value ──
  getSuggestedCommercialValue: (instanceId: string, tenantId?: string) =>
    request<SuggestedCommercialValue>(
      `/api/v1/tramites/instances/${instanceId}/commercial/suggested-value`,
      { headers: tenantHeader(tenantId) },
    ),

  // ── Prenda / gravamen (IT-3, Feature #10585; captura dual ADR-0055/HU #12129) ───
  // GET devuelve un ARRAY de 0-2 decisiones vigentes (una por familia constitución/levantamiento) —
  // cambio de contrato de lectura cerrado en HU-FE-1 (#12130), ver `PrendaData` en procedure-runtime.
  getPrenda: (instanceId: string, tenantId?: string) =>
    request<PrendaData[]>(
      `/api/v1/tramites/instances/${instanceId}/prenda`,
      { headers: tenantHeader(tenantId) },
    ),

  // PUT NO cambió de forma: sigue recibiendo UNA decisión por request. El patrón para declarar la
  // acción complementaria (ADR-0055) es llamar este mismo PUT dos veces, una por acción — el
  // backend re-scopea el versionado por familia automáticamente.
  putPrenda: (instanceId: string, data: PrendaInput, tenantId?: string) =>
    request<PrendaData>(
      `/api/v1/tramites/instances/${instanceId}/prenda`,
      {
        method: 'PUT',
        headers: tenantHeader(tenantId),
        body: JSON.stringify(data),
      },
    ),

  // ── Biométrica (Slice 6) — lado gestor autenticado ──────────────
  // POST iniciar una validación biométrica de una parte. Devuelve el token
  // CRUDO + magicLinkPath (solo aquí) para construir el enlace del participante.
  iniciarBiometric: (
    instanceId: string,
    input: IniciarBiometriaInput,
    tenantId?: string,
  ) =>
    request<IniciarBiometriaResult>(
      `/api/v1/tramites/instances/${instanceId}/biometric`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
        body: JSON.stringify(input),
      },
    ),

  // POST simular la validación biométrica de una parte (mock de esta iteración:
  // la biométrica real es una iteración futura). Devuelve la validación aprobada
  // (estado 'aprobado', score 95). Mismo DTO que listBiometric.
  // ADR-0053 (Múltiple Propietario) — `documento` es opcional/aditivo: identifica a CUÁL de los
  // 1..4 actores del rol se refiere la simulación (el backend ya lo resuelve así, ver
  // SimularBiometriaRequest). Sin él (o con 1 solo actor en el rol), se comporta igual que siempre.
  simulateBiometric: (
    instanceId: string,
    input: { parte: BiometricParte; documento?: string },
    tenantId?: string,
  ) =>
    request<BiometricValidation>(
      `/api/v1/tramites/instances/${instanceId}/biometric/simulate`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
        body: JSON.stringify(input),
      },
    ),

  // HU #10350 — asegura la identidad de una parte al guardarla: el backend reutiliza una validación
  // vigente (≤30 días) de la persona o responde 'requiere_validacion' para que el front la dispare.
  ensureIdentity: (
    instanceId: string,
    parte: BiometricParte,
    tenantId?: string,
  ) =>
    request<EnsureIdentityResult>(
      `/api/v1/tramites/instances/${instanceId}/identity/ensure`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
        body: JSON.stringify({ parte }),
      },
    ),

  // GET lista/estado de las validaciones de la instancia. Desempaqueta a arreglo.
  listBiometric: async (
    instanceId: string,
    tenantId?: string,
  ): Promise<BiometricValidation[]> => {
    const res = await request<BiometricValidationsResponse>(
      `/api/v1/tramites/instances/${instanceId}/biometric`,
      { headers: tenantHeader(tenantId) },
    );
    return res?.validations ?? [];
  },

  /**
   * HU #11014 — igual que `listBiometric` pero conservando la cobertura por firma del baúl, que el
   * expediente necesita para rotular «firmado desde el baúl» en vez de hablar de un certificado de
   * validación de identidad que no existe.
   */
  listBiometricExpediente: async (
    instanceId: string,
    tenantId?: string,
  ): Promise<{
    validations: BiometricValidation[];
    firmaBaulPartes: string[];
    /** ADR-0053 (Múltiple Propietario) — cobertura del baúl por actor (documento del RL + ordinal). */
    firmaBaulActores: FirmaBaulActorCoberturaDto[];
    identidadVencidaActores?: BiometricValidationsResponse['identidadVencidaActores'];
  }> => {
    const res = await request<BiometricValidationsResponse>(
      `/api/v1/tramites/instances/${instanceId}/biometric`,
      { headers: tenantHeader(tenantId) },
    );
    return {
      validations: res?.validations ?? [],
      identidadVencidaActores: res?.identidadVencidaActores ?? null,
      firmaBaulPartes: res?.firmaBaulPartes ?? [],
      firmaBaulActores: res?.firmaBaulActores ?? [],
    };
  },

  // HU #10234 — vista transversal del submódulo "Validaciones de Identidad": TODAS las validaciones
  // del tenant + KPIs. No es por-instancia. Devuelve { validations, stats }; default seguro si vacío.
  // HU #10348 — filtros opcionales: se serializan como query params; los vacíos/undefined no se envían
  // (el backend HU #10347 combina con AND y devuelve filas + KPIs del subconjunto filtrado).
  listTenantBiometricValidations: async (
    filters: TenantBiometricValidationFilters = {},
    tenantId?: string,
  ): Promise<TenantBiometricValidationsResponse> => {
    const params = new URLSearchParams();
    const add = (key: string, value: string | number | undefined) => {
      if (value === undefined) return;
      const s = typeof value === 'number' ? String(value) : value.trim();
      if (s !== '') params.set(key, s);
    };
    add('referenceNumber', filters.referenceNumber);
    add('modalidad', filters.modalidad);
    add('name', filters.name);
    add('partyRole', filters.partyRole);
    add('documentType', filters.documentType);
    add('documentNumber', filters.documentNumber);
    add('status', filters.status);
    add('provider', filters.provider);
    add('scoreMin', filters.scoreMin);
    add('scoreMax', filters.scoreMax);
    add('createdFrom', filters.createdFrom);
    add('createdTo', filters.createdTo);
    add('rejectionReason', filters.rejectionReason);
    add('vigenciaEstado', filters.vigenciaEstado);
    add('expiraDesde', filters.expiraDesde);
    add('expiraHasta', filters.expiraHasta);
    add('venceEnDias', filters.venceEnDias);
    add('page', filters.page);
    add('pageSize', filters.pageSize);
    // CF-02 (Feature #11004, HU #11006) — boolean explícito: no reutiliza `add()` (string|number) para
    // no perder `false` (que sí debe viajar como filtro "solo ligadas a trámite").
    if (filters.standalone !== undefined) {
      params.set('standalone', String(filters.standalone));
    }

    const query = params.toString();
    const res = await request<TenantBiometricValidationsResponse>(
      `/api/v1/tramites/biometric-validations${query ? `?${query}` : ''}`,
      { headers: tenantHeader(tenantId) },
    );
    return (
      res ?? {
        validations: [],
        stats: { total: 0, aprobadas: 0, enProceso: 0, rechazadas: 0, expiradas: 0 },
        page: 1,
        pageSize: 20,
        total: 0,
      }
    );
  },

  // HU #12708/#12709 — Validación de Identidad de la RED (cabeza de grupo, solo lectura). Rutas
  // `network/**`: el alcance lo resuelve el servidor desde el JWT, así que NO se envía `X-Tenant-Id`.
  // Sin `childTenantId` = toda la red; con él, solo esa compañía (fuera de la red ⇒ 403). Las filas de
  // una hija llegan con el correo enmascarado y sin enlace de captura; las de la cabeza, completas.
  listNetworkIdentityPersons: async (
    filters: TenantBiometricPersonFilters = {},
    childTenantId?: string,
  ): Promise<TenantBiometricPersonsResponse> => {
    const params = biometricPersonParams(filters);
    if (childTenantId) params.set('childTenantId', childTenantId);
    const query = params.toString();
    const res = await request<TenantBiometricPersonsResponse>(
      `/api/v1/tramites/network/identity-validations/by-person${query ? `?${query}` : ''}`,
      { headers: authOnlyHeader() },
    );
    return (
      res ?? {
        persons: [],
        stats: { total: 0, aprobadas: 0, enProceso: 0, rechazadas: 0, expiradas: 0 },
        page: 1,
        pageSize: 20,
        total: 0,
      }
    );
  },

  // HU #12708 — historial de una persona de UNA compañía de la red (la cédula puede estar en dos hijas).
  listNetworkPersonIdentityValidations: async (
    childTenantId: string,
    documentType: string,
    documentNumber: string,
    opts: { page?: number; pageSize?: number; mandatario?: boolean } = {},
  ): Promise<PersonBiometricValidationsResponse> => {
    const params = new URLSearchParams();
    params.set('childTenantId', childTenantId);
    params.set('documentType', documentType);
    params.set('documentNumber', documentNumber);
    if (opts.page != null) params.set('page', String(opts.page));
    if (opts.pageSize != null) params.set('pageSize', String(opts.pageSize));
    if (opts.mandatario) params.set('mandatario', 'true');
    const res = await request<PersonBiometricValidationsResponse>(
      `/api/v1/tramites/network/identity-validations/by-person/detail?${params.toString()}`,
      { headers: authOnlyHeader() },
    );
    return (
      res ?? {
        documentType,
        documentNumber,
        name: null,
        validations: [],
        page: 1,
        pageSize: 20,
        total: 0,
        allTerminal: true,
      }
    );
  },

  // HU #12708 — bitácora de una validación de la red (fuera del alcance ⇒ 404, como un id inexistente).
  getNetworkIdentityAudit: (validationId: string): Promise<IdentityAuditResponse> =>
    request<IdentityAuditResponse>(
      `/api/v1/tramites/network/identity-validations/${validationId}/audit`,
      { headers: authOnlyHeader() },
    ),

  // HU #11270/#11271 — vista agrupada por persona (ADR-0040). Endpoint propio; no altera el listado plano.
  listTenantBiometricPersons: async (
    filters: TenantBiometricPersonFilters = {},
    tenantId?: string,
  ): Promise<TenantBiometricPersonsResponse> => {
    const query = biometricPersonParams(filters).toString();
    const res = await request<TenantBiometricPersonsResponse>(
      `/api/v1/tramites/biometric-validations/by-person${query ? `?${query}` : ''}`,
      { headers: tenantHeader(tenantId) },
    );
    return (
      res ?? {
        persons: [],
        stats: { total: 0, aprobadas: 0, enProceso: 0, rechazadas: 0, expiradas: 0 },
        page: 1,
        pageSize: 20,
        total: 0,
      }
    );
  },

  /** Bug #15224 — cuántas personas tienen una validación por atender (lo que enciende la campana). */
  contarValidacionesPorAtender: async (tenantId?: string): Promise<number> => {
    const params = new URLSearchParams({
      status: 'rechazado,error_envio,pendiente_revision_manual',
      page: '1',
      pageSize: '1',
    });
    const res = await request<TenantBiometricPersonsResponse>(
      `/api/v1/tramites/biometric-validations/by-person?${params.toString()}`,
      { headers: tenantHeader(tenantId) },
    );
    return res?.total ?? 0;
  },

  // HU #11272/#11273 — historial multi-validación de una persona (tope 50).
  listPersonBiometricValidations: async (
    documentType: string,
    documentNumber: string,
    // mandatario: historial de la fila «Mandatario» (validación propia del mandatario, aparte).
    opts: { page?: number; pageSize?: number; mandatario?: boolean } = {},
    tenantId?: string,
  ): Promise<PersonBiometricValidationsResponse> => {
    const params = new URLSearchParams();
    params.set('documentType', documentType);
    params.set('documentNumber', documentNumber);
    if (opts.page != null) params.set('page', String(opts.page));
    if (opts.pageSize != null) params.set('pageSize', String(opts.pageSize));
    if (opts.mandatario) params.set('mandatario', 'true');
    const res = await request<PersonBiometricValidationsResponse>(
      `/api/v1/tramites/biometric-validations/by-person/detail?${params.toString()}`,
      { headers: tenantHeader(tenantId) },
    );
    return (
      res ?? {
        documentType,
        documentNumber,
        name: null,
        validations: [],
        page: 1,
        pageSize: 20,
        total: 0,
        allTerminal: true,
      }
    );
  },

  // HU #10349 (fase 2) — eventos de validación de identidad ATASCADOS (dead-letter): el encadenamiento
  // async (firma/FUR) agotó los reintentos del worker. Para observabilidad + reencolar desde la UI.
  // El tenant se resuelve como el resto del runtime (tenant activo → JWT); NO se hardcodea DEV_TENANT_ID,
  // que mandaba las atascadas de OTRA compañía (el backend ya lo impone desde el token, defensa en fondo).
  listStuckIdentityValidations: async (
    tenantId?: string,
  ): Promise<StuckIdentityValidationsResponse> => {
    const res = await request<StuckIdentityValidationsResponse>(
      '/api/v1/tramites/identity-validation/stuck',
      { headers: tenantHeader(tenantId) },
    );
    return res ?? { stuck: [], total: 0, maxDeliveryAttempts: 5 };
  },

  // POST reencolar ("desatascar") un evento atascado: reinicia sus intentos para que el worker lo retome.
  requeueStuckIdentityValidation: (
    id: string,
    tenantId?: string,
  ): Promise<{ requeued: boolean }> =>
    request<{ requeued: boolean }>(
      `/api/v1/tramites/identity-validation/stuck/${id}/requeue`,
      { method: 'POST', headers: tenantHeader(tenantId) },
    ),

  // POST reencolar TODOS los eventos atascados del tenant de una vez → { requeued: N }.
  requeueAllStuckIdentityValidations: (
    tenantId?: string,
  ): Promise<{ requeued: number }> =>
    request<{ requeued: number }>(
      '/api/v1/tramites/identity-validation/stuck/requeue-all',
      { method: 'POST', headers: tenantHeader(tenantId) },
    ),

  // HU #10868 (Feature #10864, CF-01) — crea una prevalidación de identidad standalone (sin trámite).
  // POST /api/v1/tramites/biometric-validations. El backend encuentra o crea la entidad persona en el
  // tenant por (documentType, documentNumber), luego inicia la validación con el proveedor activo.
  // Contrato-first: el endpoint aún puede no estar mergeado en develop; el cliente está listo para
  // consumirlo en cuanto el backend (HU #10866) lo exponga.
  // 201 = creada; 202 = encolada (fallo transitorio del proveedor); 409 = ya existe prevalidación activa.
  createPrevalidacion: (
    body: IniciarPrevalidacionRequest,
    tenantId?: string,
  ): Promise<IniciarPrevalidacionResult> =>
    request<IniciarPrevalidacionResult>(
      '/api/v1/tramites/biometric-validations',
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
        body: JSON.stringify(body),
      },
    ),

  // HU #10944 (Feature #10864, CF-03, HU backend hermana #10943) — PATCH editar nombre/correo
  // (titular) y nombre/correo del RL de una prevalidación standalone. El documento NUNCA se envía
  // desde aquí (D7, no editable). Un cambio de correo dispara el reenvío automático en la misma
  // transacción (D8) — la respuesta trae `resent` y, si aplica, el nuevo `captureUrl`.
  // 403 no_editable · 404 not_found · 409 identidad_aprobada/referenciada_por_tramite ·
  // 422 documento_no_editable · 429 reenvio_en_cooldown/tope_reenvios · 502/503 proveedor.
  editPrevalidacion: (
    id: string,
    body: EditarPrevalidacionRequest,
    tenantId?: string,
  ): Promise<EditarPrevalidacionResult> =>
    request<EditarPrevalidacionResult>(
      `/api/v1/tramites/biometric-validations/${id}`,
      {
        method: 'PATCH',
        headers: tenantHeader(tenantId),
        body: JSON.stringify(body),
      },
    ),

  // HU #10944 (CF-03, D8) — POST reenvío manual sobre el MISMO registro: nuevo enlace, TTL 24h,
  // intentos/sondeos reiniciados en 0. 200 = envío completado; 202 = encolada (falla transitoria
  // del proveedor, ya consumió cupo del tope D10). Mismos guards/errores que editPrevalidacion.
  resendPrevalidacion: (
    id: string,
    tenantId?: string,
  ): Promise<ReenviarPrevalidacionResult> =>
    request<ReenviarPrevalidacionResult>(
      `/api/v1/tramites/biometric-validations/${id}/resend`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
      },
    ),

  // HU #10875 (AC1/AC2) — alertas/recordatorios de validación de identidad de UN trámite: mismo
  // clasificador del backend (HU #10873) acotado a las partes de esta instancia. Entrega POR PULL (sin
  // campana ni push); alimenta el panel consolidado de identidad del detalle del trámite.
  getInstanceIdentityValidationAlerts: async (
    instanceId: string,
    tenantId?: string,
  ): Promise<IdentityValidationAlertsResponse> => {
    const res = await request<IdentityValidationAlertsResponse>(
      `/api/v1/tramites/instances/${instanceId}/identity-validation/alerts`,
      { headers: tenantHeader(tenantId) },
    );
    return res ?? { alerts: [], total: 0 };
  },

  // GET estado biométrico completo (validaciones + proveedor configurado). El `provider` permite que
  // el botón "Validar identidad" sea provider-aware (kyverum → validación real; mock → simular).
  getBiometricState: async (
    instanceId: string,
    tenantId?: string,
  ): Promise<BiometricValidationsResponse> => {
    const res = await request<BiometricValidationsResponse>(
      `/api/v1/tramites/instances/${instanceId}/biometric`,
      { headers: tenantHeader(tenantId) },
    );
    return res ?? { validations: [], provider: 'mock' };
  },

  // GET descargar el certificado (PDF) de una validación de identidad desde Kyverum (keyed por
  // validationId → sirve para comprador o vendedor). Mismo patrón blob que downloadAttachment. El
  // mensaje de error usa el ProblemDetails del backend (p.ej. "No hay certificado disponible…") para
  // que el consumidor lo muestre tal cual. 404 sin_certificado/not_found; 502/503 proveedor.
  downloadBiometricCertificado: async (
    instanceId: string,
    validationId: string,
    tenantId?: string,
  ): Promise<{ blob: Blob; filename: string; mimetype: string }> => {
    const res = await fetch(
      apiUrl(
        `/api/v1/tramites/instances/${instanceId}/biometric/${validationId}/certificado`,
      ),
      { headers: tenantHeader(tenantId) },
    );
    return leerCertificadoPdf(res, validationId);
  },

  // HU #14303 — GET del certificado/carta por validación, SIN trámite (prevalidación, detalle manual).
  // 503 = carta aún no disponible; 404/403 como el resto. El mensaje es el del ProblemDetails.
  downloadValidationCertificado: async (
    validationId: string,
    tenantId?: string,
  ): Promise<{ blob: Blob; filename: string; mimetype: string }> => {
    const res = await fetch(
      apiUrl(`/api/v1/tramites/biometric-validations/${validationId}/certificado`),
      { headers: tenantHeader(tenantId) },
    );
    return leerCertificadoPdf(res, validationId);
  },

  // POST reconciliar una validación con el proveedor (fallback si el webhook no llegó): consulta el
  // estado real en Kyverum y lo aplica si ya es terminal. Idempotente. Devuelve { status, updated }.
  // El wizard lo usa para desatascar en vivo una validación colgada en `en_proceso`.
  reconcileBiometric: (
    instanceId: string,
    validationId: string,
    tenantId?: string,
  ): Promise<ReconcileIdentityResult> =>
    request<ReconcileIdentityResult>(
      `/api/v1/tramites/instances/${instanceId}/biometric/${validationId}/reconcile`,
      { method: 'POST', headers: tenantHeader(tenantId) },
    ),

  // POST reconciliar con el proveedor por `validationId` (con trámite o prevalidación sin trámite). Lo usa
  // «Actualizar estado» del detalle de persona (módulo Validaciones). Exige `validaciones.manage` en el
  // backend. Errores Problem: 403, 404, 409 (no es Kyverum), 502, 503, 500 → el `detail` va en el mensaje.
  reconcileBiometricValidation: (
    validationId: string,
    tenantId?: string,
  ): Promise<ReconcileIdentityResult> =>
    request<ReconcileIdentityResult>(
      `/api/v1/tramites/biometric-validations/${validationId}/reconcile`,
      { method: 'POST', headers: tenantHeader(tenantId) },
    ),

  // HU #13288 (Épica #13202) — SOLO Super Admin (el backend responde 403 al resto). Cross-tenant: el tenant
  // sale de la fila, no de X-Tenant-Id. Errores: 404, 409 (identidad_aprobada_vigente | tramite_inactivo).
  activateManualIdentity: (validationId: string): Promise<ActivarIdentidadManualResult> =>
    request<ActivarIdentidadManualResult>(
      `/api/v1/tramites/biometric-validations/${validationId}/activate-manual`,
      { method: 'POST' },
    ),

  // HU #13288 — regenera el enlace de captura manual (el anterior deja de funcionar). 409 flujo_manual_no_activo.
  regenerateManualLink: (validationId: string): Promise<RegenerarEnlaceManualResult> =>
    request<RegenerarEnlaceManualResult>(
      `/api/v1/tramites/biometric-validations/${validationId}/regenerate-manual-link`,
      { method: 'POST' },
    ),

  // Bug #15020 — SOLO Super Admin. Consulta a Kyverum la verificación cancelada al activar el flujo manual y,
  // si ya está aprobada, aplica la aprobación. 404; 409 title = sin_verificacion_kyverum | captura_manual_en_revision |
  // aprobada_manual | tramite_inactivo | no_aplica; 502 kyverum_no_disponible.
  syncKyverumValidation: (validationId: string): Promise<SincronizarKyverumResult> =>
    request<SincronizarKyverumResult>(
      `/api/v1/tramites/biometric-validations/${validationId}/sync-kyverum`,
      { method: 'POST' },
    ),

  // HU #14306 (Épica #14271) — SOLO Super Admin. Devuelve el enlace de captura vigente para copiarlo al portapapeles
  // (no se persiste ni se registra). 409 `code`: enlace_vencido | enlace_no_disponible | flujo_manual_no_activo.
  copyManualLink: (validationId: string): Promise<CopiarEnlaceManualResult> =>
    request<CopiarEnlaceManualResult>(
      `/api/v1/tramites/biometric-validations/${validationId}/manual-link/copy`,
      { method: 'POST' },
    ),

  // GET bitácora (solo lectura) del ciclo de una validación: envío, llegada del webhook, si descifró el
  // secreto, firma, resultado y reconciliaciones. Sin PII/secretos. Diagnóstico de soporte desde la UI.
  getBiometricAudit: (
    instanceId: string,
    validationId: string,
    tenantId?: string,
  ): Promise<IdentityAuditResponse> =>
    request<IdentityAuditResponse>(
      `/api/v1/tramites/instances/${instanceId}/biometric/${validationId}/audit`,
      { headers: tenantHeader(tenantId) },
    ),

  // GET la misma bitácora, SIN depender de instancia (CF-07, Feature #11004, HU #11007): sirve tanto
  // a prevalidaciones standalone como a validaciones de trámite. Visible para cualquier rol del módulo
  // (D2 — no restringido a SuperAdmin); el saneo lo sigue haciendo el backend.
  getBiometricAuditByValidation: (
    validationId: string,
    tenantId?: string,
  ): Promise<IdentityAuditResponse> =>
    request<IdentityAuditResponse>(
      `/api/v1/tramites/biometric-validations/${validationId}/audit`,
      { headers: tenantHeader(tenantId) },
    ),

  // GET detalle de UNA validación por id (CF-06, Feature #11004, HU #11008): tenant-scoped, sirve
  // tanto a prevalidaciones standalone como a validaciones de trámite. Mismo DTO que el estado por-
  // instancia (BiometricValidationDto); pensado para poll (patrón KyverumPendingView, 5s).
  getPrevalidacionDetail: (id: string, tenantId?: string): Promise<BiometricValidation> =>
    request<BiometricValidation>(`/api/v1/tramites/biometric-validations/${id}`, {
      headers: tenantHeader(tenantId),
    }),

  // ── Firma electrónica (Slice 7A) — lado gestor autenticado ──────────
  // POST solicitar firma de una parte de la compraventa. Solo traspaso
  // (matrícula → 409 no_aplica). Idempotente por (parte, docTipo).
  solicitarFirma: (
    instanceId: string,
    input: SolicitarFirmaInput,
    tenantId?: string,
  ) =>
    request<Signature>(
      `/api/v1/tramites/instances/${instanceId}/signatures`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
        body: JSON.stringify(input),
      },
    ),

  // GET lista/estado de firmas. Desempaqueta a arreglo.
  listFirmas: async (
    instanceId: string,
    tenantId?: string,
  ): Promise<Signature[]> => {
    const res = await request<SignaturesResponse>(
      `/api/v1/tramites/instances/${instanceId}/signatures`,
      { headers: tenantHeader(tenantId) },
    );
    return res?.signatures ?? [];
  },

  // POST simular firma (mock complete) -> firmada.
  simularFirma: (
    instanceId: string,
    signatureId: string,
    tenantId?: string,
  ) =>
    request<SimularFirmaResult>(
      `/api/v1/tramites/instances/${instanceId}/signatures/${signatureId}/simulate`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
      },
    ),

  // ── FUR / compraventa (Slice 7A) ────────────────────────────────────
  // POST generar FUR (+ compraventa en traspaso). Gated por biométrica:
  // 409 biometria_gate si la requerida no está aprobada. Los documentos
  // generados se listan vía getAttachments (tipos fur/compraventa).
  generarFur: (instanceId: string, tenantId?: string) =>
    request<GenerarFurResult>(
      `/api/v1/tramites/instances/${instanceId}/fur`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
      },
    ),

  // GET formato de FUR que aplica según la clasificación del vehículo (HU #10924). Backend = fuente de
  // verdad; la UI solo lo muestra.
  getFurTemplateFormat: (instanceId: string, tenantId?: string) =>
    request<FurTemplateFormatResult>(
      `/api/v1/tramites/instances/${instanceId}/fur/template-format`,
      { headers: tenantHeader(tenantId) },
    ),

  // POST generar expediente consolidado (matrícula inicial). Fusiona FUR + adjuntos.
  // 409 fur_requerido | documentos_incompletos | modalidad_no_soportada.
  // Feature #11066 — `force=true` invalida caché y regenera desde cero (sin duplicar).
  // Bug #14631 — `signal` opcional: permite al llamador poner un tope de espera (AbortController).
  generarConsolidado: (
    instanceId: string,
    tenantId?: string,
    force = false,
    signal?: AbortSignal,
  ) =>
    request<GenerarConsolidadoResult>(
      `/api/v1/tramites/instances/${instanceId}/consolidado${force ? '?force=true' : ''}`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
        ...(signal ? { signal } : {}),
      },
    ),

  /**
   * HU #12785/#12786 — ruta ÚNICA de obtención del consolidado para el gestor y el SuperAdmin:
   * `GET /api/v1/tramites/instances/{id}/consolidado/entrega`. Reconstruye SOLO si la bandera de
   * vigencia está abajo (`modo: "regenerado"`); si está arriba devuelve el adjunto cacheado
   * (`modo: "vigente"`) y en estado final el definitivo (`definitivoPorEstadoFinal: true`). Devuelve
   * metadatos: el PDF se baja por `downloadAttachment` / `fetchAttachmentPreviewUrl` con
   * `document.attachmentId`. Los parámetros omitidos no viajan (default del backend).
   */
  entregarConsolidado: (
    instanceId: string,
    params: ConsolidadoEntregaParams = {},
    tenantId?: string,
  ) => {
    const qs = new URLSearchParams();
    if (params.tipo) qs.set('tipo', params.tipo);
    if (params.force) qs.set('force', 'true');
    if (params.soloLectura) qs.set('soloLectura', 'true');
    const query = qs.toString();
    return request<ConsolidadoEntregaResult>(
      `/api/v1/tramites/instances/${instanceId}/consolidado/entrega${query ? `?${query}` : ''}`,
      { headers: tenantHeader(tenantId) },
    );
  },

  // POST generar impronta (Kyverum RUNT) con los datos del trámite y adjuntarla. Idempotente por
  // NO-regeneración: 409 impronta_ya_existe si ya hay un adjunto tipo 'impronta' (manual o generado).
  // Otros errores: organismo_requerido | identificador_vehiculo_requerido |
  // documento_propietario_requerido | operador_no_resuelto | provider_validation |
  // provider_unauthorized | provider_unavailable.
  generarImpronta: (instanceId: string, tenantId?: string) =>
    request<GenerarImprontaAttachmentResult>(
      `/api/v1/tramites/instances/${instanceId}/attachments/generate-impronta`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
      },
    ),

  // PATCH diferir la impronta al paso FUR: marca el ítem de checklist como "se generará
  // automáticamente" (sin adjuntar) para poder continuar el paso 2 aunque sea obligatoria. `false`
  // revierte la marca. NO permite radicar sin la impronta real (SubmitGate la sigue exigiendo).
  setImprontaDiferida: (instanceId: string, diferida: boolean, tenantId?: string) =>
    request<void>(
      `/api/v1/tramites/instances/${instanceId}/checklist/impronta-diferida`,
      {
        method: 'PATCH',
        headers: tenantHeader(tenantId),
        body: JSON.stringify({ diferida }),
      },
    ),

  // ── Participantes del portal (Slice 7B) — lado gestor autenticado ───
  // POST invitar participante. Devuelve el token CRUDO + magicLinkPath
  // (/portal/{token}) solo aquí (en BD se persiste solo el hash).
  invitarParticipante: (
    instanceId: string,
    input: InvitarParticipanteInput,
    tenantId?: string,
  ) =>
    request<InvitarParticipanteResult>(
      `/api/v1/tramites/instances/${instanceId}/participants`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
        body: JSON.stringify(input),
      },
    ),

  // GET lista de participantes. Desempaqueta a arreglo.
  listParticipantes: async (
    instanceId: string,
    tenantId?: string,
  ): Promise<Participant[]> => {
    const res = await request<ParticipantsResponse>(
      `/api/v1/tramites/instances/${instanceId}/participants`,
      { headers: tenantHeader(tenantId) },
    );
    return res?.participants ?? [];
  },

  // POST reinvitar (rota token + reinicia expiración). 429 reminder_cooldown.
  reinvitarParticipante: (
    instanceId: string,
    participantId: string,
    tenantId?: string,
  ) =>
    request<InvitarParticipanteResult>(
      `/api/v1/tramites/instances/${instanceId}/participants/${participantId}/reinvite`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
      },
    ),

  // HU-2 (N03, RF05) — historial de transiciones de estado, paginado, más reciente primero.
  getStatusHistory: (
    instanceId: string,
    page = 1,
    pageSize = 20,
    tenantId?: string,
  ) =>
    request<StatusHistoryPage>(
      `/api/v1/tramites/instances/${instanceId}/status-history?page=${page}&pageSize=${pageSize}`,
      { headers: tenantHeader(tenantId) },
    ),

  /** HU #11470 — despachos de correo al cambio de estado (correo enmascarado). */
  getNotificationDispatches: (instanceId: string, tenantId?: string) =>
    request<NotificationDispatchesResponse>(
      `/api/v1/tramites/instances/${instanceId}/notification-dispatches`,
      { headers: tenantHeader(tenantId) },
    ),

  // ── N 03 — transición de estado de negocio ──────────────────────
  // POST /instances/{id}/transition. Errores: ProblemDetails con title = CÓDIGO
  // (transicion_no_permitida, estado_final, identidad_no_aprobada, documentos_incompletos,
  // motivo_requerido, conflicto_concurrencia 409, estado_desconocido) y detail = mensaje;
  // aquí se mapea el código a copy UX (fallback: el detail del backend).
  transitionInstance: async (
    instanceId: string,
    toStatus: string,
    reason?: string,
    tenantId?: string,
  ): Promise<InstanceSummary> => {
    const token = getToken();
    const res = await fetch(
      apiUrl(`/api/v1/tramites/instances/${instanceId}/transition`),
      {
        method: 'POST',
        headers: {
          ...JSON_HEADERS,
          ...(token ? { Authorization: `Bearer ${token}` } : {}),
          ...tenantHeader(tenantId),
        },
        body: JSON.stringify({ toStatus, reason: reason ?? null }),
      },
    );
    if (!res.ok) {
      const body = await res.text().catch(() => '');
      // Cuerpo no-JSON (gateway) → parseProblem da null y cae al mensaje genérico.
      const problem = parseProblem(body);
      const code = typeof problem?.title === 'string' ? problem.title : undefined;
      const detail = typeof problem?.detail === 'string' ? problem.detail : undefined;
      // Bug #13194 (P4) — `firma_pendiente`: el detail nombra las partes; el helper arma el copy.
      // Se lanza TramitesApiError (subclase de Error) para que el caller pueda leer el código.
      const message = esFirmaPendiente(problem)
        ? mensajeFirmaPendiente(problem)
        : ((code && TRANSITION_ERROR_COPY[code]) ?? detail ?? problemMessage(res, body));
      throw new TramitesApiError(res.status, message, problem);
    }
    return (await res.json()) as InstanceSummary;
  },

  /** Activa subsanación sobre rechazado (flag; no cambia status). */
  startSubsanacion: (instanceId: string, tenantId?: string) =>
    request<InstanceSummary>(
      `/api/v1/tramites/instances/${instanceId}/subsanar`,
      { method: 'POST', headers: tenantHeader(tenantId) },
    ),

  /** Cancela subsanación (apaga el flag; el trámite sigue en rechazado). */
  cancelSubsanacion: (instanceId: string, tenantId?: string) =>
    request<InstanceSummary>(
      `/api/v1/tramites/instances/${instanceId}/cancelar-subsanacion`,
      { method: 'POST', headers: tenantHeader(tenantId) },
    ),

  /**
   * HU #12574 (Feature #12565) — envía la solicitud de revocatoria del Paso 2 del modal: motivo +
   * documento de soporte (PDF) + los 2 checks de confirmación (AC1/AC2). Multipart (campo `file`):
   * NO usa `request()` (fija Content-Type: application/json) — mismo patrón que
   * `adminCargarConsolidado`/`analyzeDocument` de este archivo. Los checks viajan como texto
   * "true"/"false" (mismo binding `[FromForm] bool` que exige el backend, ver
   * RevocationRequestEndpoints.ParseBool).
   *
   * Errores llegan como `TramitesApiError` con `.status`/`.problem.title` — el código de negocio
   * viaja en `title`: 404 not_found | 409 tramite_no_aprobado | 409 solicitud_activa_existente |
   * 422 motivo_requerido | confirmacion_exactitud_requerida | confirmacion_consecuencias_requerida |
   * documento_requerido | documento_formato_invalido | documento_muy_grande | ventana_vencida |
   * origen_no_soportado.
   */
  requestRevocation: async (
    instanceId: string,
    input: RequestRevocationInput,
    tenantId?: string,
  ): Promise<RequestRevocationResult> => {
    const form = new FormData();
    form.append('reason', input.reason);
    form.append('confirmAccuracy', input.confirmAccuracy ? 'true' : 'false');
    form.append('confirmConsequences', input.confirmConsequences ? 'true' : 'false');
    form.append('file', input.file);
    const res = await fetch(
      apiUrl(`/api/v1/tramites/instances/${instanceId}/revocation-requests`),
      { method: 'POST', headers: tenantHeader(tenantId), body: form },
    );
    if (!res.ok) {
      const body = await res.text().catch(() => '');
      throw new TramitesApiError(res.status, problemMessage(res, body), parseProblem(body));
    }
    return (await res.json()) as RequestRevocationResult;
  },

  // ── Admin · Trámites · Gestión avanzada (Feature #12155, HU #12163) ──────────────────
  // Los 6 endpoints administrativos de HU #12158-#12162, todos gateados por permiso en el
  // BACKEND (SuperAdmin bypassa). El frontend no repite esa validación aquí: solo condiciona la
  // VISIBILIDAD del ítem de menú con el claim `permissions` del JWT (ver
  // lib/tramites/admin-tramite-permissions.ts + hooks/usePermissions) — si una llamada se cuela sin
  // el slug, el backend sigue respondiendo 403.

  /**
   * HU #12158 — descarta el consolidado vigente (aunque lo haya cargado un admin) y lo regenera.
   * Bug #15315 — si el del organismo también se cargó a mano, lo rearma; `avisos` dice si no se pudo.
   * Descartar un PDF cargado a mano exige `descartarManual`; sin él responde 409 (ver
   * `esConsolidadoManualSinConfirmar`) y no lo descarta.
   */
  adminLimpiarConsolidado: (instanceId: string, tenantId?: string, descartarManual = false) =>
    request<AdminLimpiarConsolidadoResult>(
      `/api/v1/admin/tramites/${instanceId}/consolidado/limpiar${descartarManual ? '?descartarManual=true' : ''}`,
      { method: 'POST', headers: tenantHeader(tenantId) },
    ),

  /**
   * HU #14547 — regenera SOLO el mandato (firmante recalculado con la configuración vigente de
   * Mandatos) y vuelve a armar el consolidado del gestor y el maestro del OT. Rol SuperAdmin estricto
   * en el backend (403 para el resto); 409 en aprobado/anulado/revocado o migrado de solo lectura.
   */
  regenerarMandatoYConsolidado: (instanceId: string, tenantId?: string) =>
    request<RegenerarMandatoYConsolidadoResult>(
      `/api/v1/admin/tramites/${instanceId}/mandato/regenerar`,
      { method: 'POST', headers: tenantHeader(tenantId) },
    ),

  /**
   * HU #12158 — registra un PDF externo como el consolidado del trámite (Source="user"), para el gestor
   * y para el organismo (Bug #15315); `avisos` llega si el del organismo ya se radicó. Multipart
   * (campo `file`): NO usa `request()` (fija Content-Type: application/json) — mismo patrón que
   * `analyzeDocument`/`analyzeBatch` de este archivo.
   */
  adminCargarConsolidado: async (
    instanceId: string,
    file: File,
    tenantId?: string,
  ): Promise<AdminCargarConsolidadoResult> => {
    const form = new FormData();
    form.append('file', file);
    const res = await fetch(
      apiUrl(`/api/v1/admin/tramites/${instanceId}/consolidado/cargar`),
      { method: 'POST', headers: tenantHeader(tenantId), body: form },
    );
    if (!res.ok) {
      const body = await res.text().catch(() => '');
      throw new TramitesApiError(res.status, problemMessage(res, body), parseProblem(body));
    }
    return (await res.json()) as AdminCargarConsolidadoResult;
  },

  /** Bug #14604 — tipos de documento que el admin puede cargar en el trámite. */
  adminListarTiposDocumento: (
    instanceId: string,
    tenantId?: string,
  ): Promise<AdminTipoDocumento[]> =>
    request<AdminTipoDocumento[]>(`/api/v1/admin/tramites/${instanceId}/documentos/tipos`, {
      headers: tenantHeader(tenantId),
    }),

  /**
   * Bug #14604 — carga un documento en el trámite en CUALQUIER estado, con observación obligatoria.
   * Multipart (`file`, `tipo`, `observacion`): NO usa `request()` (fija Content-Type: application/json),
   * mismo patrón que `adminCargarConsolidado`. Errores: `TramitesApiError` con `.status` y el
   * ProblemDetails (`detail` ya viaja en `.message`): 400 missing_file | invalid_mime | file_too_large |
   * observacion_requerida, 422 tipo_no_habilitado, 404, 409 bloqueo FLITO.
   */
  adminCargarDocumento: async (
    instanceId: string,
    input: { file: File; tipo: string; observacion: string; attachmentId?: string },
    tenantId?: string,
  ): Promise<AdminCargarDocumentoResult> => {
    const form = new FormData();
    form.append('file', input.file);
    form.append('tipo', input.tipo);
    form.append('observacion', input.observacion);
    if (input.attachmentId) form.append('attachmentId', input.attachmentId);
    const res = await fetch(apiUrl(`/api/v1/admin/tramites/${instanceId}/documentos`), {
      method: 'POST',
      headers: tenantHeader(tenantId),
      body: form,
    });
    if (!res.ok) {
      const body = await res.text().catch(() => '');
      throw new TramitesApiError(res.status, problemMessage(res, body), parseProblem(body));
    }
    return (await res.json()) as AdminCargarDocumentoResult;
  },

  /** HU #12159 — cambia `status` sin restricciones de flujo (rechaza 422 si origen/destino es 'aprobado'). */
  adminCambiarEstado: (
    instanceId: string,
    toStatus: string,
    reason: string | null,
    tenantId?: string,
  ) =>
    request<AdminCambiarEstadoResult>(
      `/api/v1/admin/tramites/${instanceId}/estado`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
        body: JSON.stringify({ toStatus, reason }),
      },
    ),

  /** HU #12160 — anula el trámite desde cualquier estado (rechaza 422 si es 'aprobado' o 'revocado'). */
  adminAnular: (instanceId: string, reason: string | null, tenantId?: string) =>
    request<AdminAnularResult>(
      `/api/v1/admin/tramites/${instanceId}/anular`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
        body: JSON.stringify({ reason }),
      },
    ),

  /** HU #12161 — reenvía la validación de identidad (biométrica) fuera del gate del wizard. */
  adminReenviarValidacionIdentidad: (
    instanceId: string,
    validationId: string,
    email: string | null,
    tenantId?: string,
  ) =>
    request<AdminReenviarValidacionResult>(
      `/api/v1/admin/tramites/${instanceId}/validaciones-identidad/${validationId}/reenviar`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
        body: JSON.stringify({ email }),
      },
    ),

  /** HU #13825 (backend #13824) — vence una identidad aprobada y vigente (solo Super Admin; sin body). */
  vencerIdentidad: (validationId: string) =>
    request<VencerIdentidadResult>(
      `/api/v1/tramites/biometric-validations/${validationId}/vencer`,
      { method: 'POST' },
    ),

  /** HU #13822 (Feature #13819) — personas SIN firmar a las que se puede reenviar la validación. */
  adminListValidacionesReenviables: (instanceId: string, tenantId?: string) =>
    request<AdminValidacionesReenviablesResult>(
      `/api/v1/admin/tramites/${instanceId}/validaciones-identidad/reenviables`,
      { headers: tenantHeader(tenantId) },
    ),

  /** HU #13822 — reenvía la validación a varias personas a la vez (1..8), resultado por persona. */
  adminReenviarValidacionesLote: (
    instanceId: string,
    items: AdminReenviarLoteItemInput[],
    tenantId?: string,
  ) =>
    request<AdminReenviarLoteResult>(
      `/api/v1/admin/tramites/${instanceId}/validaciones-identidad/reenviar`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
        body: JSON.stringify({ items }),
      },
    ),

  /** HU #12162 — reasigna `AssignedToUserId` a otro gestor DISPONIBLE del mismo tenant. */
  adminReasignarGestor: (instanceId: string, newAssignedToUserId: string, tenantId?: string) =>
    request<AdminReasignarGestorResult>(
      `/api/v1/admin/tramites/${instanceId}/reasignar-gestor`,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
        body: JSON.stringify({ newAssignedToUserId }),
      },
    ),

  /** HU #12162 (AC-selector) — gestores DISPONIBLES del tenant para el selector de reasignación. */
  adminListGestoresDisponibles: (tenantId?: string) =>
    request<GestorOption[]>(
      '/api/v1/admin/tramites/gestores-disponibles',
      { headers: tenantHeader(tenantId) },
    ),
};

/** HU #14547 — aviso no bloqueante de la regeneración del mandato (el `mensaje` ya viene en texto de negocio). */
export interface RegenerarMandatoAviso {
  codigo:
    | 'maestro_radicado_conservado'
    | 'maestro_fallo'
    | 'mandato_sin_firmar'
    | 'mandato_personalizado_conservado'
    | 'consolidado_fallo'
    | (string & {});
  mensaje: string;
}

/** Bug #15315 — respuesta 200 de `POST /api/v1/admin/tramites/{id}/consolidado/limpiar`. */
export type AdminLimpiarConsolidadoResult = GenerarConsolidadoResult & {
  /** `maestro_fallo` | `maestro_radicado_conservado`; vacío = gestor y organismo ven el de FLIT. */
  avisos?: RegenerarMandatoAviso[];
};

/** Bug #15315 — respuesta 201 de `POST /api/v1/admin/tramites/{id}/consolidado/cargar`. */
export interface AdminCargarConsolidadoResult {
  attachmentId: string;
  tipo: string;
  filename: string;
  sha256: string;
  /** `maestro_radicado_conservado`; vacío = el organismo ve el mismo PDF. */
  avisos?: RegenerarMandatoAviso[];
}

/** HU #14547 — respuesta 200 de `POST /api/v1/admin/tramites/{id}/mandato/regenerar`. */
export interface RegenerarMandatoYConsolidadoResult {
  mandato: {
    attachmentId: string | null;
    firmanteAnteriorId: string | null;
    firmanteNuevoId: string | null;
    sinFirmar: boolean;
  };
  /** `fallo` = éxito parcial (200): el mandato sí se regeneró; llega el aviso `consolidado_fallo`. */
  consolidado: {
    estado: 'regenerado' | 'fallo';
    attachmentId: string | null;
    generadoEn: string | null;
  };
  maestro: {
    estado: 'regenerado' | 'radicado_conservado' | 'fallo';
    attachmentId: string | null;
    generadoEn: string | null;
  };
  avisos: RegenerarMandatoAviso[];
}

/** HU #12159 — resultado del cambio de estado administrativo (espejo de `AdminCambiarEstadoResult`). */
export interface AdminCambiarEstadoResult {
  id: string;
  previousStatus: string;
  newStatus: string;
  changedAt: string;
}

/** HU #12160 — resultado de la anulación administrativa (mismo shape que el cambio de estado). */
export interface AdminAnularResult {
  id: string;
  previousStatus: string;
  newStatus: string;
  changedAt: string;
}

/** HU #12161 — resultado del reenvío administrativo de validación de identidad. */
export interface AdminReenviarValidacionResult {
  validation: BiometricValidation;
  captureUrl: string;
  emailActualizado: boolean;
  /** `true` = 202 Accepted (falla transitoria del proveedor; el worker reintenta). */
  queued: boolean;
}

/** HU #13825 — resultado de vencer una identidad (espejo de `VencerIdentidadResult`). */
export interface VencerIdentidadResult {
  validationId: string;
  tenantId: string;
  procedureInstanceId: string | null;
  vencidaAt: string;
  borradoresAfectados: number;
  enlaceEnviado: boolean;
  nuevaValidacionId: string | null;
  tramiteBorradorId: string | null;
  tramiteBorradorReferencia: string | null;
  /** Absoluta con Kyverum; relativa (`/biometric/{token}`) con el proveedor mock. */
  enlaceCaptura: string | null;
  enCola: boolean;
  /** sin_borradores | validacion_en_curso | proveedor_error | proveedor_no_disponible | datos_incompletos | actor_requerido */
  motivoSinEnlace: string | null;
}

/**
 * HU #13822 — persona sin firmar que admite reenvío (espejo del contrato HU #13821).
 *
 * HU #14627 — `validationId` pasa a ser `string | null`: `null` = la persona NUNCA tuvo una
 * validación de identidad (no hay fila que reenviar, status `'no_iniciada'`), caso que antes el
 * backend no contemplaba en este listado — solo exponía personas con fila ya existente.
 */
export interface AdminValidacionReenviable {
  validationId: string | null;
  partyRole: string | null;
  ordinal: number | null;
  name: string;
  email: string | null;
  status: string;
  captureUrl: string | null;
  captureExpiresAt: string | null;
  esFlujoManual: boolean;
  /** Bug #15279 — aprobó, pero la identidad venció y el trámite no conserva la firma. */
  identidadVencida?: boolean;
}

export interface AdminValidacionesReenviablesResult {
  personas: AdminValidacionReenviable[];
}

/**
 * HU #14627 — `validationId` nullable (fila sin iniciar) y `partyRole`/`ordinal` NUEVOS, obligatorios
 * cuando `validationId` es `null` (el backend no tiene otra forma de saber a qué persona crear la
 * fila); se envían siempre, también con `validationId` presente, para que el backend los pueda
 * usar igual como echo en el resultado.
 */
export interface AdminReenviarLoteItemInput {
  validationId: string | null;
  partyRole: string | null;
  ordinal: number | null;
  email: string | null;
}

/**
 * HU #14627 — `validationId` del resultado es `string | null`: id REAL (el existente, o el recién
 * creado al enviar por primera vez) cuando el ítem tuvo éxito; `null` solo si falló ANTES de crear la
 * fila (`ok: false`). `partyRole`/`ordinal` son el echo del item enviado — clave de emparejamiento
 * estable entre request y resultado, tanto para filas existentes como nuevas.
 *
 * Nota de implementación — verificado contra el backend ya mergeado en esta rama (commit
 * `4d4985300`, `AdminReenviarValidacionLoteItemResponse` en `AdminReenviarValidacionEndpoints.cs`):
 * el contrato que se dio para implementar el frontend decía `validationId: string` SIN cambio de
 * tipo en el resultado; el backend real lo deja `Guid?` (nullable). Se ajusta aquí al tipo real.
 */
export interface AdminReenviarLoteItemResult {
  validationId: string | null;
  partyRole: string | null;
  ordinal: number | null;
  ok: boolean;
  queued: boolean;
  captureUrl: string | null;
  emailActualizado: boolean;
  email: string | null;
  error: string | null;
  mensaje: string | null;
}

export interface AdminReenviarLoteResult {
  items: AdminReenviarLoteItemResult[];
}

/** HU #12162 — resultado de la reasignación administrativa de gestor. */
export interface AdminReasignarGestorResult {
  id: string;
  previousAssignedToUserId: string | null;
  newAssignedToUserId: string;
  changedAt: string;
}

/** HU #12162 (AC-selector) — candidato del selector de reasignación (espejo de `GestorOption`). */
export interface GestorOption {
  id: string;
  displayName: string;
  email: string;
}

/** N 03 — copy UX por código de error del endpoint de transición (title del ProblemDetails). */
const TRANSITION_ERROR_COPY: Record<string, string> = {
  transicion_no_permitida: 'La transición de estado solicitada no está permitida.',
  estado_final: 'El trámite está en un estado final y no admite cambios.',
  identidad_no_aprobada: 'La validación de identidad del comprador no está aprobada.',
  // Bug #13194 (P4) — respaldo; el copy real lo arma mensajeFirmaPendiente (partes + correo de VID).
  firma_pendiente:
    'Falta la validación de identidad o firma de una de las partes: no se puede enviar al organismo de tránsito un trámite sin firmar.',
  documentos_incompletos: 'Faltan documentos obligatorios del trámite.',
  // HU #12775 AC3 — parte jurídica sin firma precargada ni escritura vigente y sin certificado.
  camara_comercio_pendiente: 'Falta el certificado de Cámara de Comercio de una parte persona jurídica.',
  motivo_requerido: 'Debes indicar el motivo para esta transición.',
  conflicto_concurrencia: 'El trámite fue modificado por otro usuario, recarga e intenta de nuevo.',
  estado_desconocido: 'El estado destino no es válido.',
  // ADR-0059 — Ruta Larga de matrícula inicial (estados Preasignación / Asignado).
  transicion_requiere_placa: 'El trámite no tiene placa: debe pasar por Preasignación para que el organismo la asigne.',
  transicion_requiere_preasignacion: 'La matrícula inicial sin placa se radica en Preasignación, no directamente en Entregado.',
  transicion_placa_incoherente: 'La placa del trámite no es coherente con el estado solicitado.',
  transicion_solo_ot: 'Esta transición solo puede hacerla el organismo de tránsito.',
  transicion_solo_gestor: 'Esta transición solo puede hacerla el gestor de la empresa.',
};

/**
 * Cliente PÚBLICO del portal de participantes (magic-link). Sin auth ni tenant
 * header: el token de alta entropía es la credencial. Usado por /portal/[token].
 * SEGURIDAD: token inválido/expirado/usado → 404 not_found genérico.
 */
export const portalPublicClient = {
  // GET vista del portal por token (consent + pasos pendientes).
  getByToken: (token: string) =>
    request<PortalView>(
      `/api/v1/public/portal/${encodeURIComponent(token)}`,
    ),

  // POST aceptar consentimiento Ley 1581 (IP/UA los captura el backend).
  aceptarConsentimiento: (token: string) =>
    request<AceptarConsentimientoResult>(
      `/api/v1/public/portal/${encodeURIComponent(token)}/consent`,
      { method: 'POST' },
    ),

  // POST subir documento (multipart: file + tipo). El browser fija el boundary.
  subirDocumento: async (
    token: string,
    tipo: string,
    file: File,
  ): Promise<ProcedureAttachment> => {
    const form = new FormData();
    form.append('file', file);
    form.append('tipo', tipo);
    const res = await fetch(
      apiUrl(`/api/v1/public/portal/${encodeURIComponent(token)}/documentos`),
      { method: 'POST', body: form },
    );
    if (!res.ok) {
      const body = await res.text().catch(() => '');
      throw new Error(
        `${res.status} ${res.statusText}${body ? ': ' + body : ''}`,
      );
    }
    return (await res.json()) as ProcedureAttachment;
  },

  // GET estado/URL de firma del participante.
  getFirma: (token: string) =>
    request<PortalFirmaUrl>(
      `/api/v1/public/portal/${encodeURIComponent(token)}/firma`,
    ),

  // POST simular firma (mock complete) desde el portal.
  simularFirma: (token: string) =>
    request<SimularFirmaResult>(
      `/api/v1/public/portal/${encodeURIComponent(token)}/firma/simulate`,
      { method: 'POST' },
    ),

  // POST finalizar (revoca el token: uso único).
  finalizar: (token: string) =>
    request<FinalizarPortalResult>(
      `/api/v1/public/portal/${encodeURIComponent(token)}/finalizar`,
      { method: 'POST' },
    ),
};

/**
 * Cliente PÚBLICO de la biométrica (magic-link). Sin auth ni tenant header:
 * el token de alta entropía es la credencial. Usado por la página /biometric/[token].
 */
export const biometricPublicClient = {
  // GET info de la tarea por token (vista pública sin PII sensible).
  getByToken: (token: string) =>
    request<BiometriaPublicView>(
      `/api/v1/public/biometric/${encodeURIComponent(token)}`,
    ),

  // POST completar con las 3 fotos (multipart). El browser fija el boundary;
  // NO se setea Content-Type. Nombres de campo EXACTOS del backend:
  // rostro | cedula_frontal | cedula_reverso.
  complete: async (
    token: string,
    photos: { rostro: File; cedulaFrontal: File; cedulaReverso: File },
  ): Promise<CompletarBiometriaResult> => {
    const form = new FormData();
    form.append('rostro', photos.rostro);
    form.append('cedula_frontal', photos.cedulaFrontal);
    form.append('cedula_reverso', photos.cedulaReverso);
    const res = await fetch(
      apiUrl(`/api/v1/public/biometric/${encodeURIComponent(token)}`),
      { method: 'POST', body: form },
    );
    if (!res.ok) {
      const body = await res.text().catch(() => '');
      throw new Error(
        `${res.status} ${res.statusText}${body ? ': ' + body : ''}`,
      );
    }
    return (await res.json()) as CompletarBiometriaResult;
  },
};
