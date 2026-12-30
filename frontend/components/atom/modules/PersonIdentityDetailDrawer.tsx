'use client';

import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react';
import { Icono } from "@flit/ui/Icono";
import { tramitesClient } from '@/lib/api/tramites-client';
import { StatusBadge, type StatusTone } from '@/components/atom/StatusBadge';
import { ApprovalOriginChip, puedeVerOrigenAprobacion } from '@/components/atom/modules/ApprovalOriginChip';
import { IdentidadTrackingTimeline } from '@/components/atom/modules/IdentidadTrackingTimeline';
import {
  AssociatedProceduresList,
  buildAssociatedProcedures,
} from '@/components/atom/modules/AssociatedProceduresList';
import { IdentityManualFlowActions } from '@/components/atom/modules/IdentityManualFlowActions';
import { tramitesDeValidaciones } from '@/components/atom/modules/DatosDesdeTramiteDialog';
import { SectionTabs, type SectionTab } from '@/components/atom/SectionTabs';
import { respuestaDeValidacion } from '@/lib/identity/respuesta-validacion';
import { vigenciaDeIdentidad } from '@/lib/identity/vigencia';
import { AnilloVigencia } from '@/components/atom/modules/AnilloVigencia';
import {
  MANUAL_ESTADO_META,
  admiteEdicionDeDatos,
  esperaCapturaManual,
  puedeActivarFlujoManual,
  tieneDetalleManual, esAprobadaVigente,
} from '@/lib/identity/manual-flow';
import { modoReenvio } from '@/lib/identity/reenvio-validacion';
import { CertificadoIdentidadAccion } from '@/components/atom/modules/CertificadoIdentidadAccion';
import { SoporteFlitVerify } from '@/components/atom/modules/SoporteFlitVerify';
import { getToken } from '@/lib/api/client';
import { decodeJwtPayload, isSuperAdmin } from '@/lib/auth/jwt';
import { CapturasIdentidadSuperAdmin } from '@/components/atom/modules/CapturasIdentidadSuperAdmin';
import { etiquetaMotivoRechazoManual } from '@/lib/identidad/motivos-rechazo-manual';
import { ETIQUETA_SOLO_CONSULTA } from '@/lib/tramites/network-scope';
import { InlineAlert } from '@/components/atom/InlineAlert';
import { useReconcileIdentity } from '@/hooks/useReconcileIdentity';
import type {
  BiometricEstado,
  BiometricValidation,
  PersonBiometricValidationsResponse,
} from '@/lib/api/types/procedure-runtime';

import { formatFechaHora } from '@/lib/format/date';
import { buttonClass } from '@flit/ui/Button';
import {
  DIALOGO_PANEL,
} from '@/components/operacion/dialogo-propio';
import { MODAL_CERRAR_CLS, MODAL_VELO_CLS } from "@flit/ui/Modal";
import { IconoAviso } from "@flit/ui/IconoAviso";
import { useBloqueoScroll } from "@flit/ui/useBloqueoScroll";
/**

 * Detalle multi-validación por persona (HU #11273 / CF-06 / ADR-0040).
 * Bug #15224 — cabecera compacta (persona + un chip de estado) y, por validación, las pestañas «Resumen»,
 * «Soporte» (esta solo para el Super Admin de FLIT). Con varias validaciones, se elige cuál ver.
 */

const ESTADO_META: Record<BiometricEstado, { label: string; tone: StatusTone }> = {
  enviado: { label: 'Enviado', tone: 'info' },
  en_proceso: { label: 'En proceso', tone: 'warning' },
  aprobado: { label: 'Aprobado', tone: 'success' },
  rechazado: { label: 'Rechazado', tone: 'danger' },
  expirado: { label: 'Expirado', tone: 'warning' },
  pendiente_envio: { label: 'Pendiente de envío', tone: 'info' },
  error_envio: { label: 'Error de envío', tone: 'danger' },
  ...MANUAL_ESTADO_META,
};

const POLL_MS = 5000;

function isTerminal(v: BiometricValidation): boolean {
  return v.status === 'aprobado' || v.status === 'rechazado' || v.status === 'expirado' || v.expired;
}

/**
 * Estados en vuelo que el proveedor aún puede resolver (los que se le consultan desde «Actualizar estado»).
 * `pendiente_envio` NO entra: aún no salió al proveedor (sin id de Verify) y el backend respondería 409.
 */
const ESTADOS_RECONCILIABLES: ReadonlySet<BiometricEstado> = new Set(['enviado', 'en_proceso']);

