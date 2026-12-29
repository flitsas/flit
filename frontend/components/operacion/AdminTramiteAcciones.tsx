'use client';

import { type ReactNode, useEffect, useRef, useState } from 'react';
import { Icono } from "@flit/ui/Icono";
import { iconoComo } from "@flit/ui/iconoComo";
import { Modal } from '@/components/atom/Modal';
import { INLINE_ALERT_TONES, InlineAlert } from '@/components/atom/InlineAlert';
import type { ActionsMenuItem } from '@/components/atom/ActionsMenu';
import {
  SeccionCargando,
  SeccionError,
  SeccionVacia,
} from '@/components/operacion/detalle/primitivos';
import { WIZARD_CTA_GRADIENT } from './wizard-field-styles';
import { AdminCargarDocumentoModal } from './AdminCargarDocumentoModal';
import {
  ReenviarValidacionIdentidadModal,
  mensajeTodosFirmaron,
} from './ReenviarValidacionIdentidadModal';
import { usePermissions } from '@/hooks/usePermissions';
import { useToast } from '@/components/admin/Toast';
import {
  esConsolidadoManualSinConfirmar,
  tramitesClient,
  type GestorOption,
} from '@/lib/api/tramites-client';
import { ConsultNowConflictError, consultRuntNow, RUNT_VERDICT_LABEL } from '@/lib/api/admin-runt-confirmation';
import { estadoLabel } from '@/lib/tramites/estados';
import {
  mensajeErrorRegenerarMandato,
  permiteRegenerarMandato,
} from '@/lib/tramites/regenerar-mandato';
import {
  ADMIN_TRAMITE_PERMISSIONS,
  opcionesEstadoDestinoAdmin,
} from '@/lib/tramites/admin-tramite-permissions';
import type { InstanceSummary } from '@/lib/api/types/procedure-runtime';

/**
 * HU #12163 (Feature #12155) — menú de acciones avanzadas del administrador sobre un trámite del
 * Dashboard: Limpiar/Cargar consolidado, Cambiar estado, Anular, Reenviar validación y Reasignar
 * gestor. Extiende el `ActionsMenu` YA EXISTENTE de `TramitesTable.tsx` (no monta un menú
 * paralelo): este hook solo aporta los `ActionsMenuItem[]` adicionales (gateados por permiso, AC1)
 * y los modales de confirmación/formulario que esos ítems abren (AC3).
 *
 * AC2 — "Cambiar estado" y "Anular" llegan DESHABILITADOS (con `disabledReason`, tooltip del
 * propio `ActionsMenu`) cuando el trámite está en `aprobado`, ANTES de intentar llamar al backend:
 * el backend igual lo rechaza (422) si algo se cuela, pero la UX debe prevenirlo.
 */

const FIELD_LABEL_CLS = 'block text-xs font-semibold text-foreground';
// `ring-inset`: el modal recorta el contenido con `overflow-y-auto` (el navegador fuerza también
// `overflow-x: auto` — no hay forma de pedir solo un eje), y un campo `w-full` toca el borde de ese
// contenedor sin margen horizontal. Un ring normal (fuera de la caja) queda cortado a los lados al
// enfocar; `ring-inset` lo dibuja hacia adentro y nunca se recorta, sin importar el ancestro.
const FIELD_CLS =
  'w-full rounded-xl border px-3 py-2 text-sm text-foreground focus:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-flit-brand dark:bg-transparent';
// El asa de resize nativa del <textarea> es cuadrada: sobre `rounded-xl` recorta la esquina
// inferior derecha y se ve como una muesca. `resize-none` la quita (el campo ya crece con `rows`).
const TEXTAREA_CLS = `${FIELD_CLS} resize-none`;
const FIELD_BORDER = { borderColor: 'var(--border)' };

function PrimaryButton({
  children,
  disabled,
  onClick,
  className = 'w-full',
}: {
  children: ReactNode;
  disabled?: boolean;
  onClick?: () => void;
  className?: string;
}) {
  return (
    <button
      type="button"
      onClick={onClick}
      disabled={disabled}
      className={`rounded-xl py-2.5 text-sm font-semibold text-white transition disabled:cursor-not-allowed disabled:opacity-60 ${className}`}
      style={{ background: WIZARD_CTA_GRADIENT }}
    >
      {children}
    </button>
  );
}

function SecondaryButton({
  children,
  disabled,
  onClick,
  className = 'w-full',
  describedBy,
}: {
  children: ReactNode;
  disabled?: boolean;
  onClick?: () => void;
  className?: string;
  /** `aria-describedby` (p. ej. el motivo visible de un botón deshabilitado). */
  describedBy?: string;
}) {
  return (
    <button
      type="button"
      onClick={onClick}
      disabled={disabled}
      aria-describedby={describedBy}
      className={`rounded-xl border py-2.5 text-sm font-medium text-foreground transition hover:bg-secondary disabled:cursor-not-allowed disabled:opacity-60 ${className}`}
      style={FIELD_BORDER}
    >
      {children}
    </button>
  );
}

/** Rojo del token `anulado` (`lib/tramites/estados.ts` → `ESTADO_CHIP_STYLES.anulado.accent`): no un HEX suelto. */
const DANGER_COLOR = 'var(--destructive)';

function DangerButton({
  children,
  disabled,
  onClick,
  className = 'w-full',
}: {
  children: ReactNode;
  disabled?: boolean;
  onClick?: () => void;
  className?: string;
}) {
  return (
    <button
      type="button"
      onClick={onClick}
      disabled={disabled}
      className={`rounded-xl py-2.5 text-sm font-semibold text-destructive-foreground transition disabled:cursor-not-allowed disabled:opacity-60 ${className}`}
      style={{ background: DANGER_COLOR }}
    >
      {children}
    </button>
  );
}

