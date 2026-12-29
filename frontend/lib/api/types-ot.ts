import type { ProcedureFamily } from '@/lib/api/types/procedure-parametrization';
import type { QueryCondition } from '@/lib/api/queries';
import type { ConsolidadoVigencia, DocumentoActualizado } from '@/lib/api/types/procedure-runtime';

/** Tipos del módulo Administración OT (HU #10215 / #10217 / #10218). */

export type OtOperationMode = "dashboard" | "quipux";

export interface OtFeatureFlag {
  id: string;
  flagKey: string;
  isEnabled: boolean;
  config: string;
}

export interface OtProfile {
  operationMode: OtOperationMode;
  quipuxReadOnly: boolean;
  transitOfficeId: string;
  featureFlags: OtFeatureFlag[];
  /**
   * HU #12568/#12569 — ventana de revocatoria en días hábiles. `null` = sin configurar = sin
   * límite (nunca se sustituye por un default numérico).
   */
  revocationWindowBusinessDays: number | null;
}

export interface UpdateOtProfileRequest {
  operationMode?: OtOperationMode;
  /** Enviar `null` deja la ventana sin límite (HU #12569). Entero ≥ 1 en cualquier otro caso. */
  revocationWindowBusinessDays?: number | null;
}

/** Requisitos configurables por OT (HU #10545 / #10546). */
export interface OtRequirements {
  transitOfficeId: string;
  requiresRnmc: boolean;
  allowPlatePreassign: boolean;
  identityValidationEnabled: boolean;
}

/** Los campos omitidos conservan su valor actual (conmutación independiente). */
export interface UpdateOtRequirementsRequest {
  requiresRnmc?: boolean;
  allowPlatePreassign?: boolean;
  identityValidationEnabled?: boolean;
}

export interface UpdateOtFeatureFlagRequest {
  isEnabled: boolean;
}

/** Grupo de formato de placa de la bandeja OT (registro diferido 2026-11-09). */
export type OtGrupoPlaca = "CARRO" | "MOTO" | "MOTOCARRO" | "REMOLQUE" | "MAQUINARIA";