/** Validación Kyverum no final: candidata a consultar al proveedor. */
function esReconciliable(v: BiometricValidation): boolean {
  return v.provider === 'kyverum' && !isTerminal(v) && ESTADOS_RECONCILIABLES.has(v.status);
}

/** El único nombre del estado en pantalla: un enlace vencido sin respuesta se lee «Vencido». */
function estadoDeSesion(v: BiometricValidation): { label: string; tone: StatusTone } {
  const sinRespuesta = v.status === 'enviado' || v.status === 'en_proceso' || v.status === 'pendiente_envio';
  if (v.status === 'expirado' || v.vencidaPorAdminAt || (v.expired && sinRespuesta)) return { label: 'Vencido', tone: 'warning' };
  return ESTADO_META[v.status] ?? ESTADO_META.enviado;
}

type PestanaId = 'resumen' | 'soporte';

function formatFecha(iso: string | null | undefined): string {
  if (!iso) return '—';
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  return formatFechaHora(d);
}

export interface PersonIdentityDetailDrawerProps {
  documentType: string;
  documentNumber: string;
  onClose: () => void;
  onStatusChanged?: () => void;
  /**
   * HU #12709 — persona de una compañía HIJA vista por la cabeza de red: el historial se lee por la ruta
   * `network/**` de esa compañía y el detalle es SOLO CONSULTA (sin enlace de captura, sin abrir los
   * trámites de la hija, bitácora por la ruta de red). Ausente = la vista propia de siempre.
   */
  networkTenantId?: string;
  /**
   * Historial de la validación PROPIA de un mandatario (fila «Mandatario»): se pide aparte y es solo consulta;
   * se gestiona desde la ficha del mandatario.
   */
  mandatario?: boolean;
  /** Super Admin: abre el detalle de una validación manual en su pestaña (el detalle actual se cierra aparte). */
  onVerEnManuales?: (validationId: string) => void;
  /**
   * El usuario GESTIONA el módulo de identidad (`validaciones.manage` o SuperAdmin): «Actualizar estado»
   * consulta a Verify las validaciones Kyverum no finales antes de recargar. Ausente = solo recarga.
   * En red o mandatario nunca consulta (solo consulta por contrato).
   */
  canManage?: boolean;
  /**
   * Bug #15314 — «Editar datos» de la sesión más reciente SIN trámite (quien monta el detalle abre el formulario).
   * Ausente = sin botón. Las de trámite solo informan que se corrigen desde el trámite.
   */
  onEditar?: (v: BiometricValidation) => void;
  /** Cambia cuando quien abre el detalle reenvió o editó: el detalle se vuelve a pedir. */
  recargaTick?: number;
  /**
   * «Reenviar» desde el detalle (la misma acción del menú de Acciones de la lista): el botón sale en la sesión más
   * reciente, al otro lado de «Activar flujo manual». Quien monta el detalle hace el reenvío (mismo modal, mismo
   * endpoint, mismas reglas). Ausente = sin botón.
   */
  reenvio?: {
    /** Permiso del reenvío administrativo de una validación de trámite pendiente. */
    canAdminReenviar: boolean;
    /** Tope/espera del reenvío de una prevalidación sin trámite; `null` = disponible. */
    motivoBloqueo?: (v: BiometricValidation) => string | null;
    onReenviar: (v: BiometricValidation) => void;
  };
  /**
   * Compañía de la persona (fila del listado). La consulta al proveedor sale con ese `X-Tenant-Id`: un
   * SuperAdmin que mira otra compañía recibiría 404 con el suyo. Ausente = tenant activo del cliente.
   */
  tenantId?: string;
}