interface ModalBaseProps {
  open: boolean;
  onClose: () => void;
  item: InstanceSummary;
  tenantId?: string;
  onSuccess: (message: string) => void;
  onError: (message: string) => void;
}

/** AC3 — Cambiar estado (HU #12159): selector de destino (excluye 'aprobado') + motivo opcional. */
function CambiarEstadoModal({ open, onClose, item, tenantId, onSuccess, onError }: ModalBaseProps) {
  const opciones = opcionesEstadoDestinoAdmin(item.estado, item.modalidad);
  const [toStatus, setToStatus] = useState('');
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) return;
    // Reinicia el formulario cada vez que el modal se abre (el modal vive siempre montado; solo
    // cambia `open`).
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setToStatus('');
    setReason('');
    setError(null);
  }, [open]);

  const confirmar = async () => {
    if (!toStatus) return;
    setBusy(true);
    setError(null);
    try {
      const res = await tramitesClient.adminCambiarEstado(
        item.id,
        toStatus,
        reason.trim() || null,
        tenantId,
      );
      onSuccess(`Estado cambiado a "${estadoLabel(res.newStatus)}".`);
      onClose();
    } catch (e) {
      const msg = e instanceof Error ? e.message : 'No se pudo cambiar el estado del trámite.';
      setError(msg);
      onError(msg);
    } finally {
      setBusy(false);
    }
  };

  return (
    <Modal
      open={open}
      onClose={onClose}
      title="Cambiar estado"
      titleClassName="text-base font-bold text-flit-brand"
      icono="intercambio"
      description={`Trámite ${item.referenceNumber} · Estado actual: ${estadoLabel(item.estado)}`}
      size="sm"
      busy={busy}
    >
      {/* La fila entera es clickable (`<tr onClick={handleOpen}>`) y este modal se porta a
          `document.body`: React sigue burbujeando eventos por el árbol de COMPONENTES, no por el
          DOM, así que un clic aquí llegaría a `handleOpen` si no se detiene aquí. Mismo patrón que
          el modal "Procesar" de esta misma pantalla. */}
      <div className="space-y-3" onClick={(e) => e.stopPropagation()}>
        <label className={FIELD_LABEL_CLS} htmlFor={`admin-cambiar-estado-${item.id}`}>
          Nuevo estado
        </label>
        <select
          id={`admin-cambiar-estado-${item.id}`}
          value={toStatus}
          onChange={(e) => setToStatus(e.target.value)}
          disabled={busy}
          className={FIELD_CLS}
          style={FIELD_BORDER}
        >
          <option value="">Selecciona un estado…</option>
          {opciones.map((e) => (
            <option key={e} value={e}>
              {estadoLabel(e)}
            </option>
          ))}
        </select>

        <label className={FIELD_LABEL_CLS} htmlFor={`admin-cambiar-estado-motivo-${item.id}`}>
          Motivo (opcional)
        </label>
        <textarea
          id={`admin-cambiar-estado-motivo-${item.id}`}
          value={reason}
          onChange={(e) => setReason(e.target.value)}
          disabled={busy}
          rows={3}
          placeholder="Motivo de la corrección administrativa"
          className={TEXTAREA_CLS}
          style={FIELD_BORDER}
        />

        {error ? <InlineAlert tone="error">{error}</InlineAlert> : null}

        <div className="flex gap-3 pt-1">
          <SecondaryButton className="flex-1" onClick={onClose} disabled={busy}>
            Cancelar
          </SecondaryButton>
          <PrimaryButton className="flex-1" onClick={() => void confirmar()} disabled={busy || !toStatus}>
            {busy ? 'Cambiando…' : 'Confirmar cambio'}
          </PrimaryButton>
        </div>
      </div>
    </Modal>
  );
}

/** AC3 — Anular (HU #12160): motivo opcional + confirmación de tono destructivo. */
function AnularModal({ open, onClose, item, tenantId, onSuccess, onError }: ModalBaseProps) {
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) return;
    // Reinicia el formulario cada vez que el modal se abre.
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setReason('');
    setError(null);
  }, [open]);

  const confirmar = async () => {
    setBusy(true);
    setError(null);
    try {
      await tramitesClient.adminAnular(item.id, reason.trim() || null, tenantId);
      onSuccess(`Trámite ${item.referenceNumber} anulado.`);
      onClose();
    } catch (e) {
      const msg = e instanceof Error ? e.message : 'No se pudo anular el trámite.';
      setError(msg);
      onError(msg);
    } finally {
      setBusy(false);
    }
  };

  return (
    <Modal
      open={open}
      onClose={onClose}
      title="Anular trámite"
      titleClassName="text-base font-bold text-flit-brand"
      icono="distinto"
      iconBg={DANGER_COLOR}
      description={`Trámite ${item.referenceNumber} · Estado actual: ${estadoLabel(item.estado)}`}
      size="sm"
      busy={busy}
    >
      <div className="space-y-3" onClick={(e) => e.stopPropagation()}>
        <label className={FIELD_LABEL_CLS} htmlFor={`admin-anular-motivo-${item.id}`}>
          Motivo (opcional)
        </label>
        <textarea
          id={`admin-anular-motivo-${item.id}`}
          value={reason}
          onChange={(e) => setReason(e.target.value)}
          disabled={busy}
          rows={3}
          placeholder="Motivo de la anulación administrativa"
          className={TEXTAREA_CLS}
          style={FIELD_BORDER}
        />

        {error ? <InlineAlert tone="error">{error}</InlineAlert> : null}

        <div className="flex gap-3 pt-1">
          <SecondaryButton className="flex-1" onClick={onClose} disabled={busy}>
            Cancelar
          </SecondaryButton>
          <DangerButton className="flex-1" onClick={() => void confirmar()} disabled={busy}>
            {busy ? 'Anulando…' : 'Anular trámite'}
          </DangerButton>
        </div>
      </div>
    </Modal>
  );
}