export interface OtClientProcedure {
  id: string;
  clientTenantId: string;
  procedureTypeId: string;
  procedureTypeName?: string;
  clientTenantName?: string;
  referenceNumber: string;
  status: string;
  /** `matricula_inicial` | `traspaso`. Determina qué causales de rechazo ofrece el modal. */
  familia?: string;
  /**
   * HU #12165/#12167 (Feature #12156) — momento en que el OT asignó la placa. Base de la ventana
   * de 1 hora para corregirla (`updateProcedurePlate`). `null` si nunca se asignó por este flujo.
   */
  plateAssignedAt?: string | null;
  /**
   * HU #12167 — no nulo si ya se usó la única corrección permitida dentro de la ventana (bloquea un
   * segundo intento aunque siga dentro de la hora).
   */
  plateUpdatedAt?: string | null;
  /**
   * Estado del SOAT (null | unknown | vencido | vigente). Informativo; la decisión OT
   * en ruta de placa requiere `terminado`.
   */
  soatEstado?: string | null;
  /**
   * Dígito de preferencia de placa (0-9) indicado al radicar sin placa. Guía para el OT.
   */
  platePreferredLastDigit?: string | null;
  /**
   * HU #14945 — motivo completo del rechazo. Solo viene con valor si el estado actual es `rechazado` y
   * se registró motivo; `null` en cualquier otro caso (lista y detalle).
   */
  motivoRechazo?: string | null;
  /** HU #14744 — `true` si el gestor decidió el dígito (también «sin preferencia»); `false` = no decidido. */
  platePreferredLastDigitDeclared?: boolean;
  /** HU #14744 — `true` = la placa vino del RUNT (ruta corta): no hay preferencia que mostrar. */
  placaRutaCorta?: boolean;
  /** Check opcional del gestor al «Enviar al OT»; badge en bandeja OT en `entregado`. */
  soatPagado?: boolean;
  /** Check opcional del gestor al «Enviar al OT»; badge en bandeja OT en `entregado`. */
  impuestoDepartamentalPagado?: boolean;
  transitOfficeId?: string | null;
  createdAt: string;
  submittedAt?: string | null;
  /** HU #10536 — trámite marcado como prioritario: el OT lo revisa con primacía (solo indicador). */
  prioritario?: boolean;
  /**
   * Épica #14676 — `true` solo si el trámite admite carga de documentos por subsanación (un `rechazado` puede ser
   * definitivo). Ausente = backend anterior: el `rechazado` se trata como candidato y el servidor decide.
   */
  subsanacionActiva?: boolean;
  /** Propietario/vendedor (null en matrícula inicial). */
  vendedorNombre?: string | null;
  compradorNombre?: string | null;
  /** Gestor que radicó el trámite. */
  gestorNombre?: string | null;
  /** Detalle (GET by id): actores del trámite. */
  actors?: OtClientProcedureActor[];
  /**
   * HU #14156/#14157 — historial de estados del detalle OT (línea de tiempo). Ausente o `[]` en
   * filas de listado; el GET by id siempre lo envía (arreglo vacío si no hay transiciones).
   */
  statusHistory?: OtClientProcedureStatusHistory[];
  /**
   * HU #14182 — modificaciones de datos del detalle (incluye el periodo de borrador y las
   * transiciones de estado). Ausente en filas de listado; el GET by id lo envía ya ordenado
   * de la más reciente a la más antigua. El modal no vuelve a pedirlo.
   */
  modificaciones?: OtClientProcedureModificacion[];
  placa?: string | null;
  vin?: string | null;
  marca?: string | null;
  linea?: string | null;
  modelo?: string | null;
  /** Color EFECTIVO: el nuevo si el trámite declara un cambio de color. */
  color?: string | null;
  clase?: string | null;
  /**
   * Grupo de formato de placa resuelto por el backend con su catálogo de clases (registro diferido
   * 2026-11-09, HU6/HU8). `null`/ausente: el front cae a las listas exactas por {@link clase}.
   */
  grupoPlaca?: OtGrupoPlaca | null;
  servicio?: string | null;
  /** Combustible EFECTIVO. Ver {@link OtClientProcedure.color}. */
  combustible?: string | null;
  /** Carrocería EFECTIVA. Ver {@link OtClientProcedure.color}. */
  carroceria?: string | null;
  cilindraje?: string | null;
  capacidad?: string | null;
  ejes?: string | null;
  estadoVehiculo?: string | null;
  numeroMotor?: string | null;
  numeroChasis?: string | null;
  numeroSerie?: string | null;
  /**
   * Valores con los que el vehículo figura en el RUNT para los tres atributos transformables.
   * Ausente si el trámite nunca consultó el RUNT: eso NO es lo mismo que un RUNT sin datos.
   */
  runtSnapshot?: OtClientProcedureVehicleSnapshot | null;
  /** Banderas `cambio_*` con las que el trámite declara la transformación. */
  transformacionesDeclaradas?: OtClientProcedureTransformationFlags;
  /** Datos comerciales del trámite; ausente si no se capturaron. */
  comercial?: OtClientProcedureCommercial | null;
  /** Decisión de prenda del trámite; ausente si no hay decisión registrada. */
  prenda?: OtClientProcedurePrenda | null;
  /**
   * Feature #12565 — sub-estado ACTIVO ('solicitada' | 'en_revision') de la solicitud de revocatoria
   * del gestor; null si nunca se solicitó o ya se decidió. Indicativo de la bandeja OT.
   */
  revocationRequestStatus?: string | null;
  /**
   * Feature #12565 — decisión ('aprobada' | 'rechazada') del intento de revocatoria MÁS RECIENTE, para
   * el detalle del trámite. Null si nunca se decidió una (o la solicitud sigue activa).
   */
  revocationDecisionStatus?: string | null;
  revocationDecisionAt?: string | null;
  revocationRequestReason?: string | null;
  revocationDecisionReason?: string | null;
  /**
   * HU #15124 — estado de la solicitud de devolución de estado del gestor OT.
   * 'pendiente' = solicitud activa, el super admin no ha decidido todavía.
   * 'aprobada'  = el super admin aprobó; el trámite ya cambió de estado.
   * 'rechazada' = el super admin rechazó; el gestor OT NO puede volver a pedir.
   * null/ausente = nunca se solicitó (el botón puede aparecer si el estado lo permite).
   */
  devolucionEstadoStatus?: 'pendiente' | 'aprobada' | 'rechazada' | null;
  /**
   * HU #15124 — nombre del gestor asignado cuando se creó la solicitud (para el mensaje de éxito).
   * Solo viene con valor en la respuesta de POST /api/v1/admin/ot/client-procedures/{id}/devolucion-estado.
   */
  devolucionEstadoGestorNombre?: string | null;
  /**
   * HU #12791 (Épica #12760) — vigencia de los consolidados del trámite. Las respuestas de
   * aprobar/rechazar/revocar los devuelven en `null` (no los recalculan): no deben pisar el valor
   * que ya tiene el estado local (ver `conservarCamposConsolidadoOt`).
   */
  consolidadoWizard?: ConsolidadoVigencia | null;
  consolidadoMaestro?: ConsolidadoVigencia | null;
  /**
   * HU #12791 — ISO UTC de la última radicación Quipux exitosa (`RegisteredAt` no nulo y estado
   * distinto de fallido). `null` si el trámite no se ha radicado.
   */
  quipuxRadicadoEn?: string | null;
  /** HU #12791 — uuid del adjunto maestro que se radicó en Quipux; `null` si no se conoce. */
  quipuxMaestroAttachmentId?: string | null;
  /**
   * HU #15125 — `true` cuando el consolidado maestro es histórico: la devolución de estado
   * fue aprobada y el trámite volvió a un estado anterior. El archivo se conserva pero ya no
   * es el documento vigente del trámite actual.
   */
  consolidadoMaestroHistorico?: boolean | null;
}