export function PersonIdentityDetailDrawer({
  documentType,
  documentNumber,
  onClose,
  onStatusChanged,
  networkTenantId,
  mandatario = false,
  onVerEnManuales,
  canManage = false,
  reenvio,
  tenantId,
  recargaTick = 0,
  onEditar,
}: PersonIdentityDetailDrawerProps) {
  const esRed = Boolean(networkTenantId);
  const soloConsulta = esRed || mandatario;
  const puedeConsultarProveedor = canManage && !soloConsulta;
  const reconcile = useReconcileIdentity();
  useBloqueoScroll(true);
  /** Consulta al proveedor en vuelo: corta el doble clic del mismo tick y pausa el polling. */
  const inFlightRef = useRef(false);
  const [data, setData] = useState<PersonBiometricValidationsResponse | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const [trackingTick, setTrackingTick] = useState(0);
  /** `null` = la más reciente (así la sigue si llega una nueva mientras el detalle está abierto). */
  const [sesionElegida, setSesionElegida] = useState<string | null>(null);
  const [pestana, setPestana] = useState<PestanaId>('resumen');
  const [esSuperAdmin] = useState(() => isSuperAdmin(decodeJwtPayload(getToken())));
  const failedRef = useRef(false);
  const allTerminalRef = useRef(false);
  const prevStatusesRef = useRef<string>('');

  /** Recarga el detalle. Devuelve `true` si avisó `onStatusChanged` (algún estado cambió). */
  const load = useCallback(async (): Promise<boolean> => {
    setLoading(true);
    try {
      const res = networkTenantId
        ? await tramitesClient.listNetworkPersonIdentityValidations(networkTenantId, documentType, documentNumber, {
            page: 1,
            pageSize: 50,
            mandatario,
          })
        : await tramitesClient.listPersonBiometricValidations(documentType, documentNumber, {
            page: 1,
            pageSize: 50,
            mandatario,
          });
      failedRef.current = false;
      setError(null);
      setData(res);
      allTerminalRef.current = res.allTerminal;
      setTrackingTick((t) => t + 1);

      const statusKey = res.validations.map((v) => `${v.id}:${v.status}`).join('|');
      const changed = Boolean(prevStatusesRef.current) && prevStatusesRef.current !== statusKey;
      if (changed) onStatusChanged?.();
      prevStatusesRef.current = statusKey;
      return changed;
    } catch (err) {
      failedRef.current = true;
      setError(err instanceof Error ? err.message : 'No se pudo cargar el historial.');
      return false;
    } finally {
      setLoading(false);
    }
  }, [documentType, documentNumber, onStatusChanged, networkTenantId, mandatario]);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- reset al cambiar documento + fetch async
    setData(null);
    setError(null);
    failedRef.current = false;
    allTerminalRef.current = false;
    prevStatusesRef.current = '';
    void load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [documentType, documentNumber]);

  // Algo cambió fuera del detalle (reenvío o edición): se vuelve a pedir sin cerrar el panel.
  useEffect(() => {
    if (recargaTick === 0) return;
    failedRef.current = false;
    // eslint-disable-next-line react-hooks/set-state-in-effect -- fetch async
    void load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [recargaTick]);

  useEffect(() => {
    if (!data || data.allTerminal || failedRef.current) return;
    const id = window.setInterval(() => {
      if (document.visibilityState !== 'visible') return;
      if (failedRef.current || allTerminalRef.current || inFlightRef.current) return;
      void load();
    }, POLL_MS);
    return () => window.clearInterval(id);
  }, [data, load]);

  useEffect(() => {
    function onKey(e: KeyboardEvent) {
      if (e.key === 'Escape') onClose();
    }
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [onClose]);

  /** Más reciente → más antigua. Si falta createdAt (API antigua), se respeta el orden del backend. */
  const validationsDesc = data
    ? (() => {
        const list = [...data.validations];
        const hasCreated = list.some((v) => Boolean(v.createdAt));
        if (!hasCreated) return list;
        return list.sort((a, b) => {
          const ta = a.createdAt ? Date.parse(a.createdAt) : 0;
          const tb = b.createdAt ? Date.parse(b.createdAt) : 0;
          if (tb !== ta) return tb - ta;
          return b.id.localeCompare(a.id);
        });
      })()
    : [];
  const latest = validationsDesc[0] ?? null;
  const sesion = validationsDesc.find((v) => v.id === sesionElegida) ?? latest;
  const esLaUltima = sesion != null && sesion.id === latest?.id;
  const estado = sesion ? estadoDeSesion(sesion) : null;
  const personName = data?.name ?? latest?.name ?? 'Persona';
  const nombreEstado = esLaUltima ? 'Estado de la última validación' : 'Estado de la validación';
  const reconciliables = puedeConsultarProveedor ? validationsDesc.filter(esReconciliable) : [];
  const consultaProveedor = reconciliables.length > 0;
  const ocupado = reconcile.submitting;

  /**
   * «Actualizar estado»: con permiso de gestionar (y fuera de red/mandatario) consulta a Verify las
   * validaciones Kyverum no finales, en secuencia, y luego recarga; si alguna cambió, avisa al listado.
   * Sin candidatas o sin permiso, solo recarga, como siempre.
   */
  const handleActualizar = async () => {
    if (inFlightRef.current) return;
    inFlightRef.current = true;
    try {
      if (!consultaProveedor) {
        reconcile.clearMessage();
        await load();
        return;
      }
      const summary = await reconcile.runMany(
        reconciliables.map((v) => v.id),
        (id) => tramitesClient.reconcileBiometricValidation(id, tenantId),
      );
      // `load()` rearma el polling de 5 s (failedRef = false) si la recarga sale bien.
      const avisado = await load();
      if (summary.updated > 0 && !avisado) onStatusChanged?.();
    } finally {
      inFlightRef.current = false;
    }
  };

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center p-4"
      role="dialog"
      aria-modal="true"
      aria-labelledby="person-identity-process-title"
    >
      <button
        type="button"
        className={`absolute inset-0 ${MODAL_VELO_CLS}`}
        aria-label="Cerrar panel"
        onClick={onClose}
      />
      <div
        className={`${DIALOGO_PANEL} z-10 flex max-h-[90dvh] w-full max-w-5xl flex-col sm:h-[44rem]`}
      >
        <header className="relative mb-3 flex shrink-0 flex-wrap items-center gap-x-3 gap-y-1 border-b border-border py-2 pl-4 pr-14 sm:gap-y-2 sm:py-3 sm:pl-6">
          <div className="min-w-0 flex-1 basis-56">
            <h2
              id="person-identity-process-title"
              className="break-words text-base font-bold leading-tight text-[color:var(--di-heading)] sm:text-lg"
            >
              <span className="sr-only">Historial y tracking de identidad de </span>
              {personName}
            </h2>
            {sesion ? (
              <p className="mt-0.5 break-words text-xs text-muted-foreground">
                {sesion.documentType} {sesion.documentNumber}
                {sesion.email ? ` · ${sesion.email}` : ''}
              </p>
            ) : null}
          </div>
          <div className="flex flex-wrap items-center gap-2 max-sm:-mr-10 max-sm:w-[calc(100%+2.5rem)] max-sm:justify-between">
            {estado ? (
              <StatusBadge label={estado.label} tone={estado.tone} ariaLabel={`${nombreEstado}: ${estado.label}`} wrap />
            ) : null}
            {mandatario ? (
              <StatusBadge label="Mandatario" tone="info" ariaLabel="Validación propia del mandatario" />
            ) : null}
            {soloConsulta ? (
              <StatusBadge label={ETIQUETA_SOLO_CONSULTA} tone="neutral" ariaLabel="Detalle en solo consulta" />
            ) : null}
            <button
              type="button"
              onClick={() => void handleActualizar()}
              disabled={ocupado}
              aria-busy={ocupado}
              className={buttonClass({ variant: 'ghost', size: 'sm' })}
              aria-label={consultaProveedor ? 'Actualizar estado consultando al proveedor' : 'Actualizar estado'}
            >
              <Icono nombre="reintento" className={`h-3.5 w-3.5 ${loading || ocupado ? 'animate-spin' : ''}`} />
              Actualizar estado
            </button>
          </div>
          <button type="button" onClick={onClose} aria-label="Cerrar proceso" className={MODAL_CERRAR_CLS}>
            <Icono nombre="cerrar" className="h-5 w-5" />
          </button>
        </header>

        <div className="min-h-0 flex-1 space-y-4 overflow-y-auto overscroll-contain px-6 pb-5">
          {loading && !data && !error && (
            <div role="status" aria-live="polite" aria-busy="true" className="space-y-3">
              <span className="sr-only">Cargando proceso…</span>
              <div className="h-4 w-2/3 animate-pulse rounded bg-secondary" />
              <div className="h-24 w-full animate-pulse rounded-xl bg-secondary" />
              <div className="h-32 w-full animate-pulse rounded-xl bg-secondary" />
            </div>
          )}

          {error && !data && (
            <div
              className="flex items-start gap-2 rounded-xl border p-3 text-xs"
              style={{ borderColor: 'var(--destructive)', background: 'var(--di-danger-soft)', color: 'var(--destructive)' }}
              role="alert"
            >
              <IconoAviso tipo="error" className="mt-0.5 h-4 w-4 shrink-0" />
              <div>
                <p className="font-semibold">No se pudo cargar el historial.</p>
                <p className="opacity-80">{error}</p>
                <button
                  type="button"
                  onClick={() => void load()}
                  disabled={loading}
                  className="mt-1 font-semibold underline underline-offset-2 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2"
                >
                  Reintentar
                </button>
              </div>
            </div>
          )}

          {reconcile.message && (
            <InlineAlert tone={reconcile.message.tone}>{reconcile.message.text}</InlineAlert>
          )}

          {/* L3 — la recarga falló con datos ya pintados: el refresco automático se cortó (failedRef). */}
          {error && data && (
            <InlineAlert tone="warning" title="No se pudo actualizar el historial.">
              {error} El refresco automático se detuvo; pulsa «Actualizar estado» para reintentar.
            </InlineAlert>
          )}

          {!loading && data && data.validations.length === 0 && (
            <div className="text-center py-10 text-xs opacity-70">
              <Icono nombre="biometria" className="mx-auto h-8 w-8 opacity-30" />
              <p className="mt-2">Sin validaciones para {data.name?.trim() || 'esta persona'}.</p>
            </div>
          )}

          {sesion && (
            <div className="space-y-3 text-xs">
              {validationsDesc.length > 1 ? (
                <label className="flex flex-wrap items-center gap-2 font-semibold text-foreground">
                  Validación
                  <select
                    value={sesion.id}
                    onChange={(e) => setSesionElegida(e.target.value === latest?.id ? null : e.target.value)}
                    className="min-h-11 max-w-full rounded-[9px] border border-border bg-card px-3 text-xs font-medium text-foreground focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-flit-brand"
                  >
                    {validationsDesc.map((v, idx) => (
                      <option key={v.id} value={v.id}>
                        {idx === 0 ? 'Sesión más reciente' : 'Sesión anterior'} · {formatFecha(v.createdAt)} ·{' '}
                        {estadoDeSesion(v).label}
                      </option>
                    ))}
                  </select>
                </label>
              ) : null}
              <SesionDeIdentidad
                key={sesion.id}
                validation={sesion}
                pestana={pestana}
                onPestana={setPestana}
                trackingTick={trackingTick}
                soloConsulta={soloConsulta}
                mandatario={mandatario}
                red={esRed}
                esSuperAdmin={esSuperAdmin}
                tenantId={tenantId}
                onManualChanged={() => {
                  void load();
                  // La lista de abajo y el contador de «Validaciones manuales» se actualizan al instante.
                  onStatusChanged?.();
                }}
                onVerEnManuales={onVerEnManuales}
                reenviar={esLaUltima ? reenvioDeLaSesion(sesion, reenvio) : undefined}
                onVerLaMasReciente={esLaUltima ? undefined : () => setSesionElegida(null)}
                tramites={tramitesDeValidaciones(validationsDesc)}
                onEditar={
                  esLaUltima && onEditar && !sesion.procedureInstanceId && admiteEdicionDeDatos(sesion)
                    ? () => onEditar(sesion)
                    : undefined
                }
              />
            </div>
          )}
        </div>
      </div>
    </div>
  );
}