/**
 * Avisos no bloqueantes de una acción sobre el consolidado. Región viva SIEMPRE montada (vacía hasta que
 * llegan avisos): así el lector de pantalla anuncia los avisos asíncronos sin interrumpir. No usa
 * `InlineAlert` porque el tono warning la convertiría en `role="alert"` anidado. Colores del tono warning.
 */
function AvisosConsolidado({ id, titulo, avisos }: { id: string; titulo: string; avisos: string[] }) {
  return (
    <div role="status" aria-live="polite">
      {avisos.length > 0 ? (
        <div
          className="flex items-start gap-3 rounded-xl p-3"
          style={{
            background: INLINE_ALERT_TONES.warning.background,
            border: `1px solid ${INLINE_ALERT_TONES.warning.border}`,
            color: INLINE_ALERT_TONES.warning.color,
          }}
        >
          <Icono nombre="alerta" className="mt-0.5 h-4 w-4 shrink-0" />
          <div className="min-w-0 flex-1 text-xs leading-relaxed">
            <p className="font-semibold">{titulo}</p>
            <ul id={id} aria-label={titulo} className="mt-0.5 list-disc space-y-1 pl-4">
              {avisos.map((m) => (
                <li key={m}>{m}</li>
              ))}
            </ul>
          </div>
        </div>
      ) : null}
    </div>
  );
}

/** Mensajes de los avisos del backend; vacío si la respuesta no los trae (backend anterior). */
function mensajesDeAvisos(res: { avisos?: { mensaje: string }[] } | null | undefined): string[] {
  return (res?.avisos ?? []).map((a) => a.mensaje).filter(Boolean);
}

/**
 * HU #12158 — Limpiar/Cargar consolidado: dos secciones independientes, cada una gateada por su permiso.
 * HU #14547 — tercera sección «Regenerar mandato y consolidado», gateada por ROL (SuperAdmin) y no por
 * permiso: no depende de `canLimpiar`/`canCargar`.
 * Bug #15315 — el PDF cargado a mano lo ven el gestor y el organismo de tránsito; regenerar encima de él pide
 * confirmación, porque se descarta para los dos.
 */