/** HU #15124 — respuesta de POST /api/v1/admin/ot/client-procedures/{id}/devolucion-estado (gestor OT). */
export interface DevolucionEstadoResponse {
  status: 'pendiente';
  /** Nombre del gestor asignado en el momento de crear la solicitud (para el mensaje de éxito). */
  gestorNombre?: string | null;
}

/** HU #15124 — respuesta de GET /api/v1/tramites/instances/{id}/devolucion-estado (super admin). */
export interface DevolucionEstadoDetalle {
  status: 'pendiente' | 'aprobada' | 'rechazada';
  observaciones: string;
  solicitadoPorNombre?: string | null;
  solicitadoEn?: string | null;
}

/** HU #15125 — respuesta de POST /api/v1/admin/tramites/{id}/devolucion-estado/decision. */
export interface DevolucionEstadoDecision {
  decision: 'aprobar' | 'rechazar';
  status: 'aprobada' | 'rechazada';
  observaciones: string;
  /** Estado resultante del trámite tras la aprobación. */
  nuevoEstado?: string | null;
}

export interface OtClientProcedureVehicleSnapshot {
  color?: string | null;
  combustible?: string | null;
  carroceria?: string | null;
}

export interface OtClientProcedureTransformationFlags {
  color?: boolean;
  combustible?: boolean;
  carroceria?: boolean;
}

export interface OtClientProcedureCommercial {
  valorVenta?: number | null;
  causal?: string | null;
  tasaImpuesto?: number | null;
  derechos?: number | null;
  metodoPago?: string | null;
}

