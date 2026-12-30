'use client';

import { type ComponentType, type CSSProperties, useCallback, useEffect, useRef, useState } from 'react';
import { Icono } from "@flit/ui/Icono";
import { iconoComo } from "@flit/ui/iconoComo";
import { InlineAlert } from '@/components/atom/InlineAlert';
import { AttachmentPreview, AvisoDescargaFallida, useAttachmentPreview } from './TramiteDocumentosModal';
import { SeccionCargando, SeccionError } from './detalle/primitivos';
import { DetalleTramiteShell } from './detalle/DetalleTramiteShell';
import { DetalleStepper } from './detalle/DetalleStepper';
import { DetalleHistorialAuditoria } from './detalle/DetalleHistorialAuditoria';
import { ModificacionesBitacora } from './ExpedienteTimeline';
import { detalleEstadoHeader } from './detalle/detalle-estado-header';
import {
  DETALLE_BLUE,
  DETALLE_CARD,
  DETALLE_CTA_GRADIENT,
  DETALLE_NAVY,
} from './detalle/detalle-visual';
import { TramiteDetalleDocumentos } from './detalle/TramiteDetalleDocumentos';
import { TramiteDetalleActores } from './detalle/TramiteDetalleActores';
import { TramiteDetalleVehiculo } from './detalle/TramiteDetalleVehiculo';
import { TramiteDetalleComercial } from './detalle/TramiteDetalleComercial';
import { TramiteDetalleCotizacion } from './detalle/TramiteDetalleCotizacion';
import { TramiteDetalleConciliacion } from './detalle/TramiteDetalleConciliacion';
import { TramiteDetalleIdentidad } from './detalle/TramiteDetalleIdentidad';
import { RevocationRequestButton } from './RevocationRequestButton';
import { DetalleResumen } from './detalle/DetalleResumen';
import { FurObservacionesBloque, FUR_OBSERVATIONS_KEY } from './detalle/FurObservacionesBloque';
import { TimelineTrackPanel } from './detalle/TimelineTrackPanel';
import { guardarBlob } from '@/lib/guardar-blob';
import {
  mapEventsToTimelineNodes,
  mapIdentidadToTimelineNodes,
  mapModificacionesToTimelineNodes,
  mapStatusHistoryToTimelineNodes,
  mergeTimelineNodesByTimestamp,
} from './detalle/timeline-mappers';
import { tramitesClient } from '@/lib/api/tramites-client';
import { ConsultaModeProvider } from './ConsultaModeContext';
import { StatusBadge } from '@/components/atom/StatusBadge';
import { usePermissions } from '@/hooks/usePermissions';
import { TramiteMuroMensajesCard } from '@/components/tramites/mensajes/TramiteMuroMensajesCard';
import {
  COPY_DOCUMENTOS_FUERA_DE_ALCANCE,
  COPY_SECCION_FUERA_DE_ALCANCE,
  ETIQUETA_SOLO_CONSULTA,
  describirErrorDeSeccion,
} from '@/lib/tramites/network-scope';
import {
  ESTADO_ICONO,
  type EstadoTramite,
  estadoChipClass,
  estadoChipStyle,
  revocationRequestLabel,
  revocationRequestTone,
} from '@/lib/tramites/estados';
import type {
  BiometricValidation,
  InstanceSummary,
  ProcedureAttachment,
  ProcedureInstanceDetail,
  StatusHistoryModification,
} from '@/lib/api/types/procedure-runtime';
import type { ProcedureFamily } from '@/lib/api/types/procedure-parametrization';

import { formatFechaHora } from '@/lib/format/date';
import { mimetypeDe } from '@/lib/documents/mimetype';

const ICONO_PAGO = iconoComo("pago");

/** Íconos del kit que se pasan como componente; fuera del render para que sean estables. */
const ICONO_DOCUMENTO = iconoComo("documento");
const ICONO_USUARIOS = iconoComo("usuarios");
/**

 * Modal «Ver» — detalle del trámite radicado. Shell alineado al mockup (`DetalleTramiteModal`):
 * canvas #EEF5FF, header compuesto, toggles de trazabilidad, grid 4/8 y stepper ADR-0050.
 */

const BLUE = DETALLE_BLUE;
const NAVY = DETALLE_NAVY;

const MODALIDAD_TITLE: Record<ProcedureFamily, string> = {
  OTROS: 'Otros trámites',
  MATRICULAS: 'Detalle de matrícula inicial',
  TRASPASO: 'Detalle de traspaso',
};

type SeccionId = 'vehiculo' | 'actores' | 'documentos' | 'comercial' | 'cotizacion' | 'expediente';
type PanelTracking = 'identidad' | 'timeline' | null;

export type TramiteDetalleInitialPanel = Exclude<PanelTracking, null>;

const PASOS_POR_MODALIDAD: Record<
  ProcedureFamily,
  { id: SeccionId; label: string; Icon: ComponentType<{ className?: string; style?: CSSProperties }> }[]
> = {
  TRASPASO: [
    { id: 'vehiculo', label: 'Trámite y vehículo', Icon: ICONO_DOCUMENTO },
    { id: 'actores', label: 'Actores y validación', Icon: ICONO_USUARIOS },
    { id: 'documentos', label: 'Documentos', Icon: ICONO_DOCUMENTO },
    { id: 'comercial', label: 'Datos comerciales', Icon: ICONO_PAGO },
    { id: 'cotizacion', label: 'Cotización', Icon: ICONO_PAGO },
    { id: 'expediente', label: 'FUR y expediente', Icon: ICONO_DOCUMENTO },
  ],
  MATRICULAS: [
    { id: 'vehiculo', label: 'Consulta VIN y placa', Icon: ICONO_DOCUMENTO },
    { id: 'actores', label: 'Comprador y rep. legal', Icon: ICONO_USUARIOS },
    { id: 'documentos', label: 'Documentos', Icon: ICONO_DOCUMENTO },
    { id: 'cotizacion', label: 'Cotización', Icon: ICONO_PAGO },
    { id: 'expediente', label: 'FUR y expediente', Icon: ICONO_DOCUMENTO },
  ],
  OTROS: [
    { id: 'vehiculo', label: 'Consulta VIN y placa', Icon: ICONO_DOCUMENTO },
    { id: 'actores', label: 'Comprador y rep. legal', Icon: ICONO_USUARIOS },
    { id: 'documentos', label: 'Documentos', Icon: ICONO_DOCUMENTO },
    { id: 'cotizacion', label: 'Cotización', Icon: ICONO_PAGO },
    { id: 'expediente', label: 'FUR y expediente', Icon: ICONO_DOCUMENTO },
  ],
};