function ConsolidadoModal({
  open,
  onClose,
  item,
  tenantId,
  canLimpiar,
  canCargar,
  canRegenerarMandato,
  onSuccess,
  onError,
}: ModalBaseProps & { canLimpiar: boolean; canCargar: boolean; canRegenerarMandato: boolean }) {
  const [busyLimpiar, setBusyLimpiar] = useState(false);
  const [busyCargar, setBusyCargar] = useState(false);
  const [busyRegenerar, setBusyRegenerar] = useState(false);
  const [confirmRegenerarOpen, setConfirmRegenerarOpen] = useState(false);
  const [avisosRegenerar, setAvisosRegenerar] = useState<string[]>([]);
  const [confirmDescartarOpen, setConfirmDescartarOpen] = useState(false);
  const [avisosLimpiar, setAvisosLimpiar] = useState<string[]>([]);
  const [avisosCargar, setAvisosCargar] = useState<string[]>([]);
  // Origen tras una acción de ESTE modal: `item` viene del listado y tarda en refrescarse.
  const [origenTrasAccion, setOrigenTrasAccion] = useState<'user' | 'system' | null>(null);
  const [file, setFile] = useState<File | null>(null);
  const [error, setError] = useState<string | null>(null);
  const busy = busyLimpiar || busyCargar || busyRegenerar;
  const cargadoAMano = (origenTrasAccion ?? item.consolidadoWizard?.origen) === 'user';
  const regenerarPermitido = permiteRegenerarMandato(item.estado);
  const regenerarDescId = `admin-regenerar-mandato-desc-${item.id}`;
  const regenerarMotivoId = `admin-regenerar-mandato-motivo-${item.id}`;
  const regenerarAvisosId = `admin-regenerar-mandato-avisos-${item.id}`;
  const fileInputRef = useRef<HTMLInputElement>(null);
  // HU #12794, AC3 — tras limpiar/cargar el modal sigue abierto y vuelve a leer el detalle, para que
  // el SuperAdmin vea el estado resultante (vigencia, sello, origen) sobre el que decidir.

  useEffect(() => {
    if (!open) return;
    // Reinicia el formulario cada vez que el modal se abre.
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setFile(null);
    setError(null);
    setAvisosRegenerar([]);
    setAvisosLimpiar([]);
    setAvisosCargar([]);
    setConfirmRegenerarOpen(false);
    setConfirmDescartarOpen(false);
    setOrigenTrasAccion(null);
  }, [open]);

  // Cada acción empieza sin los mensajes de la anterior.
  const limpiarMensajes = () => {
    setError(null);
    setAvisosRegenerar([]);
    setAvisosLimpiar([]);
    setAvisosCargar([]);
  };

  // HU #14547 — tras la confirmación: regenera el mandato y ambos consolidados; los avisos del backend
  // (maestro radicado conservado, éxito parcial, mandato sin firmar…) quedan visibles en el modal.
  const regenerarMandato = async () => {
    setBusyRegenerar(true);
    limpiarMensajes();
    try {
      const res = await tramitesClient.regenerarMandatoYConsolidado(item.id, tenantId);
      setAvisosRegenerar(mensajesDeAvisos(res));
      if (res.consolidado?.estado === 'regenerado') setOrigenTrasAccion('system');
      // Éxito parcial (200 con consolidado o maestro en `fallo`): el mandato sí cambió, así que también
      // se relee el detalle, pero el toast no anuncia un éxito total; los avisos dicen qué faltó.
      const parcial = res.consolidado?.estado === 'fallo' || res.maestro?.estado === 'fallo';
      onSuccess(
        parcial
          ? 'Mandato regenerado con avisos: revisa el detalle.'
          : 'Mandato y consolidado regenerados.',
      );
    } catch (e) {
      const msg = mensajeErrorRegenerarMandato(e);
      setError(msg);
      onError(msg);
    } finally {
      setBusyRegenerar(false);
      setConfirmRegenerarOpen(false);
    }
  };

  const limpiar = async (descartarManual: boolean) => {
    setBusyLimpiar(true);
    limpiarMensajes();
    let pedirConfirmacion = false;
    try {
      const avisos = mensajesDeAvisos(
        await tramitesClient.adminLimpiarConsolidado(item.id, tenantId, descartarManual),
      );
      setAvisosLimpiar(avisos);
      setOrigenTrasAccion('system');
      onSuccess(
        avisos.length > 0
          ? 'Consolidado regenerado con avisos: revisa el detalle.'
          : 'Consolidado regenerado.',
      );
    } catch (e) {
      // El listado puede estar viejo: otra persona cargó un PDF y el servidor no lo descarta sin confirmar.
      if (!descartarManual && esConsolidadoManualSinConfirmar(e)) {
        pedirConfirmacion = true;
        setOrigenTrasAccion('user');
        return;
      }
      const msg = e instanceof Error ? e.message : 'No se pudo regenerar el consolidado.';
      setError(msg);
      onError(msg);
    } finally {
      setBusyLimpiar(false);
      setConfirmDescartarOpen(pedirConfirmacion);
    }
  };

  const cargar = async () => {
    if (!file) return;
    setBusyCargar(true);
    limpiarMensajes();
    try {
      const avisos = mensajesDeAvisos(
        await tramitesClient.adminCargarConsolidado(item.id, file, tenantId),
      );
      setAvisosCargar(avisos);
      setOrigenTrasAccion('user');
      onSuccess(
        avisos.length > 0
          ? 'Consolidado cargado con avisos: revisa el detalle.'
          : 'Consolidado cargado.',
      );
      setFile(null);
    } catch (e) {
      const msg = e instanceof Error ? e.message : 'No se pudo cargar el consolidado.';
      setError(msg);
      onError(msg);
    } finally {
      setBusyCargar(false);
    }
  };

  return (
    <Modal
      open={open}
      onClose={onClose}
      title="Gestionar consolidado"
      titleClassName="text-base font-bold text-flit-brand"
      icono="reintento"
      description={`Trámite ${item.referenceNumber}`}
      size="sm"
      // Con la confirmación abierta encima, Escape/backdrop solo deben cerrar la confirmación.
      busy={busy || confirmRegenerarOpen || confirmDescartarOpen}
    >
      <div className="space-y-4" onClick={(e) => e.stopPropagation()}>
        {canLimpiar ? (
          <div className="space-y-2 rounded-xl border p-3" style={FIELD_BORDER}>
            <p className="text-xs font-semibold text-foreground">Limpiar consolidado</p>
            <p className="text-xs text-muted-foreground">
              Vuelve al consolidado que genera FLIT, para el gestor y para el organismo de tránsito.
              Si hay un PDF cargado a mano, te pedimos confirmar antes de descartarlo.
            </p>
            <SecondaryButton
              onClick={() => (cargadoAMano ? setConfirmDescartarOpen(true) : void limpiar(false))}
              disabled={busy}
            >
              {busyLimpiar ? 'Regenerando…' : 'Regenerar consolidado'}
            </SecondaryButton>
            <AvisosConsolidado
              id={`admin-limpiar-consolidado-avisos-${item.id}`}
              titulo="Avisos del consolidado regenerado"
              avisos={avisosLimpiar}
            />
          </div>
        ) : null}

        {canCargar ? (
          <div className="space-y-2 rounded-xl border p-3" style={FIELD_BORDER}>
            <p className="text-xs font-semibold text-foreground">Cargar consolidado</p>
            <p className="text-xs text-muted-foreground">
              Registra un PDF externo como el expediente consolidado. Lo verán el gestor y el
              organismo de tránsito. Reemplaza cualquier consolidado vigente.
            </p>
            <input
              ref={fileInputRef}
              id={`admin-cargar-consolidado-${item.id}`}
              type="file"
              accept="application/pdf"
              aria-label="Archivo PDF del consolidado"
              disabled={busy}
              onChange={(e) => {
                setFile(e.target.files?.[0] ?? null);
                // Permite re-elegir el MISMO archivo dos veces seguidas (si el admin cancela la
                // carga y quiere reintentar sin cambiar de archivo, el navegador no dispara
                // `onChange` si el value no cambia).
                e.target.value = '';
              }}
              className="hidden"
            />
            {/* El input nativo ("Seleccionar archivo / Ningún archivo seleccionado") pasaba
                desapercibido como punto de entrada — el admin probaba "Cargar PDF" primero y lo veía
                deshabilitado sin entender por qué (hallazgo QA). Un botón explícito con el mismo
                patrón "Adjuntar archivo" que ya usa el resto del wizard es la única acción que hace
                falta entender para elegir el archivo. */}
            <button
              type="button"
              onClick={() => fileInputRef.current?.click()}
              disabled={busy}
              className="inline-flex items-center gap-1.5 rounded-lg border px-3 py-2 text-xs font-semibold transition hover:bg-flit-brand/[0.06] disabled:cursor-not-allowed disabled:opacity-60"
              style={{ borderColor: 'var(--color-flit-brand)', color: 'var(--color-flit-brand)' }}
            >
              <Icono nombre="archivo" className="h-3.5 w-3.5" />
              {file ? 'Cambiar archivo' : 'Elegir archivo PDF'}
            </button>
            {file ? (
              <p className="truncate text-xs text-muted-foreground">
                Archivo seleccionado:{' '}
                <span className="font-medium text-foreground">{file.name}</span>
              </p>
            ) : (
              <p className="text-xs text-muted-foreground">Ningún archivo elegido todavía.</p>
            )}
            <SecondaryButton onClick={() => void cargar()} disabled={busy || !file}>
              {busyCargar ? 'Cargando…' : 'Cargar PDF'}
            </SecondaryButton>
            <AvisosConsolidado
              id={`admin-cargar-consolidado-avisos-${item.id}`}
              titulo="Avisos de la carga"
              avisos={avisosCargar}
            />
          </div>
        ) : null}

        {canRegenerarMandato ? (
          <section
            className="space-y-2 rounded-xl border p-3"
            style={FIELD_BORDER}
            aria-labelledby={`admin-regenerar-mandato-titulo-${item.id}`}
          >
            <h3
              id={`admin-regenerar-mandato-titulo-${item.id}`}
              className="text-xs font-semibold text-foreground"
            >
              Regenerar mandato y consolidado
            </h3>
            <p id={regenerarDescId} className="text-xs text-muted-foreground">
              Vuelve a generar el contrato de mandato con el mandatario que indique hoy la
              configuración de Mandatos y arma de nuevo los consolidados del gestor y del organismo
              de tránsito. El FUR y los demás documentos no cambian. Si el consolidado fue cargado a
              mano, se reemplaza por uno generado. No está disponible en trámites aprobados, anulados
              o revocados.
            </p>
            {!regenerarPermitido ? (
              <p
                id={regenerarMotivoId}
                className="text-xs font-semibold"
                style={{ color: 'var(--badge-warning-fg)' }}
              >
                {`No disponible: el trámite está ${estadoLabel(item.estado).toLowerCase()}.`}
              </p>
            ) : null}
            <SecondaryButton
              onClick={() => setConfirmRegenerarOpen(true)}
              disabled={busy || !regenerarPermitido}
              describedBy={
                regenerarPermitido ? regenerarDescId : `${regenerarDescId} ${regenerarMotivoId}`
              }
            >
              {busyRegenerar ? 'Regenerando…' : 'Regenerar mandato'}
            </SecondaryButton>
            <AvisosConsolidado
              id={regenerarAvisosId}
              titulo="Avisos de la regeneración"
              avisos={avisosRegenerar}
            />
          </section>
        ) : null}

        {error ? <InlineAlert tone="error">{error}</InlineAlert> : null}
      </div>

      <Modal
        open={confirmDescartarOpen}
        onClose={() => setConfirmDescartarOpen(false)}
        title="Descartar el PDF cargado a mano"
        titleClassName="text-base font-bold text-flit-brand"
        icono="alerta"
        iconBg="var(--color-flit-alert)"
        description={`Trámite ${item.referenceNumber}`}
        size="sm"
        zClassName="z-[110]"
        busy={busyLimpiar}
      >
        <div className="space-y-3" onClick={(e) => e.stopPropagation()}>
          <p className="text-sm text-foreground">
            Este trámite usa un consolidado que se cargó a mano. Si continúas, se descarta, y el
            gestor y el organismo de tránsito vuelven a ver el que genera FLIT.
          </p>
          <div className="flex gap-3 pt-1">
            <SecondaryButton
              className="flex-1"
              onClick={() => setConfirmDescartarOpen(false)}
              disabled={busyLimpiar}
            >
              Cancelar
            </SecondaryButton>
            <PrimaryButton
              className="flex-1"
              onClick={() => void limpiar(true)}
              disabled={busyLimpiar}
            >
              {busyLimpiar ? 'Regenerando…' : 'Sí, descartar y regenerar'}
            </PrimaryButton>
          </div>
        </div>
      </Modal>

      <Modal
        open={confirmRegenerarOpen}
        onClose={() => setConfirmRegenerarOpen(false)}
        title="Confirmar regeneración del mandato"
        titleClassName="text-base font-bold text-flit-brand"
        icono="alerta"
        iconBg="var(--color-flit-alert)"
        description={`Trámite ${item.referenceNumber}`}
        size="sm"
        zClassName="z-[110]"
        busy={busyRegenerar}
      >
        <div className="space-y-3" onClick={(e) => e.stopPropagation()}>
          <p className="text-sm text-foreground">
            Se genera de nuevo el contrato de mandato y se arman otra vez los consolidados del gestor
            y del organismo de tránsito.
          </p>
          <p
            role="note"
            className="rounded-xl border px-3 py-2 text-xs leading-relaxed"
            style={{
              borderColor: 'var(--badge-warning-border)',
              background: 'var(--badge-warning-bg)',
              color: 'var(--badge-warning-fg)',
            }}
          >
            <span className="block">
              El mandatario puede cambiar según la configuración actual de Mandatos.
            </span>
            <span className="block">
              Si el consolidado fue cargado a mano, se reemplaza por uno generado.
            </span>
          </p>
          <div className="flex gap-3 pt-1">
            <SecondaryButton
              className="flex-1"
              onClick={() => setConfirmRegenerarOpen(false)}
              disabled={busyRegenerar}
            >
              Cancelar
            </SecondaryButton>
            <PrimaryButton
              className="flex-1"
              onClick={() => void regenerarMandato()}
              disabled={busyRegenerar}
            >
              {busyRegenerar ? 'Regenerando…' : 'Sí, regenerar'}
            </PrimaryButton>
          </div>
        </div>
      </Modal>
    </Modal>
  );
}

