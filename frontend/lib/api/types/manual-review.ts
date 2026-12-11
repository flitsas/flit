// Tipos de la revisión manual de identidad (Épica #13202, Feature C).
// Fuente: docs/design/EPICA-13202-contrato-api.md §3 (ManualListItem / ManualDetail).

export type ManualOrigin = 'tramite' | 'prevalidacion' | 'mandatario' | 'representante_legal';

export type ManualStatus =
  | 'manual_activo'
  | 'pendiente_revision_manual'
  | 'aprobado'
  | 'rechazado'
  | 'expirado';

export type ManualImageKind = 'rostro' | 'anverso' | 'reverso' | 'firma';

export const MANUAL_IMAGE_KINDS: readonly ManualImageKind[] = ['rostro', 'anverso', 'reverso', 'firma'];

/** Fotos de la prueba de vida (Épica #14777): un fotograma por giro de cabeza; solo existen si el dispositivo las tomó. */
export type ManualVidaKind = 'vida-derecha' | 'vida-izquierda';

export const MANUAL_VIDA_KINDS: readonly ManualVidaKind[] = ['vida-derecha', 'vida-izquierda'];

/** Lo que la galería sabe pintar: las 4 capturas y las 2 de la prueba de vida. */
export type ManualGalleryKind = ManualImageKind | ManualVidaKind;

/** Fotos con validación en el dispositivo (la firma no se valida). */
export type ManualPhotoKind = 'rostro' | 'anverso' | 'reverso';

/** Resultado informativo de la validación de una foto (HU #14310/#14311). No bloquea aprobar ni rechazar. */
export interface ManualPhotoCheck {
  estado: 'verificada' | 'no_verificada';
  /** sin_rostro | varios_rostros | sin_documento | lado_incorrecto | sin_soporte | sin_resultado (o uno nuevo). */
  motivo?: string | null;
}

/**
 * `vida` (Épica #14777): resultado de la prueba de vida con el mismo formato; motivo `giro_no_detectado` o `sin_soporte`.
 * Ausente en capturas anteriores: no se muestra ningún aviso.
 */
export type ManualPhotoChecks = Record<ManualPhotoKind, ManualPhotoCheck> & { vida?: ManualPhotoCheck | null };

export interface ManualListItem {
  id: string;
  fullName: string;
  documentNumber: string;
  tenantName: string;
  origin: ManualOrigin;
  status: ManualStatus;
  /** ISO 8601 (instante). */
  activatedAt: string | null;
  /**
   * Minutos que lleva esperando REVISIÓN (desde que el cliente envió la captura). `null` salvo en
   * `pendiente_revision_manual`: la UI muestra «—».
   */
  waitingMinutes: number | null;
}

export interface ManualListParams {
  page: number;
  pageSize: number;
  status?: ManualStatus | '';
  origin?: ManualOrigin | '';
  q?: string;
}

export interface ManualListResponse {
  items: ManualListItem[];
  total: number;
  page: number;
  pageSize: number;
}

/** Revisor de una validación manual. Visible solo para el Super Admin FLIT. */
export interface RevisorIdentidad {
  name: string | null;
  email: string | null;
  role: string | null;
}

export interface ManualDetail extends ManualListItem {
  consentAt: string | null;
  consentTextVersion: string | null;
  images: { kind: ManualImageKind; available: boolean }[];
  /**
   * Épica #14777 — kinds de las fotos de la prueba de vida que EXISTEN (`vida-derecha`, `vida-izquierda`, en ese orden;
   * solo las presentes). Se piden a `manual-images/{kind}`. Ausente o vacío si el dispositivo no las tomó.
   */
  vidaImagenes?: ManualVidaKind[] | null;
  reviewedAt: string | null;
  reviewedBy: string | null;
  /**
   * Quién revisó (nombre, correo y rol). Solo lo envía el backend al Super Admin FLIT; la compañía y el cliente
   * reciben `null` o nada. Todos sus campos pueden venir vacíos.
   */
  reviewer?: RevisorIdentidad | null;
  /** Quién activó el flujo manual (nombre, correo y rol). Solo para el Super Admin FLIT; puede venir `null` o vacío. */
  activator?: RevisorIdentidad | null;
  rejectionReasonCode: string | null;
  /**
   * Vencimiento del enlace de captura vigente (30 días): solo con `manual_activo` (el cliente aún no capturó) o `rechazado`
   * (enlace NUEVO para repetir la captura, HU #13299); `null` en los demás. Espejo de `ManualDetail.linkExpiresAt`.
   */
  linkExpiresAt?: string | null;
  /**
   * Validación de cada foto en el dispositivo de la persona. `null` o ausente en capturas anteriores a este
   * cambio: no se muestra ningún aviso.
   */
  validacionFotos?: ManualPhotoChecks | null;
  /** HU #14303 — true si la validación está aprobada y su carta ya se generó. */
  cartaDisponible?: boolean;
}

/** Respuesta de `POST .../manual-approve` (espejo de `AprobarValidacionManualResult`). */
export interface ManualApproveResult {
  validationId: string;
  tenantId: string;
  procedureInstanceId: string | null;
  status: 'aprobado';
  approvalOrigin: 'manual';
  validatedAt: string;
  /** Fin de vigencia (30 días desde la aprobación). */
  validUntil: string;
  reviewedAt: string;
}

/** Respuesta de `POST .../manual-reject` (espejo de `RechazarValidacionManualResult`). */
export interface ManualRejectResult {
  validationId: string;
  tenantId: string;
  procedureInstanceId: string | null;
  status: 'rechazado';
  rejectionReasonCode: string;
  reviewedAt: string;
  /** Vencimiento del enlace NUEVO (30 días). */
  linkExpiresAt: string;
  /** `false`: el correo con el motivo y el enlace no salió (el rechazo sí quedó). */
  emailEnviado: boolean;
}