export interface OtClientProcedurePrenda {
  decision: string;
  estado: string;
  acreedorNombre?: string | null;
  acreedorDocumento?: string | null;
  levantamientoEntidad?: string | null;
}

export interface OtClientProcedureActor {
  actorType: string;
  documentType: string;
  documentNumber: string;
  fullName: string;
  email?: string | null;
  phone?: string | null;
  personType?: string | null;
}

/** HU #14156 — entrada de línea de tiempo (paridad con StatusHistory del Gestor). */
export interface OtClientProcedureStatusHistory {
  fromStatus: string | null;
  toStatus: string;
  changedAt: string;
  reason: string | null;
  metadata?: string | null;
  changedByName?: string | null;
  changedByEmail?: string | null;
  changedByCompania?: string | null;
}

/** HU #14182 — una modificación ya incluida en el detalle del trámite. */
export interface OtClientProcedureModificacion {
  etiqueta: string;
  campo: string;
  anterior: string;
  nuevo: string;
  changedAt: string;
  actorNombre?: string | null;
  actorCompania?: string | null;
  /** Bug #14604 — adjuntos nuevo y anterior de «documento actualizado por el administrador». */
  documento?: DocumentoActualizado | null;
  /** Bug #14820 — motivo del paso de estado; null en el resto de modificaciones. */
  motivo?: string | null;
  /** Bug #14820 — correo de quien hizo el paso de estado. */
  actorEmail?: string | null;
  /** HU #15256 — «Super Admin» en los cambios de documento hechos con ese rol. */
  actorRol?: string | null;
}

export interface OtClientProcedurePagedResult {
  data: OtClientProcedure[];
  totalCount: number;
  page: number;
  pageSize: number;
}

export interface OtClientProceduresParams {
  /** Estado del ciclo de vida; varios separados por coma (ADR-0059: cada tarjeta es un estado). */
  status?: string;
  /**
   * Feature #12565 — filtro de la tarjeta "Solicitudes de revocatoria": trámites
   * con una solicitud de revocatoria ACTIVA (`solicitada`/`en_revision`). No es un estado del ciclo de vida (el trámite sigue en `aprobado`)
   * sino del sub-flujo de revocatoria, así que viaja aparte de `status`.
   */
  hasActiveRevocationRequest?: boolean;
  procedureTypeId?: string;
  /** Epic #12686 — pestaña de familia (`MATRICULAS` / `TRASPASO` / `OTROS`). */
  familia?: ProcedureFamily;
  vin?: string;
  placa?: string;
  vendedor?: string;
  comprador?: string;
  gestor?: string;
  /**
   * HU #12218 — texto libre transversal: radicado (exacto), placa, VIN, nombre y documento de las
   * partes, y razón social de la empresa cliente.
   */
  busqueda?: string;
  /** HU #12217 — condiciones de la gramática de Consultas. Solo viajan por el POST de búsqueda. */
  condiciones?: QueryCondition[];
  /** Rango sobre la fecha de radicación (`yyyy-mm-dd` o ISO). */
  createdFrom?: string;
  createdTo?: string;
  /** Rango sobre la fecha de última actualización. */
  updatedFrom?: string;
  updatedTo?: string;
  /** vin | placa | vendedor | comprador | gestor | empresa | tipo_tramite | createdAt | radicado | estado */
  sortBy?: string;
  /** asc | desc */
  sortDir?: "asc" | "desc";
  page?: number;
  pageSize?: number;
}

/** Diagnóstico de la bandeja OT (HU #10540/#10541 — R09): entregados con/sin grant vigente. */
/**
 * Contadores de la cabecera de la bandeja OT: cuánto trabajo hay de cada clase, sobre TODO lo
 * accesible y no sobre la página cargada. ADR-0059 — cada clase es un estado real del ciclo de
 * vida, así que son excluyentes entre sí.
 */