/** HU #12162 — Reasignar gestor: 4 estados + selector de gestores DISPONIBLES del tenant. */
function ReasignarGestorModal({ open, onClose, item, tenantId, onSuccess, onError }: ModalBaseProps) {
  const [loading, setLoading] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [gestores, setGestores] = useState<GestorOption[]>([]);
  const [selected, setSelected] = useState('');
  const [busy, setBusy] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [reloadKey, setReloadKey] = useState(0);

  useEffect(() => {
    if (!open) return;
    let cancelled = false;
    // Carga los gestores disponibles cada vez que el modal se abre.
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setLoading(true);
    setLoadError(null);
    setSubmitError(null);
    tramitesClient
      .adminListGestoresDisponibles(tenantId)
      .then((res) => {
        if (cancelled) return;
        setGestores(res ?? []);
        setSelected(res?.[0]?.id ?? '');
      })
      .catch((e: unknown) => {
        if (cancelled) return;
        setLoadError(e instanceof Error ? e.message : 'No se pudieron cargar los gestores disponibles.');
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [open, tenantId, reloadKey]);

  const confirmar = async () => {
    if (!selected) return;
    setBusy(true);
    setSubmitError(null);
    try {
      await tramitesClient.adminReasignarGestor(item.id, selected, tenantId);
      onSuccess('Gestor reasignado.');
      onClose();
    } catch (e) {
      const msg = e instanceof Error ? e.message : 'No se pudo reasignar el gestor del trámite.';
      setSubmitError(msg);
      onError(msg);
    } finally {
      setBusy(false);
    }
  };

  return (
    <Modal
      open={open}
      onClose={onClose}
      title="Reasignar gestor"
      titleClassName="text-base font-bold text-flit-brand"
      icono="rol"
      description={`Trámite ${item.referenceNumber}`}
      size="sm"
      busy={busy}
    >
      {/* `contents`: mismo envoltorio anti-bubbling que `ReenviarValidacionModal`. */}
      <div className="contents" onClick={(e) => e.stopPropagation()}>
      {loading ? <SeccionCargando etiqueta="Cargando gestores disponibles" filas={2} /> : null}
      {!loading && loadError ? (
        <SeccionError
          mensaje={loadError}
          contexto="los gestores disponibles"
          onReintentar={() => setReloadKey((k) => k + 1)}
        />
      ) : null}
      {!loading && !loadError && gestores.length === 0 ? (
        <SeccionVacia mensaje="No hay gestores disponibles en este tenant." />
      ) : null}
      {!loading && !loadError && gestores.length > 0 ? (
        <div className="space-y-3">
          <label className={FIELD_LABEL_CLS} htmlFor={`admin-reasignar-gestor-${item.id}`}>
            Nuevo gestor
          </label>
          <select
            id={`admin-reasignar-gestor-${item.id}`}
            value={selected}
            onChange={(e) => setSelected(e.target.value)}
            disabled={busy}
            className={FIELD_CLS}
            style={FIELD_BORDER}
          >
            {gestores.map((g) => (
              <option key={g.id} value={g.id}>
                {g.displayName} · {g.email}
              </option>
            ))}
          </select>

          {submitError ? <InlineAlert tone="error">{submitError}</InlineAlert> : null}

          <div className="flex gap-3 pt-1">
            <SecondaryButton className="flex-1" onClick={onClose} disabled={busy}>
              Cancelar
            </SecondaryButton>
            <PrimaryButton className="flex-1" onClick={() => void confirmar()} disabled={busy || !selected}>
              {busy ? 'Reasignando…' : 'Reasignar'}
            </PrimaryButton>
          </div>
        </div>
      ) : null}
      </div>
    </Modal>
  );
}

/**
 * Feature #12276 — «Consultar ahora en RUNT»: consulta manual e inmediata al proveedor configurado.
 * Es una llamada real (paga) al RUNT, así que pide confirmación antes. Corre aunque la consulta
 * programada esté apagada o el trámite haya llegado al tope; el 409 del backend (no aprobado, tipo
 * fuera de alcance, ya confirmado) llega como motivo legible.
 */
function ConsultarRuntModal({ open, onClose, item, onSuccess, onError }: Omit<ModalBaseProps, 'tenantId'>) {
  const [busy, setBusy] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);

  const confirmar = async () => {
    setBusy(true);
    setSubmitError(null);
    try {
      const { attempt } = await consultRuntNow(item.id);
      const veredicto = attempt ? (RUNT_VERDICT_LABEL[attempt.verdict] ?? attempt.verdict) : null;
      onSuccess(veredicto ? `Consulta al RUNT realizada: ${veredicto}.` : 'Consulta al RUNT realizada.');
      onClose();
    } catch (err) {
      const message = err instanceof ConsultNowConflictError
        ? err.message
        : err instanceof Error ? err.message : 'No se pudo consultar al RUNT.';
      setSubmitError(message);
      if (!(err instanceof ConsultNowConflictError)) onError(message);
    } finally {
      setBusy(false);
    }
  };

  return (
    <Modal
      open={open}
      onClose={onClose}
      title="Consultar ahora en RUNT"
      titleClassName="text-base font-bold text-flit-brand"
      icono="check"
      description={`Trámite ${item.referenceNumber}${item.placa ? ` · ${item.placa}` : ''}`}
      size="sm"
      busy={busy}
    >
      <div className="contents" onClick={(e) => e.stopPropagation()}>
        <div className="space-y-3">
          <p className="text-sm text-foreground">
            Se consulta el RUNT de inmediato con el proveedor configurado y el resultado queda en el
            historial de Confirmación RUNT. Cuenta como un intento.
          </p>
          <p className="text-xs text-muted-foreground">
            La columna «Confirmado en RUNT» de este trámite se actualiza al terminar.
          </p>

          {submitError ? <InlineAlert tone="warning">{submitError}</InlineAlert> : null}

          <div className="flex gap-3 pt-1">
            <SecondaryButton className="flex-1" onClick={onClose} disabled={busy}>
              Cancelar
            </SecondaryButton>
            <PrimaryButton className="flex-1" onClick={() => void confirmar()} disabled={busy}>
              {busy ? 'Consultando…' : 'Sí, consultar'}
            </PrimaryButton>
          </div>
        </div>
      </div>
    </Modal>
  );
}

export interface UseAdminTramiteAccionesArgs {
  item: InstanceSummary;
  /** SuperAdmin viendo el trámite de OTRA compañía: las llamadas llevan X-Tenant-Id de la FILA. */
  isAdmin: boolean;
  /** Se invoca tras cualquier mutación exitosa, para refrescar la fila/tabla (estado, consolidado,
   *  gestor…) — mismo criterio que el resto de acciones administrativas de esta tabla. */
  onChanged: () => void;
  /**
   * HU #12362 — trámite de un cliente hijo visto por la cabeza de red: NINGUNA acción
   * administrativa se ofrece (ni deshabilitada), porque todas mutan el trámite.
   */
  consultaMode?: boolean;
}

export interface UseAdminTramiteAccionesResult {
  /** Ítems a anexar al `ActionsMenu` ya existente de la fila (AC1 — solo los permisos habilitados). */
  items: ActionsMenuItem[];
  /** Modales de las 5 acciones; se renderizan siempre (montados=false cuando `open` es false). */
  modals: ReactNode;
}

/**
 * HU #12163 — hook que arma los ítems de menú y los modales de las 5 acciones avanzadas del
 * administrador para UNA fila del listado de trámites. Vive aparte de `TramitesTable.tsx` para no
 * seguir engordando ese archivo; se consume desde `TramiteRow` exactamente igual que cualquier otro
 * dato derivado de la fila.
 */
export function useAdminTramiteAcciones({
  item,
  isAdmin,
  onChanged,
  consultaMode = false,
}: UseAdminTramiteAccionesArgs): UseAdminTramiteAccionesResult {
  const { permissions, isSuperAdmin } = usePermissions();
  const { show } = useToast();
  // Mismo patrón que el resto de llamadas per-instance de esta pantalla (setPriority, pauseInstance…):
  // el tenant de la FILA solo viaja si quien opera es SuperAdmin viendo otra compañía.
  const tenantId = isAdmin ? item.tenantId : undefined;
  // HU #12362 — en modo consulta el permiso no cuenta: la restricción es del trámite, no del rol.
  const puede = (slug: string) =>
    !consultaMode && (isSuperAdmin || permissions.includes(slug));
  const esAprobado = item.estado === 'aprobado';
  // Bug #12376, defecto 2 — un trámite ya Anulado no puede volver a seleccionarse para anular
  // (el backend lo rechaza con CANNOT_ANNUL_ALREADY; esto solo evita el viaje redondo innecesario).
  const esAnulado = item.estado === 'anulado';
  // HU #12161, AC3 — el reenvío de validación exige que la identidad siga siendo ACCIONABLE:
  // ni el trámite puede estar Aprobado/Anulado ("revocado" aún no existe como enum — HU #12165),
  // ni la identidad agregada de la fila puede estar ya `aprobado` (nada que reenviar). Antes esta
  // acción no tenía NINGÚN guard en el frontend: se ofrecía siempre y el backend rechazaba con
  // IdentidadAprobada o, peor, con NoEncontrado cuando la identidad era REUSADA de otro trámite
  // (HU #10350) — un error confuso para el admin. Verificado en vivo (Bug #12376): al reenviar
  // sobre un trámite con identidad ya `aprobado` (derivado con identidad reusada), el backend
  // respondía "Trámite o validación de identidad no encontrada" en vez de explicar que no hacía
  // falta reenviar nada.
  // Bug #15279 — salvo que esa identidad aprobada haya vencido y el trámite no conserve la firma.
  const identidadNoAccionable =
    esAprobado || esAnulado || (item.identityValidationStatus === 'aprobado' && !item.identidadVencida);
  // Épica #13817 — la matrícula solo tiene comprador: no se habla de «comprador y vendedor».
  const todosFirmaron = mensajeTodosFirmaron(item.modalidad, item.tipoCodigo);

  const [estadoOpen, setEstadoOpen] = useState(false);
  const [anularOpen, setAnularOpen] = useState(false);
  const [consolidadoOpen, setConsolidadoOpen] = useState(false);
  const [cargarDocOpen, setCargarDocOpen] = useState(false);
  const [reenviarOpen, setReenviarOpen] = useState(false);
  const [reasignarOpen, setReasignarOpen] = useState(false);
  const [consultarRuntOpen, setConsultarRuntOpen] = useState(false);

  const onSuccess = (message: string) => {
    show(message, 'success');
    onChanged();
  };
  const onError = (message: string) => show(message, 'error');

  const items: ActionsMenuItem[] = [];

  // AC2 — "Cambiar estado" y "Anular" llegan deshabilitados (con tooltip) sobre un trámite
  // Aprobado, ANTES de llamar al backend.
  if (puede(ADMIN_TRAMITE_PERMISSIONS.cambiarEstado)) {
    items.push({
      key: 'admin-cambiar-estado',
      label: 'Cambiar estado',
      icon: iconoComo("intercambio"),
      disabled: esAprobado,
      disabledReason: 'Un trámite Aprobado no admite cambio de estado administrativo.',
      onSelect: () => setEstadoOpen(true),
    });
  }
  if (puede(ADMIN_TRAMITE_PERMISSIONS.anular)) {
    items.push({
      key: 'admin-anular',
      label: 'Anular',
      icon: iconoComo("distinto"),
      disabled: esAprobado || esAnulado,
      disabledReason: esAnulado
        ? 'Este trámite ya está Anulado.'
        : 'Un trámite Aprobado no se puede anular.',
      onSelect: () => setAnularOpen(true),
    });
  }
  // Bug #14604 — habilitada en TODOS los estados (entregado, aprobado, anulado, revocado...): el motivo
  // obligatorio deja la trazabilidad; no hace falta pasar el trámite a borrador.
  // HU #15254 — rol SuperAdmin estricto: ningún slug la habilita, y el modo consulta la oculta.
  if (!consultaMode && isSuperAdmin) {
    items.push({
      key: 'admin-cargar-documento',
      label: 'Actualizar documento',
      icon: iconoComo("archivo"),
      onSelect: () => setCargarDocOpen(true),
    });
  }
  const canLimpiar = puede(ADMIN_TRAMITE_PERMISSIONS.limpiarConsolidado);
  const canCargar = puede(ADMIN_TRAMITE_PERMISSIONS.cargarConsolidado);
  // HU #14547 (R5) — rol SuperAdmin estricto: ningún slug lo habilita, y el modo consulta lo oculta.
  const canRegenerarMandato = !consultaMode && isSuperAdmin;
  if (canLimpiar || canCargar || canRegenerarMandato) {
    items.push({
      key: 'admin-consolidado',
      label: 'Gestionar consolidado',
      icon: iconoComo("reintento"),
      onSelect: () => setConsolidadoOpen(true),
    });
  }
  if (puede(ADMIN_TRAMITE_PERMISSIONS.reenviarValidacion)) {
    items.push({
      key: 'admin-reenviar-validacion',
      label: 'Reenviar validación',
      icon: iconoComo("radicacion"),
      disabled: identidadNoAccionable,
      disabledReason:
        esAprobado || esAnulado
          ? 'La identidad ya no es accionable en este estado del trámite.'
          : todosFirmaron,
      onSelect: () => setReenviarOpen(true),
    });
  }
  if (puede(ADMIN_TRAMITE_PERMISSIONS.reasignarGestor)) {
    items.push({
      key: 'admin-reasignar-gestor',
      label: 'Reasignar gestor',
      icon: iconoComo("rol"),
      onSelect: () => setReasignarOpen(true),
    });
  }
  // Feature #12276 — solo tiene sentido sobre un aprobado que aún no está confirmado en el RUNT.
  if (puede(ADMIN_TRAMITE_PERMISSIONS.consultarRunt)) {
    const yaConfirmado = item.runtConfirmed === 'yes';
    items.push({
      key: 'admin-consultar-runt',
      label: 'Consultar ahora en RUNT',
      icon: iconoComo("check"),
      disabled: !esAprobado || yaConfirmado,
      disabledReason: !esAprobado
        ? 'Solo se confirman en el RUNT los trámites aprobados.'
        : 'Este trámite ya está confirmado en el RUNT.',
      onSelect: () => setConsultarRuntOpen(true),
    });
  }

  const modals = (
    <>
      <CambiarEstadoModal
        open={estadoOpen}
        onClose={() => setEstadoOpen(false)}
        item={item}
        tenantId={tenantId}
        onSuccess={onSuccess}
        onError={onError}
      />
      <AnularModal
        open={anularOpen}
        onClose={() => setAnularOpen(false)}
        item={item}
        tenantId={tenantId}
        onSuccess={onSuccess}
        onError={onError}
      />
      <AdminCargarDocumentoModal
        open={cargarDocOpen}
        onClose={() => setCargarDocOpen(false)}
        item={item}
        tenantId={tenantId}
        onSuccess={onSuccess}
        onError={onError}
      />
      <ConsolidadoModal
        open={consolidadoOpen}
        onClose={() => setConsolidadoOpen(false)}
        item={item}
        tenantId={tenantId}
        canLimpiar={canLimpiar}
        canCargar={canCargar}
        canRegenerarMandato={canRegenerarMandato}
        onSuccess={onSuccess}
        onError={onError}
      />
      <ReenviarValidacionIdentidadModal
        open={reenviarOpen}
        onClose={() => setReenviarOpen(false)}
        instanceId={item.id}
        referenceNumber={item.referenceNumber}
        tenantId={tenantId}
        mensajeVacio={todosFirmaron}
        onSuccess={onSuccess}
        onError={onError}
      />
      <ReasignarGestorModal
        open={reasignarOpen}
        onClose={() => setReasignarOpen(false)}
        item={item}
        tenantId={tenantId}
        onSuccess={onSuccess}
        onError={onError}
      />
      <ConsultarRuntModal
        open={consultarRuntOpen}
        onClose={() => setConsultarRuntOpen(false)}
        item={item}
        onSuccess={onSuccess}
        onError={onError}
      />
    </>
  );

  return { items, modals };
}
