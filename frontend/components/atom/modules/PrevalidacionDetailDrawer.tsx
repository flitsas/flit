'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { Hash } from "lucide-react";
import { Icono } from "@flit/ui/Icono";
import { iconoComo } from "@flit/ui/iconoComo";
import { Modal } from '@/components/atom/Modal';
import { MODAL_CABECERA_CLS, MODAL_CERRAR_CLS, MODAL_TITULO_CLS } from '@flit/ui/Modal';
import { tramitesClient } from '@/lib/api/tramites-client';
import { StatusBadge, type StatusTone } from '@/components/atom/StatusBadge';
import { IdentityValidationTrackingPanel } from '@/components/atom/IdentityValidationTrackingPanel';
import {
  AssociatedProceduresList,
  buildAssociatedProcedures,
} from '@/components/atom/modules/AssociatedProceduresList';
import { ApprovalOriginChip, puedeVerOrigenAprobacion } from '@/components/atom/modules/ApprovalOriginChip';
import { CertificadoIdentidadAccion } from '@/components/atom/modules/CertificadoIdentidadAccion';
import { CapturasIdentidadSuperAdmin } from '@/components/atom/modules/CapturasIdentidadSuperAdmin';
import { IdentityInfoTile } from '@/components/atom/modules/IdentityInfoTile';
import { MANUAL_ESTADO_META } from '@/lib/identity/manual-flow';
import type { BiometricEstado, BiometricValidation } from '@/lib/api/types/procedure-runtime';

import { formatFechaHora } from '@/lib/format/date';
import {
  DIALOGO_FRANJA_CIRCULO,
} from '@/components/operacion/dialogo-propio';
import { IconoAviso } from "@flit/ui/IconoAviso";
/**

 * Panel lateral derecho de proceso de identidad (CF-06/CF-07), mismo patrón que Reportes /
 * OtSidePanel. Se abre desde "Proceso" en la fila (tabla compacta); no embebe tracking bajo cada registro.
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

function formatFecha(iso: string | null | undefined): string {
  if (!iso) return '—';
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  return formatFechaHora(d);
}

export interface PrevalidacionDetailDrawerProps {
  validationId: string;
  onClose: () => void;
  onStatusChanged?: () => void;
  /** Título del panel (prevalidación vs validación del módulo transversal). */
  title?: string;
  /** Compañía del registro: el enlace al trámite lleva `?t=` para el Super Admin. Ausente = sin `?t=`. */
  tenantId?: string;
}