export interface OtBandejaCounters {
  transitOfficeResolved: boolean;
  /** Radicados sin placa: cola de «asignar placa». */
  preasignacion: number;
  /** Con placa asignada; el gestor gestiona SOAT/impuestos y envía al OT. */
  asignados: number;
  /** Entregados a la espera de la decisión del organismo. */
  porDecidir: number;
  aprobados: number;
  rechazados: number;
  /** HU #12166/#12168 (Feature #12156) — trámites Aprobados que el OT revocó. */
  revocados: number;
  /** Pedido del usuario (2026-09-16) — Aprobados con solicitud de revocatoria ACTIVA. */
  solicitudesRevocatoria: number;
}

export interface OtBandejaHealth {
  transitOfficeResolved: boolean;
  transitOfficeId: string | null;
  deliveredTotal: number;
  deliveredWithGrant: number;
  deliveredWithoutGrant: number;
  hasDeliveredWithoutGrant: boolean;
}

export interface OtWebhook {
  id: string;
  eventType: string;
  targetUrl: string;
  isActive: boolean;
  createdAt: string;
  updatedAt?: string | null;
}

export interface CreateOtWebhookRequest {
  eventType: string;
  targetUrl: string;
  secret: string;
}

export interface UpdateOtWebhookRequest {
  targetUrl?: string;
  isActive?: boolean;
}

export interface OtWebhooksListResult {
  data: OtWebhook[];
}

export interface OtApiCallLog {
  endpoint: string;
  httpMethod: string;
  responseCode?: number | null;
  durationMs?: number | null;
  calledAt: string;
  correlationId?: string | null;
  payloadHash: string;
}

export interface OtApiLogsPagedResult {
  data: OtApiCallLog[];
  totalCount: number;
  page: number;
  pageSize: number;
}

export interface OtApiLogsParams {
  direction?: string;
  from?: string;
  to?: string;
  minResponseCode?: number;
  page?: number;
  pageSize?: number;
}

/**
 * HU #12577 (Feature #12565) — body de POST .../revocation-requests/approve|reject.
 * Aprobar: motivo OPCIONAL. Rechazar: OBLIGATORIO (422 `motivo_requerido` si falta — el
 * formulario ya bloquea el envío en cliente antes de llegar aquí, AC2).
 */
export interface DecideOtRevocationRequestBody {
  reason?: string;
}

/**
 * HU #12577 (Feature #12565) — respuesta de decidir la solicitud de revocatoria ACTIVA de un
 * trámite Aprobado. `procedure` solo viene al aprobar (el trámite queda `revocado`, reutiliza
 * HU #12166); al rechazar es `null` porque el trámite permanece `aprobado` sin cambios.
 */
/**
 * HU #12578 (Feature #12565) — fila del listado dedicado "Revocatorias" del lado OT. MISMA forma que
 * `RevocationRequestListItem` del lado gestor (`lib/api/types/revocation-requests.ts`): el backend
 * comparte el DTO entre las dos respuestas. Se declara aparte, siguiendo la misma convención
 * `Ot*`/independiente de este archivo (sin acoplar el cliente OT al del gestor).
 */
export interface OtRevocationRequestListItem {
  revocationRequestId: string;
  procedureInstanceId: string;
  referenceNumber: string;
  placa: string | null;
  transitOfficeId: string | null;
  transitOfficeName: string | null;
  /** 'solicitada' | 'en_revision' | 'aprobada' | 'rechazada'. */
  status: string;
  attemptNumber: number;
  requestedAt: string;
  decidedAt: string | null;
}

export interface OtRevocationRequestListResult {
  items: OtRevocationRequestListItem[];
  total: number;
  skip: number;
  take: number;
}

export interface OtRevocationRequestListParams {
  /** Sub-estados a incluir (OR), separados por coma en el querystring. Vacío/omitido = todos. */
  statuses?: string[];
  requestedFrom?: string;
  requestedTo?: string;
  skip?: number;
  take?: number;
}

