"use client";

import { etiquetaKit } from "@flit/ui/StatusBadge";
import { useCallback, useEffect, useId, useRef, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { tramitesClient } from "@/lib/api/tramites-client";
import { StatusBadge, type StatusTone } from "@/components/atom/StatusBadge";
import {
  ApprovalOriginChip,
  puedeVerOrigenAprobacion,
} from "@/components/atom/modules/ApprovalOriginChip";
import { IdentidadTrackingTimeline } from "@/components/atom/modules/IdentidadTrackingTimeline";
import {
  AssociatedProceduresList,
  buildAssociatedProcedures,
} from "@/components/atom/modules/AssociatedProceduresList";
import { IdentityManualFlowActions } from "@/components/atom/modules/IdentityManualFlowActions";
import { MANUAL_ESTADO_META } from "@/lib/identity/manual-flow";
import { modoReenvio } from "@/lib/identity/reenvio-validacion";
import { CertificadoIdentidadAccion } from "@/components/atom/modules/CertificadoIdentidadAccion";
import { CapturasIdentidadSuperAdmin } from "@/components/atom/modules/CapturasIdentidadSuperAdmin";
import { etiquetaMotivoRechazoManual } from "@/lib/identidad/motivos-rechazo-manual";
import { ETIQUETA_SOLO_CONSULTA } from "@/lib/tramites/network-scope";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { useReconcileIdentity } from "@/hooks/useReconcileIdentity";
import type {
  BiometricEstado,
  BiometricValidation,
  PersonBiometricValidationsResponse,
} from "@/lib/api/types/procedure-runtime";

import { formatFechaHora } from "@/lib/format/date";
import { buttonClass } from "@flit/ui/Button";
import { DIALOGO_FRANJA_CIRCULO, DIALOGO_PANEL } from "@/components/operacion/dialogo-propio";
import {
  MODAL_CABECERA_CLS,
  MODAL_CERRAR_CLS,
  MODAL_TITULO_CLS,
  MODAL_VELO_CLS,
} from "@flit/ui/Modal";
import { IconoAviso } from "@flit/ui/IconoAviso";
import { useBloqueoScroll } from "@flit/ui/useBloqueoScroll";
/**

 * Detalle multi-validación por persona (HU #11273 / CF-06 / ADR-0040).
 * Cabecera personal = mismo diseño que PrevalidacionDetailDrawer (develop).
 * Debajo: acordeón con un ítem por validación (Intentos, Score, Trámites, Tracking).
 */

const ESTADO_META: Record<BiometricEstado, { label: string; tone: StatusTone }> = {
  enviado: { label: "Enviado", tone: "info" },
  en_proceso: { label: "En proceso", tone: "warning" },
  aprobado: { label: "Aprobado", tone: "success" },
  rechazado: { label: "Rechazado", tone: "danger" },
  expirado: { label: "Expirado", tone: "warning" },
  pendiente_envio: { label: "Pendiente de envío", tone: "info" },
  error_envio: { label: "Error de envío", tone: "danger" },
  ...MANUAL_ESTADO_META,
};

const POLL_MS = 5000;

function isTerminal(v: BiometricValidation): boolean {
  return (
    v.status === "aprobado" || v.status === "rechazado" || v.status === "expirado" || v.expired
  );
}

/**
 * Estados en vuelo que el proveedor aún puede resolver (los que se le consultan desde «Actualizar estado»).
 * `pendiente_envio` NO entra: aún no salió al proveedor (sin id de Verify) y el backend respondería 409.
 */
const ESTADOS_RECONCILIABLES: ReadonlySet<BiometricEstado> = new Set(["enviado", "en_proceso"]);

/** Validación Kyverum no final: candidata a consultar al proveedor. */
function esReconciliable(v: BiometricValidation): boolean {
  return v.provider === "kyverum" && !isTerminal(v) && ESTADOS_RECONCILIABLES.has(v.status);
}

function formatFecha(iso: string | null | undefined): string {
  if (!iso) return "—";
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
  const failedRef = useRef(false);
  const allTerminalRef = useRef(false);
  const prevStatusesRef = useRef<string>("");

  /** Recarga el detalle. Devuelve `true` si avisó `onStatusChanged` (algún estado cambió). */
  const load = useCallback(async (): Promise<boolean> => {
    setLoading(true);
    try {
      const res = networkTenantId
        ? await tramitesClient.listNetworkPersonIdentityValidations(
            networkTenantId,
            documentType,
            documentNumber,
            {
              page: 1,
              pageSize: 50,
              mandatario,
            },
          )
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

      const statusKey = res.validations.map((v) => `${v.id}:${v.status}`).join("|");
      const changed = Boolean(prevStatusesRef.current) && prevStatusesRef.current !== statusKey;
      if (changed) onStatusChanged?.();
      prevStatusesRef.current = statusKey;
      return changed;
    } catch (err) {
      failedRef.current = true;
      setError(err instanceof Error ? err.message : "No se pudo cargar el historial.");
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
    prevStatusesRef.current = "";
    void load();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [documentType, documentNumber]);

  useEffect(() => {
    if (!data || data.allTerminal || failedRef.current) return;
    const id = window.setInterval(() => {
      if (document.visibilityState !== "visible") return;
      if (failedRef.current || allTerminalRef.current || inFlightRef.current) return;
      void load();
    }, POLL_MS);
    return () => window.clearInterval(id);
  }, [data, load]);

  useEffect(() => {
    function onKey(e: KeyboardEvent) {
      if (e.key === "Escape") onClose();
    }
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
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
  const latestMeta = latest ? (ESTADO_META[latest.status] ?? ESTADO_META.enviado) : null;
  const awaiting =
    latest != null &&
    !isTerminal(latest) &&
    (latest.status === "en_proceso" ||
      latest.status === "enviado" ||
      latest.status === "pendiente_envio");
  const personName = data?.name ?? latest?.name ?? "Persona";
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
      <div className={`${DIALOGO_PANEL} z-10 flex max-h-[90dvh] w-full max-w-5xl flex-col`}>
        <header className={`${MODAL_CABECERA_CLS} mb-4`}>
          <span aria-hidden="true" className={DIALOGO_FRANJA_CIRCULO} />
          <Icono nombre="identidad" disco size={52} />
          <h2 id="person-identity-process-title" className={`${MODAL_TITULO_CLS} truncate`}>
            Historial y tracking de identidad
          </h2>
          {mandatario ? (
            <span className="relative z-[1] inline-flex rounded-full bg-[var(--di-surface-elevated)]">
              <StatusBadge
                label="Mandatario"
                tone="info"
                ariaLabel="Validación propia del mandatario"
              />
            </span>
          ) : null}
          {soloConsulta ? (
            <span className="relative z-[1] inline-flex rounded-full bg-[var(--di-surface-elevated)]">
              <StatusBadge
                label={ETIQUETA_SOLO_CONSULTA}
                tone="neutral"
                ariaLabel="Detalle en solo consulta"
              />
            </span>
          ) : null}
          <div className="flex items-center gap-2 shrink-0">
            <button
              type="button"
              onClick={() => void handleActualizar()}
              disabled={ocupado}
              aria-busy={ocupado}
              className={buttonClass({ size: "sm" })}
              aria-label={
                consultaProveedor
                  ? "Actualizar estado consultando al proveedor"
                  : "Actualizar estado"
              }
            >
              <Icono
                nombre="reintento"
                className={`h-3.5 w-3.5 ${loading || ocupado ? "animate-spin" : ""}`}
              />
              Actualizar estado
            </button>
            <button
              type="button"
              onClick={onClose}
              aria-label="Cerrar proceso"
              className={MODAL_CERRAR_CLS}
            >
              <Icono nombre="cerrar" className="h-5 w-5" />
            </button>
          </div>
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
              style={{
                borderColor: "var(--destructive)",
                background: "var(--di-danger-soft)",
                color: "var(--destructive)",
              }}
              role="alert"
            >
              <IconoAviso tipo="error" className="mt-0.5 h-4 w-4 shrink-0" />
              <div>
                <p className="font-semibold">No se pudo cargar el historial.</p>
                <p className="opacity-80">{error}</p>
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
              <p className="mt-2">Sin validaciones para este documento.</p>
            </div>
          )}

          {data && latest && latestMeta && (
            <div className="space-y-4 text-xs">
              <div
                className="rounded-xl border bg-card px-4 py-3"
                style={{ borderColor: "var(--border)" }}
              >
                <div className="flex flex-wrap items-center gap-2">
                  {awaiting ? (
                    <div className="flex min-w-0 items-center gap-2">
                      <Icono
                        nombre="reintento"
                        className="h-3.5 w-3.5 animate-spin"
                        style={{ color: "var(--di-action)" }}
                      />
                      <p className="text-xs font-semibold" style={{ color: "var(--di-action)" }}>
                        Esperando validación de {personName}
                      </p>
                    </div>
                  ) : (
                    <p className="text-[15px] font-bold uppercase tracking-wide text-foreground">
                      {personName}
                    </p>
                  )}
                  <span {...etiquetaKit("info", { className: "font-mono" })}>
                    {latest.documentType} {latest.documentNumber}
                  </span>
                  <StatusBadge
                    label={latestMeta.label}
                    tone={latestMeta.tone}
                    ariaLabel={`Estado de la última validación: ${latestMeta.label}`}
                    wrap
                  />
                </div>
                <p className="mt-1 text-[12px]" style={{ color: "var(--muted-foreground)" }}>
                  {latest.email || "—"}
                </p>
              </div>

              {/* Acordeón: un ítem por validación (más reciente → más antigua) */}
              <div
                className="space-y-2"
                role="list"
                aria-label="Historial de validaciones de identidad, de la más reciente a la más antigua"
              >
                {validationsDesc.map((v, idx) => (
                  <ValidationAccordionItem
                    key={v.id}
                    validation={v}
                    index={idx}
                    total={validationsDesc.length}
                    defaultOpen={idx === 0}
                    trackingTick={trackingTick}
                    soloConsulta={soloConsulta}
                    red={esRed}
                    tenantId={tenantId}
                    onManualChanged={() => {
                      void load();
                      // La lista de abajo y el contador de «Validaciones manuales» se actualizan al instante.
                      onStatusChanged?.();
                    }}
                    onVerEnManuales={onVerEnManuales}
                    reenviar={idx === 0 ? reenvioDeLaSesion(v, reenvio) : undefined}
                  />
                ))}
              </div>
            </div>
          )}
        </div>
      </div>
    </div>
  );
}

/**
 * «Reenviar» de la sesión más reciente. Mismo criterio que el menú de Acciones de la lista (`modoReenvio`): no
 * aplica si ya está aprobada, si es del flujo manual (tiene su propio «Regenerar enlace») ni a un trámite
 * pendiente sin el permiso administrativo.
 */
function reenvioDeLaSesion(
  v: BiometricValidation,
  reenvio: PersonIdentityDetailDrawerProps["reenvio"],
): { onClick: () => void; disabledReason?: string | null } | undefined {
  if (!reenvio || v.provider === "manual") return undefined;
  const modo = modoReenvio(
    { status: v.status, expired: v.expired, esTramite: Boolean(v.procedureInstanceId) },
    reenvio.canAdminReenviar,
  );
  if (!modo) return undefined;
  const disabledReason =
    modo === "standalone"
      ? (reenvio.motivoBloqueo?.(v) ?? null)
      : modo === "retry" && !v.partyRole
        ? "No identifica la parte del trámite: hazlo desde el trámite."
        : null;
  return { onClick: () => reenvio.onReenviar(v), disabledReason };
}

function ValidationAccordionItem({
  validation: v,
  index,
  defaultOpen,
  trackingTick,
  soloConsulta = false,
  red = false,
  tenantId,
  onManualChanged,
  onVerEnManuales,
  reenviar,
}: {
  validation: BiometricValidation;
  /** «Reenviar» de esta sesión (solo la más reciente lo recibe). */
  reenviar?: { onClick: () => void; disabledReason?: string | null };
  /** HU #13288 — recarga el detalle tras activar el flujo manual o regenerar el enlace. */
  onManualChanged?: () => void;
  onVerEnManuales?: (validationId: string) => void;
  /** HU #12709 — persona de una compañía hija vista por la cabeza: sin captura ni enlaces a trámites. */
  soloConsulta?: boolean;
  /** Persona de una compañía hija: la bitácora se lee por la ruta de red (el mandatario es solo consulta, no red). */
  red?: boolean;
  /** Compañía de la persona: el enlace a los trámites asociados lleva `?t=` para el Super Admin. */
  tenantId?: string;
  index: number;
  total: number;
  defaultOpen: boolean;
  trackingTick: number;
}) {
  const [open, setOpen] = useState(defaultOpen);
  const panelId = useId();
  // Rechazada del flujo manual: el motivo que eligió el Super Admin (etiqueta homologada); Kyverum/mock, el texto de siempre.
  const motivoManual =
    v.status === "rechazado" && v.provider === "manual"
      ? etiquetaMotivoRechazoManual(v.rejectionReasonCode)
      : null;
  const motivoRechazo = motivoManual ?? v.rejectionReason;
  const title = index === 0 ? "Sesión más reciente" : "Sesión anterior / Histórica";
  const enlaceTone: StatusTone = v.expired ? "warning" : "success";
  const enlaceEstado = v.expired ? "Vencido" : "Vigente";

  const associated = buildAssociatedProcedures({
    instanceId: v.procedureInstanceId,
    referenceNumber: v.referenceNumber,
    modalidad: v.modalidad,
    linkedProcedures: v.linkedProcedures,
  });

  return (
    <div
      className="rounded-xl border overflow-hidden"
      role="listitem"
      style={{ borderColor: "var(--border)" }}
    >
      <button
        type="button"
        className="flex w-full items-center justify-between gap-3 px-4 py-3 text-left hover:bg-[var(--badge-info-bg)] focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-[-2px] focus-visible:outline-flit-brand"
        aria-expanded={open}
        aria-controls={panelId}
        onClick={() => setOpen((o) => !o)}
      >
        <span className="text-[13px] font-semibold text-foreground">{title}</span>
        <Icono
          nombre="abajo"
          className={`h-4 w-4 shrink-0 transition-transform ${open ? "rotate-180" : ""}`}
          style={{ color: "var(--di-action)" }}
        />
      </button>

      {open && (
        <div
          id={panelId}
          className="space-y-3 border-t px-3 py-3"
          style={{ borderColor: "var(--border)" }}
        >
          <div
            className="grid gap-3 rounded-xl border px-3 py-3 sm:grid-cols-3"
            style={{ borderColor: "var(--border)" }}
          >
            <SessionStat
              label="Asociado a trámite"
              value={v.referenceNumber ?? "—"}
              accent={Boolean(v.referenceNumber)}
            />
            <SessionStat label="Fecha de registro" value={formatFecha(v.createdAt)} />
            {/* El flujo manual no tiene contador de intentos del proveedor (los reenvíos están en la bitácora). */}
            {v.provider !== "manual" && (
              <SessionStat
                label={v.provider === "mock" ? "Intentos" : "Intentos Kyverum"}
                value={`${v.intentos} / ${v.maxIntentos}`}
              />
            )}
            <SessionStat label="Estado del enlace" value={enlaceEstado} badgeTone={enlaceTone} />
            <SessionStat label="Score biométrico" value={v.score != null ? String(v.score) : "—"} />
            <SessionStat label="Fecha aprobación" value={formatFecha(v.validatedAt)} />
            <div
              className="grid gap-4 border-t pt-3 sm:col-span-3 sm:grid-cols-2"
              style={{ borderColor: "var(--border)" }}
            >
              <CopiableIdStat
                label="ID de Verify"
                descripcion="Identifica esta validación en Verify. Úsalo para buscarla allá."
                value={v.kyverumVerificationId}
              />
              {/* Referencia que FLIT le envió a Kyverum al crear la validación (`externalRef`): el id del trámite. */}
              <CopiableIdStat
                label="Referencia en Verify"
                descripcion="Es el ID del trámite que FLIT envía a Verify al crear la validación. Sin trámite no hay referencia."
                value={v.kyverumVerificationId ? v.procedureInstanceId : null}
              />
            </div>
            {puedeVerOrigenAprobacion(v.approvalOrigin) && v.approvalOrigin ? (
              <div className="min-w-0">
                <p className="text-xs font-semibold uppercase tracking-wide opacity-70">
                  Origen de la aprobación
                </p>
                <div className="mt-1">
                  <ApprovalOriginChip origin={v.approvalOrigin} />
                </div>
              </div>
            ) : null}
          </div>

          {!soloConsulta && onManualChanged && (
            <IdentityManualFlowActions
              validation={v}
              onChanged={onManualChanged}
              onVerEnManuales={onVerEnManuales}
              reenviar={reenviar}
            />
          )}

          {/* HU #14303 — carta de la validación manual aprobada; con trámite por instancia, sin trámite por validación. */}
          {!soloConsulta && v.provider === "manual" ? (
            <CertificadoIdentidadAccion validation={v} instanceId={v.procedureInstanceId} />
          ) : null}

          {/* HU #14952 — capturas del certificado (rostro, anverso, reverso y firma): solo Super Admin y solo aprobada. */}
          {v.status === "aprobado" ? (
            <CapturasIdentidadSuperAdmin validationId={v.id} tenantId={tenantId} />
          ) : null}

          {associated.length > 0 && (
            <AssociatedProceduresList
              procedures={associated}
              collapsible
              linkable={!soloConsulta}
              tenantId={tenantId}
            />
          )}

          {v.status === "rechazado" && motivoRechazo && (
            <p
              className="rounded-xl px-3 py-2 text-[11px]"
              style={{ background: "var(--di-danger-soft)", color: "var(--destructive)" }}
            >
              Motivo del rechazo: {motivoRechazo}
            </p>
          )}

          {v.ultimoIntentoMotivo && !isTerminal(v) && (
            <div
              className="rounded-xl p-3 text-[11px]"
              style={{
                background: "var(--di-warning-soft)",
                border: "1px solid color-mix(in srgb, var(--di-warning) 30%, transparent)",
                color: "var(--di-warning)",
              }}
              role="status"
              aria-live="polite"
            >
              <span className="font-semibold">
                Intento {v.intentos} de {v.maxIntentos} no pasó.
              </span>{" "}
              {v.ultimoIntentoMotivo}{" "}
              {v.maxIntentos - v.intentos > 0
                ? `Quedan ${v.maxIntentos - v.intentos} intento(s) en el móvil.`
                : "No quedan intentos: el estado pasará a Rechazado al confirmarse."}
            </div>
          )}

          <div className="rounded-xl border p-3" style={{ borderColor: "var(--border)" }}>
            <p className="mb-1 text-[13px] font-semibold text-foreground">
              Tracking de la validación
            </p>
            <p className="mb-3 text-[11px]" style={{ color: "var(--muted-foreground)" }}>
              Historial del proceso, del más reciente al más antiguo.
            </p>
            <IdentidadTrackingTimeline validation={v} refreshKey={trackingTick} network={red} />
          </div>
        </div>
      )}
    </div>
  );
}

/**
 * Ajustes 2026-11-10 — ids de la verificación en Kyverum Verify, para soporte con el proveedor: el «ID de Verify»
 * (el que asigna Kyverum) y la «Referencia» (el id del trámite que FLIT envía al crearla; sin trámite no hay). Solo
 * lectura: se ven también en solo consulta (red / mandatario). Sin valor → «—» y sin botón.
 */
function CopiableIdStat({
  label,
  descripcion,
  value,
}: {
  label: string;
  /** Qué es este id y para qué sirve: soporte lo lee en pantalla, sin tener que preguntar. */
  descripcion: string;
  value?: string | null;
}) {
  const [copied, setCopied] = useState(false);
  const id = value?.trim() ?? "";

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
      {id ? (
        <div className="mt-1 flex items-start gap-1.5">
          <span
            className="min-w-0 select-all break-all font-mono text-[13px] font-semibold"
            style={{ color: "var(--di-action)" }}
          >
            {id}
          </span>
          <button
            type="button"
            onClick={() => void copy()}
            aria-label={`Copiar ${label}`}
            title={`Copiar ${label}`}
            className="grid h-6 w-6 shrink-0 place-items-center rounded-full border hover:bg-[var(--badge-info-bg)] focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-flit-brand"
            style={{ borderColor: "var(--di-action)", color: "var(--di-action)" }}
          >
            {copied ? (
              <Icono nombre="check" className="h-3 w-3" />
            ) : (
              <Icono nombre="copiar" className="h-3 w-3" />
            )}
          </button>
        </div>
      ) : (
        <p className="mt-1 text-[13px] font-semibold" style={{ color: "var(--foreground)" }}>
          —
        </p>
      )}
      {id ? (
        <span
          role="status"
          aria-live="polite"
          className="text-[11px] font-semibold"
          style={{ color: "var(--foreground)" }}
        >
          {copied ? "Copiado" : ""}
        </span>
      ) : null}
      <p className="mt-1 text-xs leading-snug text-muted-foreground">{descripcion}</p>
    </div>
  );
}

function SessionStat({
  label,
  value,
  accent = false,
  badgeTone,
}: {
  label: string;
  value: string;
  accent?: boolean;
  badgeTone?: StatusTone;
}) {
  return (
    <div className="min-w-0">
      <p className="text-xs font-semibold uppercase tracking-wide opacity-70">{label}</p>
      {badgeTone ? (
        <div className="mt-1">
          <StatusBadge label={value} tone={badgeTone} ariaLabel={`${label}: ${value}`} />
        </div>
      ) : (
        <p
          className={`mt-0.5 truncate text-[12px] font-semibold ${accent ? "font-mono" : ""}`}
          style={{ color: accent ? "var(--di-action)" : "var(--foreground)" }}
        >
          {value}
        </p>
      )}
    </div>
  );
}