function resolveTitle(item: InstanceSummary): string {
  if (item.modalidad === 'OTROS' && item.tipoNombre?.trim()) {
    return `Detalle de ${item.tipoNombre.trim().toLocaleLowerCase('es')}`;
  }
  return MODALIDAD_TITLE[item.modalidad];
}

/**
 * CTA de la subsanación dentro de un aviso del modal (`InlineAlert action`). Es la ÚNICA acción de
 * esta vista que cambia el trámite —el resto son conmutadores de vista y descargas—, así que va con
 * el degradado primario y no con el blanco de los toggles del encabezado.
 */
function BotonSubsanacion({
  label,
  loading,
  onClick,
}: {
  label: string;
  loading: boolean;
  onClick: () => void;
}) {
  return (
    <button
      type="button"
      onClick={onClick}
      disabled={loading}
      className="inline-flex items-center gap-1.5 rounded-xl px-4 py-2 text-xs font-semibold text-white transition hover:opacity-90 disabled:opacity-50 focus:outline-none focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:ring-flit-brand"
      style={{ background: DETALLE_CTA_GRADIENT }}
      title="Abre el trámite en el asistente de pasos para corregirlo y volver a radicarlo"
    >
      {loading ? (
        <>
          <Icono nombre="girador" className="h-3.5 w-3.5 animate-spin" />
          Abriendo el asistente…
        </>
      ) : (
        <>
          <Icono nombre="lapiz" className="h-3.5 w-3.5" />
          {label}
        </>
      )}
    </button>
  );
}

export interface TramiteDetalleModalProps {
  open: boolean;
  onClose: () => void;
  instanceId: string | null;
  tenantId?: string;
  item: InstanceSummary | null;
  /**
   * Lleva el trámite al asistente de pasos (`/tramites/{id}`), que es donde se edita. El modal no
   * navega por su cuenta —la ruta con `?t=` del SuperAdmin la resuelve el listado— y sin esta prop
   * simplemente no ofrece la acción de subsanar.
   */
  onAbrirAsistente?: (item: InstanceSummary) => void;
  /**
   * HU #12195 — modo consulta. El detalle es de solo lectura salvo por una excepción: la CTA de
   * subsanación (`POST /subsanar`), que ya está condicionada a `onAbrirAsistente`. Con `readOnly`
   * esa acción queda apagada aunque el consumidor pase el callback por descuido, que es lo que se
   * exige al abrir el detalle desde el historial por placa (decisión D3 del PO). No se elimina del
   * módulo de Trámites: allí sigue siendo la salida del estado `rechazado`.
   */
  readOnly?: boolean;
  /**
   * HU #12362 — modo consulta de un trámite de un cliente HIJO (cabeza de red). Implica
   * `readOnly` y además: el detalle se lee por la ruta consolidada (`network/instances/{id}`),
   * ninguna sección ofrece gestión de documentos, y un 403/404 de alcance se pinta con el copy del
   * AC3 en vez de un error técnico con reintento.
   */
  consultaMode?: boolean;
  /** HU #12726 (C.2) — panel de trazabilidad abierto al montar (p. ej. clic en chip de estado). */
  initialPanel?: TramiteDetalleInitialPanel | null;
  /**
   * Ola muro-gestor (spec-ui A-23) — hilo del enlace del correo (`?hilo=`) que abre esa pestaña en la
   * tarjeta de mensajes. La tarjeta lo valida y lo ignora si el viewer no puede verlo (A-25).
   */
  initialHilo?: string | null;
}