/**
 * Feature #12565 — motivo + documento de soporte de la solicitud de revocatoria ACTIVA de un trámite,
 * para el modal "Decidir revocatoria" del OT. `supportDocumentId` se abre con
 * `fetchOtAttachmentPreviewUrl` (mismo mecanismo que "Ver documentos").
 */
export interface OtActiveRevocationRequestDetail {
  revocationRequestId: string;
  attemptNumber: number;
  reason: string | null;
  supportDocumentId: string | null;
  requestedAt: string;
}

export interface OtRevocationRequestDecision {
  procedure: OtClientProcedure | null;
  revocationRequestId: string;
  attemptNumber: number;
  /** 'aprobada' | 'rechazada' */
  status: string;
}

export interface RejectOtClientProcedureRequest {
  /**
   * Observación general del rechazo, obligatoria. No la sustituyen las causales: la causal dice
   * QUÉ falló (dato agregable del reporte) y la observación dice CÓMO corregirlo — qué documento
   * exactamente, qué dato no cuadra. Es el contexto de quien va a subsanar.
   */
  reason: string;
  /**
   * Causales del catálogo marcadas por el revisor. Varias son válidas y esperadas: un expediente
   * puede llegar con improntas borrosas, sin impronta y sin pago de impuestos a la vez.
   */
  rejectionReasonIds?: string[];
}

/** Causal del catálogo global de rechazo (administrado por SuperAdmin). */
export interface RejectionReason {
  id: string;
  code: string;
  description: string;
  /** `matricula_inicial` | `traspaso`. */
  modalidad: string;
  sortOrder: number;
  isActive: boolean;
}

export interface SaveRejectionReasonRequest {
  code: string;
  description: string;
  modalidad: string;
  sortOrder?: number;
}

export type OtRuleLogic = "AND" | "OR";

export type OtRuleActionType = "bloquear" | "biometria" | "cola_especial";

export interface OtRuleCondition {
  field: string;
  op: string;
  value: unknown;
}

export interface OtRuleAction {
  type: OtRuleActionType;
  queue_name?: string;
}

export interface OtRule {
  id: string;
  name: string;
  isEnabled: boolean;
  conditions: OtRuleCondition[];
  logic: OtRuleLogic;
  action: OtRuleAction;
}

export interface CreateOtRuleRequest {
  name: string;
  conditions: OtRuleCondition[];
  logic: OtRuleLogic;
  action: OtRuleAction;
}

export interface UpdateOtRuleRequest {
  isEnabled?: boolean;
}

export interface OtRulesListResult {
  data: OtRule[];
}

export interface OtDocumentPrecedenceItem {
  document_type_id: string;
  /** Código del catálogo (HU #11182); empareja con el tipo del adjunto del trámite. */
  document_code?: string;
  document_name: string;
  sort_order: number;
  /** HU #11181 — lo produce FLIT (FUR, certificados, mandato); el gestor no lo adjunta. */
  is_system_generated?: boolean;
  /** HU #11182 — el OT ya guardó una posición para este documento. */
  is_configured?: boolean;
}

export interface OtDocumentPrecedenceListResult {
  data: OtDocumentPrecedenceItem[];
}

export interface OtDocumentPrecedenceOrderItem {
  document_type_id: string;
  sort_order: number;
}

export interface UpdateOtDocumentPrecedenceRequest {
  procedure_type_id: string;
  items: OtDocumentPrecedenceOrderItem[];
}

export interface OtDocumentTag {
  id: string;
  code: string;
  name: string;
  color: string;
  /** Conteo local/FE para advertencia AC5 — no expuesto por API aún. */
  usageCount?: number;
}

export interface CreateOtDocumentTagRequest {
  code: string;
  name: string;
  color: string;
}

export interface OtDocumentTagsListResult {
  data: OtDocumentTag[];
}