/** Bug #15279 — aprobada, ya vencida (por tiempo o por un administrador) y sin trámite. */
export function identidadVencidaSinTramite(v: BiometricValidation): boolean {
  if (v.status !== 'aprobado' || v.procedureInstanceId) return false;
  return Boolean(
    v.vencidaPorAdminAt || v.identidadVencida || (v.vigenciaHasta && Date.parse(v.vigenciaHasta) < Date.now()),
  );
}

/**
 * «Reenviar» de la sesión más reciente. Mismo criterio que el menú de Acciones de la lista (`modoReenvio`): no
 * aplica si ya está aprobada, si es del flujo manual (tiene su propio «Regenerar enlace») ni a un trámite
 * pendiente sin el permiso administrativo.
 */
function reenvioDeLaSesion(
  v: BiometricValidation,
  reenvio: PersonIdentityDetailDrawerProps['reenvio'],
): { onClick: () => void; disabledReason?: string | null; etiqueta?: string } | undefined {
  if (!reenvio) return undefined;
  // Bug #15279 — identidad vencida con el trámite sin firma (mismo permiso que el reenvío del trámite).
  if (v.puedeRevalidar && v.procedureInstanceId && reenvio.canAdminReenviar) {
    return { onClick: () => reenvio.onReenviar(v), disabledReason: null, etiqueta: 'Reenviar validación' };
  }
  // Vencida y sin trámite: se reenvía (por dentro nace una validación nueva con los mismos datos).
  if (identidadVencidaSinTramite(v)) {
    return { onClick: () => reenvio.onReenviar(v), disabledReason: null, etiqueta: 'Reenviar validación' };
  }
  if (v.provider === 'manual') return undefined;
  const modo = modoReenvio(
    { status: v.status, expired: v.expired, esTramite: Boolean(v.procedureInstanceId) },
    reenvio.canAdminReenviar,
  );
  if (!modo) return undefined;
  const disabledReason =
    modo === 'standalone'
      ? (reenvio.motivoBloqueo?.(v) ?? null)
      : modo === 'retry' && !v.partyRole
        ? 'No identifica la parte del trámite: hazlo desde el trámite.'
        : null;
  return { onClick: () => reenvio.onReenviar(v), disabledReason };
}