export function TramiteDetalleModal({
  open,
  onClose,
  instanceId,
  tenantId,
  item,
  onAbrirAsistente,
  readOnly: readOnlyProp = false,
  consultaMode = false,
  initialPanel = null,
  initialHilo = null,
}: TramiteDetalleModalProps) {
  const { isSuperAdmin: esSuperAdmin } = usePermissions();
  const readOnly = readOnlyProp || consultaMode;
  const [detail, setDetail] = useState<ProcedureInstanceDetail | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [detailReloadKey, setDetailReloadKey] = useState(0);
  /** Instancia cuyo `detail` está en pantalla; sirve para no vaciarlo en refetch (HU #12726 C.4). */
  const detailInstanceRef = useRef<string | null>(null);

  const [attachments, setAttachments] = useState<ProcedureAttachment[]>([]);
  const [attLoading, setAttLoading] = useState(false);
  const [attError, setAttError] = useState<string | null>(null);
  /** HU #12362 (AC3) — el servidor no habilita los documentos de la red para esta cabeza. */
  const [attFueraDeAlcance, setAttFueraDeAlcance] = useState(false);
  const [attReloadKey, setAttReloadKey] = useState(0);

  const [panelTracking, setPanelTracking] = useState<PanelTracking>(
    open && initialPanel ? initialPanel : null,
  );
  const [panelEpoch, setPanelEpoch] = useState({ open, initialPanel });
  if (panelEpoch.open !== open || panelEpoch.initialPanel !== initialPanel) {
    setPanelEpoch({ open, initialPanel });
    if (open && initialPanel) setPanelTracking(initialPanel);
  }

  // Activación/retoma de la subsanación (POST /subsanar + salto al asistente).
  const [abriendoSubsanacion, setAbriendoSubsanacion] = useState(false);
  const [subsanarError, setSubsanarError] = useState<string | null>(null);

  const [validations, setValidations] = useState<BiometricValidation[]>([]);
  const [firmaBaulPartes, setFirmaBaulPartes] = useState<string[]>([]);
  const [identidadLoading, setIdentidadLoading] = useState(false);
  const [identidadError, setIdentidadError] = useState<string | null>(null);
  const [identidadReloadKey, setIdentidadReloadKey] = useState(0);
  const [lineaRows, setLineaRows] = useState<StatusHistoryModification[]>([]);
  const [lineaTotal, setLineaTotal] = useState(0);
  const [lineaPage, setLineaPage] = useState(1);
  const [lineaStatus, setLineaStatus] = useState<'idle' | 'loading' | 'ok' | 'error'>('idle');

  /** HU #15313 — conciliar cambia lo que muestra la tarjeta de cotización: cada valor pide otra lectura. */
  const [recargaCotizacion, setRecargaCotizacion] = useState(0);
  const recargarCotizacion = useCallback(() => setRecargaCotizacion((n) => n + 1), []);

  const [seccion, setSeccion] = useState<SeccionId>('expediente');
  const [seccionDe, setSeccionDe] = useState<string | null>(instanceId);
  if (instanceId !== seccionDe) {
    setSeccionDe(instanceId);
    setSeccion('expediente');
    setPanelTracking(initialPanel ?? null);
    // El modal se reutiliza entre trámites: sin esto un error de subsanación (o el "Abriendo…"
    // que quedó al navegar) reaparecería sobre el siguiente trámite que se abra.
    setAbriendoSubsanacion(false);
    setSubsanarError(null);
    setLineaRows([]);
    setLineaTotal(0);
    setLineaPage(1);
    setLineaStatus('idle');
  }

  // HU #12411 — en consulta, «Archivos finales» ve/descarga por la ruta de red (nunca preview-url).
  const preview = useAttachmentPreview(instanceId, tenantId, { consultaMode });

  useEffect(() => {
    if (!open || !instanceId) {
      if (!open) detailInstanceRef.current = null;
      return;
    }
    let cancelled = false;
    const instanceChanged = detailInstanceRef.current !== instanceId;
    const load = async () => {
      setLoading(true);
      setError(null);
      // HU #12726 (C.4) — al cambiar de trámite no reutilizar el detalle anterior; en refetch
      // del mismo id conservar datos en pantalla (skeleton/labels estables) y refrescar al terminar.
      if (instanceChanged) setDetail(null);
      try {
        // HU #12362 — el trámite de un hijo solo existe para la cabeza en la ruta consolidada.
        const data = consultaMode
          ? await tramitesClient.getNetworkInstance(instanceId)
          : await tramitesClient.getInstance(instanceId, tenantId);
        if (!cancelled) {
          setDetail(data ?? null);
          detailInstanceRef.current = instanceId;
        }
      } catch (e: unknown) {
        if (!cancelled) {
          setError(
            describirErrorDeSeccion(e, consultaMode, 'No se pudo cargar el trámite.').mensaje,
          );
          if (instanceChanged) setDetail(null);
        }
      } finally {
        if (!cancelled) setLoading(false);
      }
    };
    void load();
    return () => {
      cancelled = true;
    };
  }, [open, instanceId, tenantId, detailReloadKey, consultaMode]);

  useEffect(() => {
    if (!open || !instanceId || consultaMode || panelTracking !== 'timeline') return;
    let cancelled = false;
    const load = async () => {
      setLineaStatus('loading');
      try {
        const res = tenantId
          ? await tramitesClient.getStatusHistory(instanceId, 1, 20, tenantId)
          : await tramitesClient.getStatusHistory(instanceId, 1, 20);
        if (cancelled) return;
        setLineaRows(res?.modificaciones ?? []);
        setLineaTotal(res?.modificacionesTotal ?? res?.modificaciones?.length ?? 0);
        setLineaPage(1);
        setLineaStatus('ok');
      } catch {
        if (!cancelled) setLineaStatus('error');
      }
    };
    void load();
    return () => {
      cancelled = true;
    };
  }, [open, instanceId, tenantId, consultaMode, panelTracking, detailReloadKey]);

  const cargarMasLinea = useCallback(async () => {
    if (!instanceId || lineaStatus === 'loading' || lineaRows.length >= lineaTotal) return;
    const next = lineaPage + 1;
    setLineaStatus('loading');
    try {
      const res = tenantId
        ? await tramitesClient.getStatusHistory(instanceId, next, 20, tenantId)
        : await tramitesClient.getStatusHistory(instanceId, next, 20);
      const chunk = res?.modificaciones ?? [];
      setLineaRows((prev) => {
        const byId = new Map(prev.map((row) => [row.id, row]));
        for (const row of chunk) byId.set(row.id, row);
        return [...byId.values()];
      });
      setLineaTotal(res?.modificacionesTotal ?? lineaTotal);
      setLineaPage(next);
      setLineaStatus('ok');
    } catch {
      setLineaStatus('error');
    }
  }, [instanceId, lineaPage, lineaRows.length, lineaStatus, lineaTotal, tenantId]);

  useEffect(() => {
    if (!open || !instanceId) return;
    let cancelled = false;
    const load = async () => {
      setAttLoading(true);
      setAttError(null);
      setAttFueraDeAlcance(false);
      try {
        // HU #12411 — el trámite de un hijo solo existe para la cabeza en la ruta consolidada
        // (contrato B5 #12410); el propio sigue por la ruta de hoy.
        const list = consultaMode
          ? await tramitesClient.getNetworkAttachments(instanceId)
          : await tramitesClient.getAttachments(instanceId, tenantId);
        if (!cancelled) setAttachments(list);
      } catch (e: unknown) {
        if (!cancelled) {
          const descrito = describirErrorDeSeccion(
            e,
            consultaMode,
            'No se pudieron cargar los archivos finales.',
            COPY_DOCUMENTOS_FUERA_DE_ALCANCE,
          );
          setAttError(descrito.mensaje);
          setAttFueraDeAlcance(descrito.fueraDeAlcance);
          setAttachments([]);
        }
      } finally {
        if (!cancelled) setAttLoading(false);
      }
    };
    void load();
    return () => {
      cancelled = true;
    };
  }, [open, instanceId, tenantId, attReloadKey, consultaMode]);

  useEffect(() => {
    if (!open || !instanceId || panelTracking !== 'identidad') return;
    // HU #12362 — el expediente biométrico solo existe por la ruta propia; para un trámite de un
    // hijo el servidor responde 404 por diseño. No se pide: el panel pinta el copy del AC3.
    if (consultaMode) return;
    let cancelled = false;
    const load = async () => {
      setIdentidadLoading(true);
      setIdentidadError(null);
      try {
        const res = await tramitesClient.listBiometricExpediente(instanceId, tenantId);
        if (!cancelled) {
          setValidations(res.validations);
          setFirmaBaulPartes(res.firmaBaulPartes ?? []);
        }
      } catch (e: unknown) {
        if (!cancelled) {
          setIdentidadError(
            e instanceof Error ? e.message : 'No se pudo cargar la trazabilidad de identidad.',
          );
          setValidations([]);
          setFirmaBaulPartes([]);
        }
      } finally {
        if (!cancelled) setIdentidadLoading(false);
      }
    };
    void load();
    return () => {
      cancelled = true;
    };
  }, [open, instanceId, tenantId, panelTracking, identidadReloadKey, consultaMode]);

  const reintentarDetalle = useCallback(() => setDetailReloadKey((k) => k + 1), []);
  /** Carga inicial sin datos previos — en refetch se conserva el detalle en pantalla (C.4). */
  const detailInitialLoad = loading && !detail;

  const title = item ? resolveTitle(item) : 'Detalle del trámite';
  /** HU #12362 — razón social del hijo dueño del trámite, si viaja en la fila o en el detalle. */
  const tenantNameRed =
    (item as { tenantName?: string | null } | null)?.tenantName ??
    (detail as { tenantName?: string | null } | null)?.tenantName ??
    item?.companiaNombre ??
    null;
  const pasos = item ? PASOS_POR_MODALIDAD[item.modalidad] : PASOS_POR_MODALIDAD.TRASPASO;
  const pasoActivoIndex = Math.max(
    0,
    pasos.findIndex((p) => p.id === seccion),
  );
  const pasoActivo = pasos[pasoActivoIndex];
  const StepIcon = pasoActivo?.Icon ?? ICONO_DOCUMENTO;
  const estadoVigente = detail?.status ?? item?.estado;
  const rejectedFromVigente = detail?.rejectedFrom ?? item?.rejectedFrom;
  const estadoHdr =
    item && estadoVigente
      ? detalleEstadoHeader(estadoVigente, rejectedFromVigente)
      : null;
  const systemAttachments = attachments.filter((a) => a.source === 'system');

  // Subsanación: `rechazado` es el único estado con vuelta a la edición (el backend responde 409
  // `not_rechazado` en cualquier otro). Con el flag ya encendido no se vuelve a activar: solo se
  // retoma. Sin `onAbrirAsistente` no se ofrece nada, porque activar sin poder editar deja peor.
  const subsanacionActiva = !!item?.subsanacionActiva;
  const puedeSubsanar =
    !readOnly && !!onAbrirAsistente && !!item && !!instanceId && item.estado === 'rechazado';
  const ofreceActivar = puedeSubsanar && !subsanacionActiva;
  const ofreceRetomar = puedeSubsanar && subsanacionActiva;

  /**
   * HU #12573/#12574 (Feature #12565) — reubicado desde `TramiteWizard` (2026-09-16): `abreAsistente`
   * en `TramitesTable` nunca es `true` para `aprobado`, así que el botón allí era inalcanzable por
   * navegación normal (solo por URL directa con el GUID de la instancia). Mismo componente, AC1-AC3
   * intactos — el gate de rol vive DENTRO de `RevocationRequestButton` (usePermissions), así que se
   * renderiza igual para cualquier rol y él decide habilitado/deshabilitado.
   * Se oculta del todo si ya hay una solicitud activa: a diferencia del wizard (que solo se apaga con
   * el estado local `justRequested`, reseteable al re-montar), este modal ya trae
   * `detail.activeRevocationRequest` (lo usa el badge del header), así que no depende de ese estado
   * local ni puede quedar "falso habilitado" tras reabrir el modal.
   */
  const puedeSolicitarRevocatoria =
    !readOnly && !!instanceId && item?.estado === 'aprobado' && !detail?.activeRevocationRequest;

  /**
   * El intento MÁS RECIENTE de revocatoria terminó rechazado (`detail.lastRevocationDecision`, ver
   * `GetProcedureInstanceHandler.BuildLastRevocationDecisionAsync`). Cuando es así, el botón de
   * reintentar se muda al aviso del rechazo (con su motivo al lado, que es el contexto que importa
   * para decidir si reintentar) y deja de vivir en el aviso genérico de "Trámite aprobado" — un
   * mismo botón en dos avisos a la vez era ruido, no ayuda.
   */
  const revocationFueRechazada = detail?.lastRevocationDecision?.status === 'rechazada';

  /**
   * Enciende el flag si hace falta y salta al asistente. El POST es idempotente desde la UI: si la
   * subsanación ya está activa se omite, para que "Continuar" no choque contra el 409 de reactivar.
   */
  const irASubsanar = async () => {
    if (!item || !instanceId || abriendoSubsanacion) return;
    setAbriendoSubsanacion(true);
    setSubsanarError(null);
    try {
      if (!subsanacionActiva) await tramitesClient.startSubsanacion(instanceId, tenantId);
      onAbrirAsistente?.(item);
    } catch (err) {
      setSubsanarError(
        err instanceof Error ? err.message : 'No se pudo iniciar la subsanación.',
      );
      setAbriendoSubsanacion(false);
    }
  };

  const toggleTracking = (panel: Exclude<PanelTracking, null>) => {
    setPanelTracking((prev) => (prev === panel ? null : panel));
  };

  const selectSeccion = (id: SeccionId) => {
    setSeccion(id);
    setPanelTracking(null);
  };

  const pasosStepper = pasos.map((paso, i) => {
    const esUltimo = i === pasos.length - 1;
    return {
      id: paso.id,
      label: paso.label,
      Icon: paso.Icon,
      // El modal no sabe si hay cotización: un check verde diría que sí (HU #15308).
      completo: paso.id === 'cotizacion' ? false : esUltimo ? item?.estado === 'aprobado' : true,
    };
  });

  const header = item
    ? ({ titleId }: { titleId: string }) => (
        <div className="flex flex-wrap items-start justify-between gap-3 px-1 py-2">
          <div className="min-w-0">
            <div className="flex flex-wrap items-center gap-2">
              <h2
                id={titleId}
                className="text-[22px] font-bold leading-tight"
                style={{ color: 'var(--di-heading)' }}
              >
                {title}
              </h2>
              {estadoHdr ? (
                <button
                  type="button"
                  onClick={() => toggleTracking('timeline')}
                  aria-pressed={panelTracking === 'timeline'}
                  aria-label={`Estado: ${estadoHdr.label}. Ver línea de tiempo del trámite`}
                  title="Ver línea de tiempo del trámite"
                  className={`${estadoChipClass(estadoVigente)} inline-flex items-center gap-1.5 rounded-full border py-1 ${ESTADO_ICONO[estadoVigente as EstadoTramite] ? 'pl-1 pr-3' : 'px-3'} text-[12px] font-bold transition hover:opacity-90 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2`}
                  style={{
                    background: estadoChipStyle(estadoVigente).bg,
                    color: estadoChipStyle(estadoVigente).color,
                    borderColor: estadoChipStyle(estadoVigente).border,
                  }}
                >
                  {/* HU #14482: el icono de línea sigue en el DOM pero oculto. UI Kit 2026: delante del texto va el
                      disco del estado del kit (decorativo). Es un botón, así que conserva la píldora y no toma la
                      punta de `.kit-etiqueta`: su recorte se comería el anillo de foco. */}
                  <estadoHdr.Icon className="hidden" aria-hidden="true" />
                  {ESTADO_ICONO[estadoVigente as EstadoTramite] ? (
                    // eslint-disable-next-line @next/next/no-img-element -- disco estático del kit
                    <img src={ESTADO_ICONO[estadoVigente as EstadoTramite]} alt="" aria-hidden="true" width={20} height={20} className="h-5 w-5 shrink-0" />
                  ) : null}
                  {estadoHdr.label}
                </button>
              ) : null}
              {/* HU #12575 (Feature #12565, AC1) — badge SECUNDARIO de sub-estado de revocatoria:
                  ortogonal al chip principal de arriba (que sigue "Aprobado", ADR-0022). Reutiliza
                  StatusBadge (mismo componente que el distintivo de "Solo consulta" de abajo) en vez de
                  un sistema de color nuevo, justo para que se lea como secundario/distinto del chip
                  sólido de estado. */}
              {detail?.activeRevocationRequest ? (
                <StatusBadge
                  tone={revocationRequestTone(detail.activeRevocationRequest.status) ?? 'neutral'}
                  label={revocationRequestLabel(detail.activeRevocationRequest.status) ?? 'Revocatoria en curso'}
                  ariaLabel={`Sub-estado de revocatoria: ${
                    revocationRequestLabel(detail.activeRevocationRequest.status) ?? 'en curso'
                  }`}
                />
              ) : null}
              {/* HU #12362 — distintivo del modo consulta: texto + icono, no solo color. */}
              {consultaMode ? (
                <StatusBadge
                  tone="neutral"
                  ariaLabel={`${ETIQUETA_SOLO_CONSULTA}: trámite de un cliente de la red`}
                  label={
                    <span className="inline-flex items-center gap-1">
                      <Icono nombre="ojo" className="h-3.5 w-3.5" />
                      {ETIQUETA_SOLO_CONSULTA}
                    </span>
                  }
                />
              ) : null}
            </div>
            <p className="mt-1 text-[12px]" style={{ color: 'var(--muted-foreground)' }}>
              <span className="font-mono">{item.referenceNumber}</span> · {item.placa ?? '—'} ·
              Responsable: {item.gestorNombre ?? '—'}
              {consultaMode && tenantNameRed ? ` · Cliente: ${tenantNameRed}` : ''}
            </p>
          </div>
          <div className="flex flex-wrap items-center gap-2">
            {(
              [
                ['identidad', 'Trazabilidad de Identidad'],
                ['timeline', 'Línea de Tiempo del Trámite'],
              ] as const
            ).map(([key, label]) => {
              const active = panelTracking === key;
              return (
                <button
                  key={key}
                  type="button"
                  onClick={() => toggleTracking(key)}
                  aria-pressed={active}
                  className="min-h-9 rounded-[10px] border px-3 py-2 text-xs font-semibold transition hover:bg-[var(--di-accent-soft)] focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2"
                  style={
                    active
                      ? { background: 'var(--di-accent-soft)', borderColor: 'var(--di-action)', color: 'var(--di-action)' }
                      : { borderColor: 'var(--di-border)', color: 'var(--di-text-secondary)', background: 'var(--di-surface-elevated)' }
                  }
                >
                  {label}
                </button>
              );
            })}
            <button
              type="button"
              onClick={onClose}
              aria-label="Cerrar"
              className="rounded-xl border border-border bg-card p-2"
            >
              <Icono nombre="cerrar" className="h-4 w-4" />
            </button>
          </div>
        </div>
      )
    : undefined;

  return (
    <ConsultaModeProvider
      consultaMode={consultaMode}
      // HU #12362 — en consulta las secciones leen del detalle consolidado (actores, campos) en
      // vez de pedir por rutas propias que el servidor rechaza para un trámite de un hijo.
      detalle={detail}
      detalleLoading={detailInitialLoad}
      detalleError={error}
      reintentarDetalle={reintentarDetalle}
    >
      <DetalleTramiteShell open={open} onClose={onClose} title={title} header={header}>
        {!item ? (
          <p className="py-6 text-center text-xs opacity-70">No se encontró información del trámite.</p>
        ) : (
          <div className="flex flex-col gap-3">
            {/* El rechazo es el bloqueo, así que su aviso es también donde vive la salida: activar
                la subsanación. Si el trámite está rechazado pero el OT no dejó motivo, el aviso se
                pinta igual — sin él la acción no tendría dónde vivir.
                Bug: `ultimoRechazoMotivo` es histórico (no se limpia al subsanar y aprobar), así que
                antes este aviso seguía apareciendo como si el rechazo fuera VIGENTE en un trámite ya
                Aprobado que superó ese rechazo hace rato. Ahora exige `estado === 'rechazado'`, igual
                que `ofreceActivar` (ver `puedeSubsanar` arriba) — los dos hablan del MISMO bloqueo
                actual, nunca de uno ya resuelto. */}
            {(item.estado === 'rechazado' && item.ultimoRechazoMotivo?.trim()) || ofreceActivar ? (
              <InlineAlert
                tone="error"
                title="Rechazado por el Organismo de Tránsito"
                action={
                  ofreceActivar ? (
                    <BotonSubsanacion
                      label="Subsanar trámite"
                      loading={abriendoSubsanacion}
                      onClick={() => void irASubsanar()}
                    />
                  ) : undefined
                }
              >
                {(item.estado === 'rechazado' && item.ultimoRechazoMotivo?.trim()) ??
                  'El organismo devolvió el trámite sin registrar un motivo. Actívale la subsanación para corregirlo y volver a radicarlo.'}
                {subsanarError ? (
                  <span className="mt-1 block font-semibold">{subsanarError}</span>
                ) : null}
              </InlineAlert>
            ) : null}
            {item.subsanacionActiva ? (
              <InlineAlert
                tone="warning"
                title="En subsanación"
                action={
                  ofreceRetomar ? (
                    <BotonSubsanacion
                      label="Continuar la subsanación"
                      loading={abriendoSubsanacion}
                      onClick={() => void irASubsanar()}
                    />
                  ) : undefined
                }
              >
                Este trámite tiene una subsanación activa: se está editando sin volver a borrador.
                {subsanarError && !ofreceActivar ? (
                  <span className="mt-1 block font-semibold">{subsanarError}</span>
                ) : null}
              </InlineAlert>
            ) : null}
            {/* HU #12573/#12574 (Feature #12565) — mismo copy que READ_ONLY_NOTICE['aprobado'] del
                wizard, para no tener dos textos distintos describiendo el mismo estado.
                Feature #12565 (ajuste UX) — UN solo aviso para el estado 'aprobado', no dos: si el
                intento MÁS RECIENTE de revocatoria fue rechazado, este aviso absorbe esa noticia (con
                su motivo, fecha y el botón de reintentar) en vez de vivir separada en un segundo
                aviso debajo. El "Trámite aprobado — solo visualización" genérico sigue siendo cierto
                de fondo, así que no desaparece: cambia de tono/título/cuerpo, no de condición. */}
            {item.estado === 'aprobado' && !readOnly ? (
              revocationFueRechazada && detail?.lastRevocationDecision ? (
                <InlineAlert
                  tone="warning"
                  title="Solicitud de revocatoria rechazada"
                  action={
                    puedeSolicitarRevocatoria ? (
                      <RevocationRequestButton
                        instanceId={instanceId as string}
                        tenantId={tenantId}
                        eligibility={detail?.revocationEligibility}
                        onRequested={() => reintentarDetalle()}
                      />
                    ) : undefined
                  }
                >
                  El organismo de tránsito rechazó la solicitud de revocatoria; el trámite permanece
                  Aprobado — solo visualización, puedes consultarlo y descargarlo.
                  {detail.lastRevocationDecision.decisionReason?.trim() ? (
                    <p className="mt-1 font-medium">
                      Motivo: {detail.lastRevocationDecision.decisionReason}
                    </p>
                  ) : null}
                  <p className="mt-1 text-[11px] opacity-70">
                    Decidido el{' '}
                    {formatFechaHora(new Date(detail.lastRevocationDecision.decidedAt))}
                  </p>
                </InlineAlert>
              ) : (
                <InlineAlert
                  tone="success"
                  title="Trámite aprobado — solo visualización"
                  action={
                    puedeSolicitarRevocatoria ? (
                      <RevocationRequestButton
                        instanceId={instanceId as string}
                        tenantId={tenantId}
                        eligibility={detail?.revocationEligibility}
                        onRequested={() => reintentarDetalle()}
                      />
                    ) : undefined
                  }
                >
                  El organismo de tránsito lo aprobó. Su documentación es definitiva: puedes
                  consultarla y descargarla. Solo cambia si un administrador actualiza un documento.
                </InlineAlert>
              )
            ) : null}
            {/* Feature #12565 — deja un rastro de la revocatoria APROBADA en el detalle: sin esto, el
                trámite pasaba a 'revocado' sin decir cuándo ni con qué motivo. El caso 'rechazada' ya
                lo absorbió el aviso de arriba (el trámite sigue 'aprobado'); este solo puede coexistir
                con él en el código, nunca en pantalla — un mismo trámite no está a la vez 'aprobado' y
                'revocado'. */}
            {detail?.lastRevocationDecision?.status === 'aprobada' ? (
              <InlineAlert tone="error" title="Trámite revocado">
                El organismo de tránsito aprobó la revocatoria: la placa/VIN quedaron libres y la
                documentación anterior es histórica.
                <p className="mt-1 text-[11px] opacity-70">
                  Decidido el{' '}
                  {formatFechaHora(new Date(detail.lastRevocationDecision.decidedAt))}
                </p>
              </InlineAlert>
            ) : null}
            {item.isPaused ? (
              <InlineAlert tone="warning" title="Trámite pausado">
                {item.pausedObservation?.trim() || 'Este trámite está pausado y no avanza hasta reanudarlo.'}
              </InlineAlert>
            ) : null}
            {estadoHdr?.alert &&
            // Feature #12565 — 'revocado' ya lo anuncia el aviso de `lastRevocationDecision` de
            // arriba, con motivo y fecha: el genérico de la cabecera sería el mismo texto dos veces.
            detail?.lastRevocationDecision?.status !== 'aprobada' &&
            !item.ultimoRechazoMotivo?.trim() &&
            // Rechazado sin motivo ya se anuncia arriba, en el aviso que trae "Subsanar trámite":
            // sin esto saldrían dos avisos seguidos diciendo lo mismo.
            !ofreceActivar &&
            !item.subsanacionActiva &&
            !item.isPaused ? (
              <InlineAlert tone={estadoHdr.pendiente ? 'pending' : 'warning'}>
                {estadoHdr.alert}
              </InlineAlert>
            ) : null}

            {/* HU #14482 — resumen de la propuesta (vehículo y fichas) con los pasos de sección
                integrados tras la línea divisoria. Con un panel de seguimiento abierto el resumen se
                oculta, como la antigua columna del vehículo, y los pasos quedan en su tarjeta: pulsar
                uno cierra el panel. */}
            {(() => {
              const stepper = (
                <DetalleStepper
                  pasos={pasosStepper}
                  pasoActivoId={panelTracking ? '' : seccion}
                  onSelect={(id) => selectSeccion(id as SeccionId)}
                  integrado={!panelTracking}
                />
              );
              return panelTracking ? stepper : (
                <DetalleResumen
                  item={item}
                  detalle={detail}
                  pasos={stepper}
                  observacionFur={
                    instanceId && detail ? (
                      <FurObservacionesBloque
                        instanceId={instanceId}
                        tenantId={tenantId}
                        estado={estadoVigente}
                        valor={
                          detail.fieldValues?.find((f) => f.fieldKey === FUR_OBSERVATIONS_KEY)?.valueText
                        }
                        soloLectura={readOnly}
                        onGuardado={() => setDetailReloadKey((k) => k + 1)}
                      />
                    ) : null
                  }
                />
              );
            })()}

            <div className="mt-3 grid grid-cols-1 items-stretch gap-4 lg:grid-cols-12">
              {panelTracking === 'timeline' ? (
                <div className="lg:col-span-12">
                  {detailInitialLoad ? (
                    <SeccionCargando etiqueta="Cargando línea de tiempo" filas={3} />
                  ) : error && !detail ? (
                    <SeccionError
                      mensaje={error}
                      contexto="la línea de tiempo"
                      onReintentar={() => setDetailReloadKey((k) => k + 1)}
                    />
                  ) : !consultaMode && lineaStatus === 'loading' && lineaRows.length === 0 ? (
                    <SeccionCargando etiqueta="Cargando línea de tiempo" filas={3} />
                  ) : (
                    <div className="space-y-3">
                    <TimelineTrackPanel
                      title="Línea de tiempo del trámite"
                      // Bug #12376, defecto 4 — la reasignación de gestor no es un cambio de estado,
                      // pero sí pertenece al historial general del trámite. HU #12575 (AC2) — la
                      // solicitud de revocatoria tampoco cambia el status principal (ADR-0022) y se
                      // agrega aquí por la misma razón. Bug #13780 — la decisión (aprobada o
                      // rechazada) tampoco cambia el estado cuando el organismo rechaza, y el
                      // mapper ya sabe pintarla: sin estos dos tipos el rechazo no aparecía en
                      // esta línea de tiempo. `mergeTimelineNodesByTimestamp` (y no un simple
                      // spread) porque concatenar dos listas ya ordenadas NO ordena la unión: una
                      // solicitud de revocatoria ocurre siempre ANTES de que el status pase a
                      // 'revocado', pero como es un evento aparte vivía en la segunda lista y salía
                      // pintada DESPUÉS del hito 'Revocado' en pantalla.
                      nodes={
                        !consultaMode && lineaRows.length > 0 && lineaStatus !== 'idle'
                          ? mapModificacionesToTimelineNodes(lineaRows)
                          : mergeTimelineNodesByTimestamp(
                              mapStatusHistoryToTimelineNodes(detail?.statusHistory ?? []),
                              mapEventsToTimelineNodes(
                                (detail?.events ?? []).filter(
                                  (e) =>
                                    e.tipo === 'reasignar_gestor_admin' ||
                                    e.tipo === 'revocatoria_solicitada' ||
                                    e.tipo === 'revocatoria_aprobada' ||
                                    e.tipo === 'revocatoria_rechazada' ||
                                    e.tipo === 'observacion_fur_actualizada' ||
                                    e.tipo === 'solicitud_operaciones_creada' ||
                                    e.tipo === 'solicitud_superadmin_aprobada' ||
                                    e.tipo === 'solicitud_superadmin_rechazada',
                                ),
                              ),
                            )
                      }
                      // Bug #14604 — abre el archivo nuevo o el anterior de un documento actualizado.
                      onVerDocumento={(a) =>
                        void preview.open({ ...a, mimetype: mimetypeDe(a.filename) })
                      }
                      emptyMessage="Sin eventos registrados todavía."
                      // Épica #14781 — sin descarga en consulta (red de la cabeza) ni antes de que la 1.ª página cargue. Si falla «Ver más»
                      // con filas ya cargadas, la descarga sigue: el PDF lo lee todo del servidor, no de lo que hay en pantalla.
                      onDescargarPdf={
                        !consultaMode && instanceId && (lineaStatus === 'ok' || lineaRows.length > 0)
                          ? async () => {
                              const { blob, filename } = await tramitesClient.downloadTrackingPdf(instanceId, tenantId);
                              guardarBlob(blob, filename);
                              return filename;
                            }
                          : undefined
                      }
                      motivoSinDescarga={
                        !consultaMode && lineaStatus === 'error' && lineaRows.length === 0
                          ? 'No se ofrece descarga exitosa: el tracking no cargó en pantalla.'
                          : undefined
                      }
                    />
                    {!consultaMode && lineaRows.length > 0 && lineaRows.length < lineaTotal ? (
                      <button
                        type="button"
                        onClick={() => void cargarMasLinea()}
                        disabled={lineaStatus === 'loading'}
                        className="rounded-xl border px-3 py-1.5 text-xs font-semibold transition hover:bg-flit-brand/10 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2 disabled:cursor-not-allowed disabled:opacity-60"
                        style={{ borderColor: 'var(--border)', color: 'var(--color-flit-brand)' }}
                      >
                        {lineaStatus === 'loading' ? 'Cargando…' : 'Ver más'}
                      </button>
                    ) : null}
                    </div>
                  )}
                </div>
              ) : panelTracking === 'identidad' ? (
                <div className="lg:col-span-12">
                  {consultaMode ? (
                    // HU #12362 (AC3) — sin petición, sin error técnico ni reintento.
                    <p className="text-xs text-muted-foreground" role="status">
                      {COPY_SECCION_FUERA_DE_ALCANCE}
                    </p>
                  ) : identidadLoading ? (
                    <SeccionCargando etiqueta="Cargando trazabilidad de identidad" filas={3} />
                  ) : identidadError ? (
                    <SeccionError
                      mensaje={identidadError}
                      contexto="la trazabilidad de identidad"
                      onReintentar={() => setIdentidadReloadKey((k) => k + 1)}
                    />
                  ) : (
                    <TimelineTrackPanel
                      title="Trazabilidad de identidad"
                      nodes={[
                        ...mapIdentidadToTimelineNodes(
                          item.modalidad,
                          validations,
                          firmaBaulPartes,
                        ),
                        // Bug #12376, defecto 3 — el reenvío administrativo queda como evento
                        // ADICIONAL, sin reemplazar el correo del registro que ya pinta el nodo de
                        // identidad de arriba. Bug #14634 — el rechazo de una revisión también: el nodo
                        // de arriba solo muestra el estado VIGENTE, y al aprobar un intento posterior
                        // el motivo de ese rechazo desaparecería si no se pinta este evento.
                        ...mapEventsToTimelineNodes(
                          (detail?.events ?? []).filter(
                            (e) =>
                              e.tipo === 'reenvio_validacion_admin' ||
                              e.tipo === 'identidad_manual_rechazada' ||
                              e.tipo === 'identidad_solicitada' ||
                              e.tipo === 'identidad_ayuda_solicitada',
                          ),
                        ),
                      ]}
                      emptyMessage="Este trámite todavía no tiene validación de identidad iniciada."
                    />
                  )}
                </div>
              ) : (
                <>
                  <div className="flex min-w-0 flex-col gap-4 lg:col-span-12">
                    <div className="flex items-center gap-2">
                      <StepIcon className="h-4 w-4 shrink-0" style={{ color: BLUE }} aria-hidden="true" />
                      <h3 className="text-sm font-bold" style={{ color: BLUE }}>
                        {pasoActivoIndex + 1}. {pasoActivo?.label}
                      </h3>
                    </div>

                    <div
                      role="tabpanel"
                      id={`detalle-panel-${seccion}`}
                      aria-labelledby={`detalle-tab-${seccion}`}
                      className={`flex min-w-0 flex-col gap-4 ${seccion !== 'expediente' ? '[&>*]:h-full' : ''}`}
                    >
                      {seccion !== 'expediente' && instanceId ? (
                        <>
                          {seccion === 'documentos' ? (
                            <TramiteDetalleDocumentos
                              instanceId={instanceId}
                              tenantId={tenantId}
                              item={item}
                            />
                          ) : null}
                          {seccion === 'actores' ? (
                            <>
                              <TramiteDetalleActores
                                instanceId={instanceId}
                                tenantId={tenantId}
                                item={item}
                              />
                              <TramiteDetalleIdentidad
                                instanceId={instanceId}
                                tenantId={tenantId}
                                item={item}
                              />
                            </>
                          ) : null}
                          {seccion === 'vehiculo' ? (
                            <TramiteDetalleVehiculo
                              instanceId={instanceId}
                              tenantId={tenantId}
                              item={item}
                            />
                          ) : null}
                          {seccion === 'cotizacion' ? (
                            <div className="flex flex-col gap-4">
                              <TramiteDetalleCotizacion
                                instanceId={instanceId}
                                tenantId={tenantId}
                                item={item}
                                estado={estadoVigente ?? null}
                                procedureTypeId={detail?.procedureTypeId}
                                readOnly={readOnly}
                                recarga={recargaCotizacion}
                              />
                              {esSuperAdmin && !consultaMode ? (
                                <TramiteDetalleConciliacion
                                  instanceId={instanceId}
                                  tenantId={tenantId}
                                  estado={estadoVigente ?? null}
                                  readOnly={readOnly}
                                  onCambio={recargarCotizacion}
                                />
                              ) : null}
                            </div>
                          ) : null}
                          {seccion === 'comercial' ? (
                            <TramiteDetalleComercial
                              instanceId={instanceId}
                              tenantId={tenantId}
                              item={item}
                            />
                          ) : null}
                        </>
                      ) : null}

                      {seccion === 'expediente' ? (
                        <div className="grid grid-cols-1 items-stretch gap-4 md:grid-cols-2">
                          <div className="flex flex-col gap-4">
                            {instanceId ? (
                              <TramiteDetalleIdentidad
                                instanceId={instanceId}
                                tenantId={tenantId}
                                item={item}
                              />
                            ) : null}
                            <section className={`${DETALLE_CARD}`}>
                              <h4 className="mb-3 text-sm font-semibold" style={{ color: NAVY }}>
                                Archivos finales
                              </h4>
                              {attLoading ? (
                                <SeccionCargando etiqueta="Cargando archivos finales" filas={2} />
                              ) : null}
                              {!attLoading && attError && attFueraDeAlcance ? (
                                // HU #12362 (AC3) — sin error técnico ni reintento.
                                <p className="text-xs opacity-70" role="status">
                                  {attError}
                                </p>
                              ) : null}
                              {!attLoading && attError && !attFueraDeAlcance ? (
                                <SeccionError
                                  mensaje={attError}
                                  contexto="los archivos finales"
                                  onReintentar={() => setAttReloadKey((k) => k + 1)}
                                />
                              ) : null}
                              {!attLoading && !attError && systemAttachments.length === 0 ? (
                                <p className="text-xs opacity-70">
                                  Este trámite aún no tiene archivos finales generados por el sistema.
                                </p>
                              ) : null}
                              {!attLoading && !attError && systemAttachments.length > 0 ? (
                                <ul className="space-y-2" aria-label="Archivos finales del trámite">
                                  {systemAttachments.map((a) => (
                                    <li
                                      key={a.id}
                                      className="flex items-center justify-between gap-2 rounded-xl border px-3 py-2 border-border"
                                    >
                                      <span className="min-w-0">
                                        <span className="block truncate text-xs font-medium">{a.filename}</span>
                                        <span className="block truncate font-mono text-xs opacity-70">
                                          SHA-256 · {a.sha256}
                                        </span>
                                      </span>
                                      {/* HU #12411 — en consulta la descarga va por la ruta de
                                          red (el hook decide); la UI es la misma que la propia. */}
                                      <button
                                        type="button"
                                        onClick={() => void preview.download(a)}
                                        aria-label={`Descargar ${a.filename}`}
                                        title="Descargar"
                                        className="shrink-0 rounded-lg border p-1.5 transition hover:bg-flit-brand/10 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand border-border"
                                        style={{ color: BLUE }}
                                      >
                                        <Icono nombre="nube-bajar" className="h-3.5 w-3.5" />
                                      </button>
                                    </li>
                                  ))}
                                </ul>
                              ) : null}
                              {/* 503 audit_unavailable (consulta): mismo aviso con «Reintentar». */}
                              <AvisoDescargaFallida preview={preview} className="mt-3" />
                            </section>
                          </div>

                          <div className="h-full min-h-0">
                            {detailInitialLoad ? (
                              <SeccionCargando etiqueta="Cargando historial" filas={3} />
                            ) : error && !detail ? (
                              <SeccionError
                                mensaje={error}
                                contexto="el historial de auditoría"
                                onReintentar={() => setDetailReloadKey((k) => k + 1)}
                              />
                            ) : !consultaMode && instanceId ? (
                              <section className={`${DETALLE_CARD} h-full`} aria-label="Trazabilidad cronológica del trámite">
                                <ModificacionesBitacora
                                  instanceId={instanceId}
                                  tenantId={tenantId}
                                  embebida
                                />
                              </section>
                            ) : (
                              <DetalleHistorialAuditoria
                                statusHistory={detail?.statusHistory ?? []}
                                referenceNumber={item.referenceNumber}
                              />
                            )}
                          </div>
                        </div>
                      ) : null}
                    </div>
                  </div>
                </>
              )}
            </div>

            {/* Ola muro-gestor — tarjeta «Mensajes del trámite» por viewer (spec-ui §1):
                - SuperAdmin ⇒ sus tres pestañas (B5), también en consulta: nunca monta «gestor-cabeza» (CR-fe1-1);
                  con el modal en `readOnly` todos sus hilos van en solo lectura (decisión 2026-12-14);
                - cabeza de red en consulta ⇒ los dos hilos del gestor de su hija, solo lectura (B4, A-3);
                - usuario de la empresa ⇒ sus hilos con el organismo y la plataforma (A5, decisión D-2); si el
                  modal se abre en `readOnly` (p. ej. Historial por placa) la tarjeta va en solo lectura
                  (decisión de producto 2026-12-14). */}
            {esSuperAdmin && instanceId ? (
              <div className="mt-4" data-testid="superadmin-muro-mensajes-section">
                <TramiteMuroMensajesCard
                  procedureInstanceId={instanceId}
                  viewer="superadmin"
                  readOnly={readOnly}
                  initialHilo={initialHilo}
                />
              </div>
            ) : consultaMode && instanceId ? (
              <div className="mt-4" data-testid="cabeza-muro-mensajes-section">
                <TramiteMuroMensajesCard
                  procedureInstanceId={instanceId}
                  viewer="gestor-cabeza"
                  initialHilo={initialHilo}
                />
              </div>
            ) : instanceId ? (
              <div className="mt-4" data-testid="gestor-muro-mensajes-section">
                <TramiteMuroMensajesCard
                  procedureInstanceId={instanceId}
                  viewer="gestor"
                  readOnly={readOnly}
                  initialHilo={initialHilo}
                />
              </div>
            ) : null}
          </div>
        )}
      </DetalleTramiteShell>

      <AttachmentPreview preview={preview} />
    </ConsultaModeProvider>
  );
}