export function PrevalidacionDetailDrawer({
  validationId,
  onClose,
  onStatusChanged,
  title = 'Proceso de validación',
  tenantId,
}: PrevalidacionDetailDrawerProps) {
  const [detail, setDetail] = useState<BiometricValidation | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const failedRef = useRef(false);
  const lastStatusRef = useRef<string | null>(null);
  const [trackingTick, setTrackingTick] = useState(0);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const res = await tramitesClient.getPrevalidacionDetail(validationId);
      setDetail(res);
      setError(null);
      failedRef.current = false;
      setTrackingTick((t) => t + 1);
      if (lastStatusRef.current && lastStatusRef.current !== res.status) {
        onStatusChanged?.();
      }
      lastStatusRef.current = res.status;
    } catch (err) {
      setError(err instanceof Error ? err.message : 'No se pudo cargar el proceso de la validación.');
      setDetail(null);
      failedRef.current = true;
    } finally {
      setLoading(false);
    }
  }, [validationId, onStatusChanged]);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- reset al cambiar validationId + fetch async
    setDetail(null);
    setError(null);
    failedRef.current = false;
    lastStatusRef.current = null;
    void load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [validationId]);

  useEffect(() => {
    if (!detail || isTerminal(detail) || failedRef.current) return;
    const tick = () => {
      if (document.hidden) return;
      void load();
    };
    const timer = setInterval(tick, POLL_MS);
    return () => clearInterval(timer);
  }, [detail, load]);

  const meta = detail ? (ESTADO_META[detail.status] ?? ESTADO_META.enviado) : null;
  const awaiting =
    detail != null &&
    !isTerminal(detail) &&
    (detail.status === 'en_proceso' || detail.status === 'enviado' || detail.status === 'pendiente_envio');

  return (
    <Modal
      open
      title={title}
      onClose={onClose}
      size="lg"
      zClassName="z-50"
      header={({ titleId }) => (
        // Franja del Modal (homologación #14507): el encabezado propio sale a sangre del margen del panel.
        <div className={`${MODAL_CABECERA_CLS} -mx-4 -mt-4 sm:-mx-6 sm:-mt-6`}>
          <span aria-hidden="true" className={DIALOGO_FRANJA_CIRCULO} />
          <div className="flex min-w-0 max-w-full flex-col items-center gap-2">
            <span aria-hidden className="contents">
              <Icono nombre="biometria" disco size={52} />
            </span>
            <h2 id={titleId} className={`${MODAL_TITULO_CLS} truncate`}>
              {title}
            </h2>
          </div>
          <button
            type="button"
            onClick={onClose}
            aria-label="Cerrar proceso"
            className={MODAL_CERRAR_CLS}
          >
            <Icono nombre="cerrar" className="h-5 w-5" />
          </button>
        </div>
      )}
    >
        <div className="space-y-4">
          {loading && !detail && !error && (
            <div role="status" aria-live="polite" aria-busy="true" className="space-y-3">
              <span className="sr-only">Cargando proceso…</span>
              <div className="h-4 w-2/3 animate-pulse rounded bg-secondary" />
              <div className="h-24 w-full animate-pulse rounded-xl bg-secondary" />
            </div>
          )}

          {error && !detail && (
            <div
              className="flex items-start gap-2 rounded-xl border p-3 text-xs"
              style={{ borderColor: 'var(--destructive)', background: 'var(--di-danger-soft)', color: 'var(--destructive)' }}
              role="alert"
            >
              <IconoAviso tipo="error" className="mt-0.5 h-4 w-4 shrink-0" />
              <div>
                <p className="font-semibold">No se pudo cargar el proceso.</p>
                <p className="opacity-80">{error}</p>
              </div>
            </div>
          )}

          {detail && meta && (
            <div className="space-y-4 text-xs">
              <div className="flex flex-wrap items-center justify-between gap-2">
                {awaiting ? (
                  <div className="flex items-center gap-2">
                    <Icono nombre="reintento" className="h-3.5 w-3.5 animate-spin" style={{ color: 'var(--di-action)' }} />
                    <p className="text-xs font-semibold" style={{ color: 'var(--di-action)' }}>
                      Esperando validación de {detail.name}
                    </p>
                  </div>
                ) : (
                  <p className="text-sm font-semibold text-foreground">{detail.name}</p>
                )}
                <StatusBadge label={meta.label} tone={meta.tone} ariaLabel={`Estado: ${meta.label}`} wrap />
              </div>

              {/* Campos con iconos — lectura rápida, sin tabla densa */}
              <div className="grid gap-2 sm:grid-cols-2">
                <IdentityInfoTile icon={iconoComo("persona")} label="Persona" value={detail.name} />
                <IdentityInfoTile
                  icon={iconoComo("documento")}
                  label="Documento"
                  value={`${detail.documentType} ${detail.documentNumber}`}
                  mono
                />
                <IdentityInfoTile icon={iconoComo("correo")} label="Correo" value={detail.email || '—'} />
                <IdentityInfoTile
                  icon={Hash}
                  label="Intentos Kyverum"
                  value={`${detail.intentos} / ${detail.maxIntentos}`}
                />
                <IdentityInfoTile icon={iconoComo("calendario")} label="Enlace vigente hasta" value={detail.expired ? 'Vencido' : formatFecha(detail.expiresAt)} />
                <IdentityInfoTile
                  icon={iconoComo("escudo")}
                  label="Score"
                  value={detail.score != null ? String(detail.score) : '—'}
                />
                {puedeVerOrigenAprobacion(detail.approvalOrigin) && detail.approvalOrigin ? (
                  <div className="flex items-start gap-2.5 rounded-xl border px-3 py-2.5">
                    <div className="min-w-0">
                      <p className="text-[10px] font-semibold uppercase tracking-wide opacity-55">Origen de la aprobación</p>
                      <div className="mt-1">
                        <ApprovalOriginChip origin={detail.approvalOrigin} />
                      </div>
                    </div>
                  </div>
                ) : null}
              </div>

              {/* HU #11069 — trámites asociados a la VID (enlace, id, tipo). */}
              {(() => {
                const associated = buildAssociatedProcedures({
                  instanceId: detail.procedureInstanceId,
                  referenceNumber: detail.referenceNumber,
                  modalidad: detail.modalidad,
                  linkedProcedures: detail.linkedProcedures,
                });
                return associated.length > 0 ? (
                  <AssociatedProceduresList procedures={associated} collapsible tenantId={tenantId} />
                ) : null;
              })()}

              {detail.provider === 'manual' && !detail.procedureInstanceId ? (
                <CertificadoIdentidadAccion validation={detail} />
              ) : null}

              {detail.status === 'rechazado' && detail.rejectionReason && (
                <p
                  className="rounded-xl px-3 py-2 text-[11px]"
                  style={{ background: 'var(--di-danger-soft)', color: 'var(--destructive)' }}
                >
                  Motivo del rechazo: {detail.rejectionReason}
                </p>
              )}

              {detail.ultimoIntentoMotivo && !isTerminal(detail) && (
                <div
                  className="rounded-xl p-3 text-[11px]"
                  style={{
                    background: 'var(--di-warning-soft)',
                    border: '1px solid color-mix(in srgb, var(--di-warning) 30%, transparent)',
                    color: 'var(--di-warning)',
                  }}
                  role="status"
                  aria-live="polite"
                >
                  <span className="font-semibold">
                    Intento {detail.intentos} de {detail.maxIntentos} no pasó.
                  </span>{' '}
                  {detail.ultimoIntentoMotivo}{' '}
                  {detail.maxIntentos - detail.intentos > 0
                    ? `Quedan ${detail.maxIntentos - detail.intentos} intento(s) en el móvil.`
                    : 'No quedan intentos: el estado pasará a Rechazado al confirmarse.'}
                </div>
              )}

              {/* HU #14952 — capturas del certificado; solo Super Admin (el componente se oculta para otros roles). */}
              <CapturasIdentidadSuperAdmin validationId={detail.id} imagenes={detail.imagenes ?? null} />

              <div className="rounded-xl border p-3">
                <p className="mb-1 text-[11px] font-semibold text-foreground">
                  Tracking del proceso
                </p>
                <p className="mb-2 text-[10px] opacity-60">
                  Etapas, reintentos y fallos registrados por el sistema (se actualiza en vivo).
                </p>
                <IdentityValidationTrackingPanel
                  validationId={detail.id}
                  refreshKey={trackingTick}
                  defaultOpen
                />
              </div>
            </div>
          )}
        </div>
    </Modal>
  );
}