function SesionDeIdentidad({
  validation: v,
  pestana,
  onPestana,
  trackingTick,
  soloConsulta,
  mandatario,
  red,
  esSuperAdmin,
  tenantId,
  onManualChanged,
  onVerEnManuales,
  reenviar,
  onVerLaMasReciente,
  tramites,
  onEditar,
}: {
  validation: BiometricValidation;
  pestana: PestanaId;
  onPestana: (id: PestanaId) => void;
  trackingTick: number;
  /** HU #12709 — persona de una compañía hija vista por la cabeza (o mandatario): sin acciones ni enlaces. */
  soloConsulta: boolean;
  mandatario: boolean;
  /** Persona de una compañía hija: la bitácora se lee por la ruta de red (el mandatario es solo consulta, no red). */
  red: boolean;
  esSuperAdmin: boolean;
  /** Compañía de la persona: el enlace a los trámites asociados lleva `?t=` para el Super Admin. */
  tenantId?: string;
  /** HU #13288 — recarga el detalle tras activar el flujo manual o regenerar el enlace. */
  onManualChanged: () => void;
  onVerEnManuales?: (validationId: string) => void;
  /** «Reenviar validación» (solo la sesión más reciente lo recibe). */
  reenviar?: { onClick: () => void; disabledReason?: string | null; etiqueta?: string };
  /** Solo en una sesión anterior: lleva a la más reciente. */
  onVerLaMasReciente?: () => void;
  /** Bug #15314 — todos los trámites de la identidad (puede haber varios). */
  tramites: ReturnType<typeof tramitesDeValidaciones>;
  onEditar?: () => void;
}) {
  // Rechazada del flujo manual: el motivo que eligió el Super Admin (etiqueta homologada); Kyverum/mock, el texto de siempre.
  const motivoManual =
    v.status === 'rechazado' && v.provider === 'manual' ? etiquetaMotivoRechazoManual(v.rejectionReasonCode) : null;
  const motivoRechazo = motivoManual ?? v.rejectionReason;

  const associated = buildAssociatedProcedures({
    instanceId: v.procedureInstanceId,
    referenceNumber: v.referenceNumber,
    modalidad: v.modalidad,
    status: v.procedureStatus,
    linkedProcedures: v.linkedProcedures,
  });

  const gestiona = !soloConsulta && esSuperAdmin;
  const respuesta = respuestaDeValidacion(v, {
    enviarEnlace: !soloConsulta && Boolean(reenviar) && !reenviar?.disabledReason,
    revalidar: !soloConsulta && Boolean(v.puedeRevalidar && reenviar?.etiqueta),
    validacionManual: gestiona && puedeActivarFlujoManual(v),
    regenerarEnlace: gestiona && esperaCapturaManual(v),
    revisar: gestiona && Boolean(onVerEnManuales) && tieneDetalleManual(v),
  });

  // Aprobada con fecha de fin: el contador de vigencia reemplaza al aviso.
  const vigencia = vigenciaDeIdentidad(v);

  // Bug #15279 — aprobada vencida con una sesión posterior: aquí no hay nada que gestionar.
  const reemplazada =
    Boolean(onVerLaMasReciente) && v.status === 'aprobado' && (vigencia?.estado === 'vencida' || !esAprobadaVigente(v));
  const vencioEn = formatFechaHora(v.vencidaPorAdminAt ?? v.vigenciaHasta, '');

  // Bug #15020 — en el flujo manual, el número que sirve es el de la verificación que hay que cancelar en Verify.
  const anterior = v.provider === 'manual' ? v.kyverumVerificationIdPrevious : null;
  const numeroVerify = anterior || v.kyverumVerificationId;
  const enviado = v.status !== 'pendiente_envio' && v.status !== 'error_envio';
  const tramite = v.referenceNumber ?? (v.procedureInstanceId ? null : mandatario ? 'Sin trámite' : 'Sin trámite (prevalidación)');

  const resumen = (
    <div className="space-y-3 text-xs">
      {reemplazada ? (
        <InlineAlert tone="warning" title="La identidad venció" vivo={false}>
          <p>
            {vencioEn ? `La aprobación venció el ${vencioEn}.` : 'La aprobación venció.'} Hay una validación más
            reciente.
          </p>
          <button
            type="button"
            onClick={onVerLaMasReciente}
            className="mt-1 min-h-11 text-xs font-semibold text-flit-brand-ink underline underline-offset-2 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2"
          >
            Ver la más reciente
          </button>
        </InlineAlert>
      ) : vigencia ? (
        <AnilloVigencia
          vigencia={vigencia}
          respuesta={respuesta}
          vencioEn={vencioEn}
        />
      ) : (
        <InlineAlert tone={respuesta.tono} title={respuesta.titulo} vivo={false}>
          {respuesta.texto}
        </InlineAlert>
      )}

      {v.status === 'rechazado' && motivoRechazo && (
        <p
          className="rounded-xl px-3 py-2"
          style={{ background: 'var(--di-danger-soft)', color: 'var(--destructive)' }}
        >
          Motivo del rechazo: {motivoRechazo}
        </p>
      )}

      {v.ultimoIntentoMotivo && !isTerminal(v) && (
        <div
          className="rounded-xl p-3"
          style={{
            background: 'var(--di-warning-soft)',
            border: '1px solid color-mix(in srgb, var(--di-warning) 30%, transparent)',
            color: 'var(--di-warning)',
          }}
          role="status"
          aria-live="polite"
        >
          <span className="font-semibold">
            Intento {v.intentos} de {v.maxIntentos} no pasó.
          </span>{' '}
          {v.ultimoIntentoMotivo}{' '}
          {v.maxIntentos - v.intentos > 0
            ? `Quedan ${v.maxIntentos - v.intentos} intento(s) en el móvil.`
            : 'No quedan intentos: el estado pasará a Rechazado al confirmarse.'}
        </div>
      )}

      {!soloConsulta && !(reemplazada && v.provider !== 'manual') && (
        <IdentityManualFlowActions
          validation={v}
          onChanged={onManualChanged}
          onVerEnManuales={onVerEnManuales}
          reenviar={reenviar}
        />
      )}

      {!soloConsulta && v.procedureInstanceId ? (
        <InlineAlert tone="info" title="Los datos se corrigen desde el trámite" vivo={false}>
          Para cambiar nombre, correo o teléfono, edita los datos de la persona en el trámite. Si el trámite ya no se
          puede editar, hay que devolverlo a subsanación.
        </InlineAlert>
      ) : null}

      {/* AB#15144 — la lista va fuera del aviso: con varios trámites lo convertía en un bloque enorme. */}
      {!soloConsulta && v.procedureInstanceId ? (
        <AssociatedProceduresList
          procedures={tramites}
          ariaLabel="Trámites donde se corrigen los datos"
          tenantId={tenantId}
          currentId={v.procedureInstanceId}
        />
      ) : null}

      {!soloConsulta && onEditar ? (
        <div className="flex flex-wrap items-center gap-2">
          <button type="button" onClick={onEditar} className={buttonClass({ variant: 'secondary', size: 'sm' })}>
            Editar datos
          </button>
          {tramites.length > 0 ? (
            <p className="min-w-0 flex-1 basis-56 text-muted-foreground">
              Cambia solo esta validación sin trámite. En{' '}
              {tramites.map((t) => t.referenceNumber).join(', ')} los datos se corrigen desde cada trámite.
            </p>
          ) : null}
        </div>
      ) : null}

      {/* HU #14303 — carta de la validación manual aprobada; con trámite por instancia, sin trámite por validación. */}
      {!soloConsulta && v.provider === 'manual' ? (
        <CertificadoIdentidadAccion validation={v} instanceId={v.procedureInstanceId} />
      ) : null}

      <dl className="grid gap-3 rounded-xl border border-border px-3 py-3 sm:grid-cols-3">
        {v.createdAt ? <Dato label={enviado ? 'Enviado' : 'Registrado'}>{formatFecha(v.createdAt)}</Dato> : null}
        {tramite ? <Dato label="Trámite">{tramite}</Dato> : null}
        {/* El flujo manual no tiene contador de intentos del proveedor (los reenvíos están en el historial). */}
        {v.provider !== 'manual' && v.maxIntentos > 0 ? (
          <Dato label="Intentos con este enlace">
            {v.intentos} de {v.maxIntentos}
          </Dato>
        ) : null}
        {v.score != null ? <Dato label="Score biométrico">{v.score}</Dato> : null}
        {v.validatedAt ? <Dato label="Fecha aprobación">{formatFecha(v.validatedAt)}</Dato> : null}
        {puedeVerOrigenAprobacion(v.approvalOrigin) && v.approvalOrigin ? (
          <div className="min-w-0">
            <dt className="text-xs font-semibold uppercase tracking-wide opacity-70">Origen de la aprobación</dt>
            <dd className="mt-1">
              <ApprovalOriginChip origin={v.approvalOrigin} />
            </dd>
          </div>
        ) : null}
      </dl>

      {numeroVerify ? (
        <div className="grid gap-3 rounded-xl border border-border px-3 py-3 sm:grid-cols-2">
          <CopiableIdStat
            label="Número para buscarla en Verify"
            descripcion={anterior ? 'Validación anterior de Verify, cancelada al pasar al flujo manual.' : undefined}
            value={numeroVerify}
          />
          {/* Referencia que FLIT le envió a Kyverum al crear la validación (`externalRef`): el id del trámite. */}
          {v.kyverumVerificationId && v.procedureInstanceId ? (
            <CopiableIdStat
              label="Referencia en Verify"
              descripcion="ID del trámite que FLIT envió a Verify."
              value={v.procedureInstanceId}
            />
          ) : null}
        </div>
      ) : null}

      {/* HU #14952 — capturas del certificado (rostro, anverso, reverso y firma): solo Super Admin y solo aprobada. */}
      {v.status === 'aprobado' ? <CapturasIdentidadSuperAdmin validationId={v.id} tenantId={tenantId} /> : null}

      {associated.length > 0 && (soloConsulta || !v.procedureInstanceId) && (
        <AssociatedProceduresList procedures={associated} collapsible linkable={!soloConsulta} tenantId={tenantId} />
      )}

      <div className="rounded-xl border border-border p-3">
        <IdentidadTrackingTimeline
          validation={v}
          refreshKey={trackingTick}
          network={red}
          titulo="Tracking de la validación"
          subtitulo="Historial del proceso, del más reciente al más antiguo."
        />
      </div>
    </div>
  );

  const pestanas: SectionTab<PestanaId>[] = [
    { id: 'resumen', label: 'Resumen', content: resumen },
  ];
  // Bug #15224 — lo que pasó entre FLIT y Verify: solo para el Super Admin de FLIT y fuera de la vista de red.
  if (esSuperAdmin && !red) {
    pestanas.push({
      id: 'soporte',
      label: 'Soporte',
      content: <SoporteFlitVerify validationId={v.id} tenantId={tenantId} refreshKey={trackingTick} />,
    });
  }

  // Con una sola sección no hay nada que escoger.
  if (pestanas.length === 1) return resumen;

  return (
    <div className="[&_[role=tab]]:min-h-11">
      <SectionTabs
        tabs={pestanas}
        active={pestanas.some((p) => p.id === pestana) ? pestana : 'resumen'}
        onChange={onPestana}
        ariaLabel="Detalle de la validación"
      />
    </div>
  );
}

/**
 * Número de la verificación en Kyverum Verify (soporte con el proveedor), con botón de copiar. Quien lo usa no lo
 * monta sin valor. Solo lectura: se ve también en solo consulta (red / mandatario).
 */
function CopiableIdStat({ label, descripcion, value }: { label: string; descripcion?: string; value: string }) {
  const [copied, setCopied] = useState(false);
  const id = value.trim();

  useEffect(() => {
    if (!copied) return;
    const t = setTimeout(() => setCopied(false), 2000);
    return () => clearTimeout(t);
  }, [copied]);

  const copy = async () => {
    try {
      await navigator.clipboard?.writeText(id);
      setCopied(true);
    } catch {
      /* clipboard no disponible: el valor sigue siendo seleccionable */
    }
  };

  return (
    <div className="min-w-0">
      <p className="text-xs font-semibold uppercase tracking-wide opacity-70">{label}</p>
      <div className="mt-1 flex items-start gap-1.5">
        <span
          className="min-w-0 select-all break-all font-mono text-[13px] font-semibold"
          style={{ color: 'var(--di-action)' }}
        >
          {id}
        </span>
        <button
          type="button"
          onClick={() => void copy()}
          aria-label={`Copiar ${label}`}
          title={`Copiar ${label}`}
          className="grid h-8 w-8 shrink-0 place-items-center rounded-full border hover:bg-[var(--badge-info-bg)] focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-flit-brand"
          style={{ borderColor: 'var(--di-action)', color: 'var(--di-action)' }}
        >
          {copied ? <Icono nombre="check" className="h-3 w-3" /> : <Icono nombre="copiar" className="h-3 w-3" />}
        </button>
      </div>
      <span role="status" aria-live="polite" className="text-[11px] font-semibold" style={{ color: 'var(--foreground)' }}>
        {copied ? 'Copiado' : ''}
      </span>
      {descripcion ? <p className="mt-1 text-xs leading-snug text-muted-foreground">{descripcion}</p> : null}
    </div>
  );
}

function Dato({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div className="min-w-0">
      <dt className="text-xs font-semibold uppercase tracking-wide opacity-70">{label}</dt>
      <dd className="mt-0.5 break-words text-[13px] font-semibold text-foreground">{children}</dd>
    </div>
  );
}
