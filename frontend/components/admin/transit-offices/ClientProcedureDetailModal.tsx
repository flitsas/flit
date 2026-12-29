"use client";

import { useEffect, useId, useRef, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { buttonClass } from "@flit/ui/Button";
import { StatusBadge } from "@/components/atom/StatusBadge";
import {
  descargarOtTrackingPdf,
  fetchOtClientProcedure,
  fetchOtDocuments,
  type OtApiScope,
  type OtProcedureAttachment,
} from "@/lib/api/admin-ot";
import type { OtClientProcedure, OtClientProcedureModificacion } from "@/lib/api/types-ot";
import type { StatusHistory, StatusHistoryModification } from "@/lib/api/types/procedure-runtime";
import { TimelineTrackPanel } from "@/components/operacion/detalle/TimelineTrackPanel";
import {
  mapModificacionesToTimelineNodes,
  mapStatusHistoryToTimelineNodes,
  mergeTimelineNodesByTimestamp,
} from "@/components/operacion/detalle/timeline-mappers";
import { OtDetalleAcordeon } from "./detalle/OtDetalleAcordeon";
import { OtDetalleActores } from "./detalle/OtDetalleActores";
import { OtDetalleShell } from "./detalle/OtDetalleShell";
import { OtDetalleTramiteVehiculo } from "./detalle/OtDetalleTramiteVehiculo";
import { OtDetalleDocumentos } from "./detalle/OtDetalleDocumentos";
import { useOtVisorArchivo } from "./detalle/useOtVisorArchivo";
import { OtCargando } from "./detalle/OtDetallePrimitivos";
import { TramiteMuroMensajesCard } from "@/components/tramites/mensajes/TramiteMuroMensajesCard";
import { usePermissions } from "@/hooks/usePermissions";
import { pendientesDelTramite } from "./detalle/ot-detalle-pendientes";
import {
  OT_APROBAR_GRADIENTE,
  OT_BLUE,
  OT_NAVY,
  OT_ORANGE,
  OT_WARN,
  OT_WARN_TEXT,
} from "./detalle/ot-detalle-visual";
import { formatOtProcedureStatus, procedureStatusChip } from "./ot-utils";
import { esFueraDeAlcanceOt } from "./ot-fuera-de-alcance";
import { OtSinAlcance } from "./OtSinAlcance";
import { ESTADO_ICONO, estadoChipClass, type EstadoTramite } from "@/lib/tramites/estados";

import { formatFechaHora } from "@/lib/format/date";
import { COPY } from "@/lib/copy/copy-catalog";
/**

 * Bloques del detalle. Ya no son pasos de un recorrido sino acordeones independientes; el nombre
 * sigue sirviendo para decir con cuál abre el modal según por dónde se entró desde la bandeja.
 */
export type OtDetalleSeccionId = "vehiculo" | "actores" | "documentos";

/** HU #14157 — panel de tracking (solo línea de tiempo; Trazabilidad de Identidad fuera de alcance). */
export type OtDetalleTrackingPanel = "timeline";

export const OT_DETALLE_SECCIONES: { id: OtDetalleSeccionId; titulo: string }[] = [
  { id: "vehiculo", titulo: "Detalles del trámite y vehículo" },
  { id: "actores", titulo: COPY.A07 },
  { id: "documentos", titulo: "Documentos del Trámite" },
];

const SECCIONES = OT_DETALLE_SECCIONES;

/**
 * Misma transición de estado en las dos colecciones del detalle: la modificación (campo
 * `estado`) ya es la tarjeta completa, así que el carril de `statusHistory` no la repite.
 */
function esMismaTransicionEstado(
  entrada: { fromStatus: string | null; toStatus: string; changedAt: string },
  modificacion: OtClientProcedureModificacion,
): boolean {
  if (modificacion.campo !== "estado") return false;
  if (modificacion.anterior.trim() !== (entrada.fromStatus ?? "").trim()) return false;
  if (modificacion.nuevo.trim() !== entrada.toStatus.trim()) return false;
  const a = Date.parse(entrada.changedAt);
  const b = Date.parse(modificacion.changedAt);
  if (Number.isNaN(a) || Number.isNaN(b)) return entrada.changedAt === modificacion.changedAt;
  return a === b;
}

/** La bitácora del OT usa actorNombre/actorCompania; el carril de tarjetas espera el DTO del gestor. */
function modificacionesComoTarjetas(filas: OtClientProcedureModificacion[]) {
  const rows: StatusHistoryModification[] = filas.map((m, i) => ({
    id: `${m.changedAt}-${m.campo}-${i}`,
    etiqueta: m.etiqueta,
    campo: m.campo,
    anterior: m.anterior,
    nuevo: m.nuevo,
    changedAt: m.changedAt,
    changedByUserId: null,
    changedByName: m.actorNombre ?? null,
    changedByCompania: m.actorCompania ?? null,
    documento: m.documento ?? null,
    motivo: m.motivo ?? null,
    changedByEmail: m.actorEmail ?? null,
    changedByRol: m.actorRol ?? null,
  }));
  return mapModificacionesToTimelineNodes(rows);
}

export interface ClientProcedureDetailModalProps {
  open: boolean;
  /** Fila de la bandeja con la que se abrió: pinta el modal sin esperar a la red. */
  procedure: OtClientProcedure | null;
  onClose: () => void;
  scope?: OtApiScope;
  /** El OT en modo lectura no puede actualizar el consolidado del expediente. */
  readOnly?: boolean;
  /**
   * Acordeón que abre desplegado. La bandeja tiene dos entradas al mismo trámite —«ver detalle» y
   * «ver documentos»— y ambas llevan a este modal: la segunda simplemente abre el suyo.
   */
  initialSection?: OtDetalleSeccionId;
  /**
   * HU #14157 — si viene `timeline`, el modal abre con la línea de tiempo visible (clic en Estado
   * de la bandeja).
   */
  initialPanel?: OtDetalleTrackingPanel | null;
  /**
   * Decisión del organismo desde el pie del modal (HU #12062). Son LOS MISMOS manejadores que ya
   * recibe la tabla de la bandeja: el modal es hermano suyo dentro de `ClientProceduresSection`, así
   * que aprobar desde aquí abre exactamente el mismo diálogo que aprobar desde la fila. No hay una
   * segunda vía de aprobación ni reglas duplicadas.
   */
  onApprove?: (procedure: OtClientProcedure) => void;
  onReject?: (procedure: OtClientProcedure) => void;
  /** Feature #10587 — asignar placa a un trámite en preasignado; desbloquea la decisión. */
  onAssignPlate?: (procedure: OtClientProcedure) => void;
  /** A false —solo lectura o SuperAdmin supervisando— el pie de decisión no se pinta. */
  showApprovalActions?: boolean;
  /**
   * Ola muro-gestor (spec-ui A-23) — hilo del enlace del correo (`&hilo=`): abre esa pestaña de la
   * tarjeta de mensajes. Inválido o no visible para quien mira ⇒ se ignora (A-25).
   */
  initialHilo?: string | null;
  /**
   * HU #15124 — manejador del botón «Pedir devolver estado» en el pie del modal (organismo).
   * Solo se pinta cuando el estado es `aprobado` o `asignado` y `devolucionEstadoStatus` es null.
   * Ausente cuando no aplica (superadmin, readOnly, estado no elegible).
   */
  onPedirDevolucionEstado?: (procedure: OtClientProcedure) => void;
}

/**
 * Modal de detalle del trámite en la bandeja del OT (HU #11930, rediseñado en el Feature #12059).
 *
 * Sigue el prototipo aprobado (`flit-2.0/src/components/atom/ot/OTDetalleModal.tsx`): hoja de 900px
 * con encabezado y pie fijos y un cuerpo de TRES acordeones independientes —trámite y vehículo,
 * actores, documentos—.
 *
 * Lo que se fue frente a la versión anterior: la navegación por pasos, la tarjeta lateral del
 * vehículo y la sección «Datos comerciales» (fuera por decisión de producto: el organismo no decide
 * sobre el precio de la operación).
 *
 * El armazón OT no comparte paneles del gestor salvo la línea de tiempo (HU #14157): reutiliza
 * `TimelineTrackPanel` + `mapStatusHistoryToTimelineNodes` para paridad visual con operación.
 */
export function ClientProcedureDetailModal({
  open,
  procedure,
  onClose,
  scope,
  readOnly = false,
  initialSection = "vehiculo",
  initialPanel = null,
  onApprove,
  onReject,
  onAssignPlate,
  showApprovalActions = false,
  initialHilo = null,
  onPedirDevolucionEstado,
}: ClientProcedureDetailModalProps) {
  const { isSuperAdmin: esSuperAdmin } = usePermissions();
  /** La banda de aviso explica por qué el pie está deshabilitado; los botones la referencian. */
  const avisosId = useId();
  const [detail, setDetail] = useState<OtClientProcedure | null>(procedure);
  const [detailLoading, setDetailLoading] = useState(false);
  const [detailError, setDetailError] = useState<string | null>(null);
  /** HU #14968 — el servidor respondió 403 OT_PROCEDURE_OUT_OF_SCOPE: no se muestra ningún dato. */
  const [sinAlcance, setSinAlcance] = useState(false);
  const [docs, setDocs] = useState<OtProcedureAttachment[]>([]);
  const [abiertos, setAbiertos] = useState<Record<OtDetalleSeccionId, boolean>>({
    vehiculo: false,
    actores: false,
    documentos: false,
  });
  const [panelTracking, setPanelTracking] = useState<OtDetalleTrackingPanel | null>(
    initialPanel ?? null,
  );

  /**
   * Trámite cuyo estado inicial ya se sembró. Distingue «abrir otro trámite» de «el mismo trámite
   * cambió»: al asignarle placa desde el pie, la bandeja rehace el objeto y este efecto se repite;
   * recolocar entonces los acordeones cerraría lo que el operador tenía abierto.
   */
  const sembradoRef = useRef<string | null>(null);

  useEffect(() => {
    if (!open || !procedure) {
      sembradoRef.current = null;
      return;
    }

    const controller = new AbortController();

    // El setState va dentro de la función async, no en el cuerpo síncrono del efecto:
    // react-hooks/set-state-in-effect tumba el lint en cuanto se hace al revés.
    const load = async () => {
      // La fila manda mientras llega la red: si acaba de asignarse la placa, esa es la buena.
      setDetail(procedure);
      if (sembradoRef.current !== procedure.id) {
        sembradoRef.current = procedure.id;
        // Se despliega el acordeón por el que se entró y solo ese: los otros dos se abren a mano.
        setAbiertos({
          vehiculo: initialSection === "vehiculo",
          actores: initialSection === "actores",
          documentos: initialSection === "documentos",
        });
        setPanelTracking(initialPanel ?? null);
        setDocs([]);
      }
      setDetailLoading(true);
      setDetailError(null);
      setSinAlcance(false);

      const [full, expediente] = await Promise.allSettled([
        fetchOtClientProcedure(procedure.id, controller.signal, scope),
        fetchOtDocuments(procedure.id, scope),
      ]);

      if (controller.signal.aborted) return;

      if (full.status === "fulfilled") {
        setDetail(full.value);
      } else if (esFueraDeAlcanceOt(full.reason)) {
        // Fail-closed: solo ese 403 concreto. Red, 5xx o 404 siguen el error genérico de abajo.
        setSinAlcance(true);
        setDocs([]);
      } else {
        // La fila de la bandeja ya está pintada: se avisa del desfase en vez de vaciar el modal.
        setDetailError("No se pudo refrescar el detalle; se muestran los datos de la bandeja.");
      }
      if (expediente.status === "fulfilled") {
        setDocs(expediente.value.data ?? []);
      }
      setDetailLoading(false);
    };

    void load();
    return () => controller.abort();
  }, [open, procedure, scope, initialSection, initialPanel]);

  const row = detail ?? procedure;
  // Bug #14604 — «Ver» del archivo nuevo o anterior de un documento actualizado, desde la línea de tiempo.
  const visorArchivo = useOtVisorArchivo(procedure?.id ?? "", scope, procedure?.clientTenantId);
  if (!open || !row) return null;

  if (sinAlcance) {
    // Sin cabecera, radicado, placa ni estado: nada del trámite se renderiza (Habeas Data).
    return (
      <OtDetalleShell
        open
        onClose={onClose}
        title="Sin alcance"
        header={({ titleId }) => <OtSinAlcance onVolver={onClose} titleId={titleId} />}
      >
        {null}
      </OtDetalleShell>
    );
  }

  const alternar = (id: OtDetalleSeccionId) =>
    setAbiertos((prev) => ({ ...prev, [id]: !prev[id] }));

  const toggleTimeline = () =>
    setPanelTracking((prev) => (prev === "timeline" ? null : "timeline"));

  /**
   * ADR-0059 — lo que el organismo puede decidir depende del estado, y las dos decisiones no van
   * juntas: aprobar solo en `entregado`; rechazar en `entregado` y también en `preasignacion`
   * (devolver un trámite al que aún no le puso placa). Fuera de eso el trámite ya fue resuelto o
   * está en manos del cliente. Es un bloqueo distinto de los pendientes —que sí se pueden subsanar—
   * y por eso se nombra aparte antes de mezclarlo con ellos en la banda de aviso. Misma regla que
   * el menú de la fila: el modal no puede negar lo que la fila ofrece.
   */
  const puedeAprobar = row.status === "entregado";
  const puedeRechazar = row.status === "entregado" || row.status === "preasignacion";
  const bloqueo = puedeAprobar
    ? null
    : puedeRechazar
      ? `El trámite está en «${formatOtProcedureStatus(row.status)}»: se puede rechazar, pero solo se aprueba una vez entregado.`
      : `El trámite está en «${formatOtProcedureStatus(row.status)}»: el organismo solo decide sobre los que tiene entregados.`;

  // Asignar placa, solo en preasignacion.
  const decidible = puedeAprobar;
  const puedeAsignarPlaca =
    showApprovalActions && Boolean(onAssignPlate) && row.status === "preasignacion";
  const hayPie =
    (showApprovalActions && Boolean(onApprove || onReject)) ||
    // HU #15124 — el pie también aparece cuando hay botón de devolución (o mensaje de rechazo previo).
    Boolean(
      onPedirDevolucionEstado &&
        (row.status === "aprobado" || row.status === "asignado"),
    ) ||
    Boolean(
      (row.status === "aprobado" || row.status === "asignado") &&
        row.devolucionEstadoStatus === "rechazada",
    );

  const avisos = [bloqueo, ...pendientesDelTramite(row, docs.length)].filter(
    (a): a is string => a !== null,
  );
  const titulo = "Gestión y Aprobación del Trámite";
  const estadoLabel = formatOtProcedureStatus(row.status);
  const timelineActive = panelTracking === "timeline";
  const history = (row.statusHistory ?? []) as StatusHistory[];
  // Mientras el detalle carga o falla no hay modificaciones fiables: no se usan para ocultar estados.
  const modsCargadas =
    !detailLoading && detailError == null ? (row.modificaciones ?? []) : [];
  const historyVisible = history.filter(
    (entrada) => !modsCargadas.some((m) => esMismaTransicionEstado(entrada, m)),
  );
  const timelineNodes =
    modsCargadas.length > 0
      ? mergeTimelineNodesByTimestamp(
          modificacionesComoTarjetas(modsCargadas),
          mapStatusHistoryToTimelineNodes(historyVisible),
        )
      : mapStatusHistoryToTimelineNodes(history);

  // HU #14946 — última transición a «rechazado»: de ahí salen el autor y la fecha del bloque.
  const rechazoEntrada =
    row.status === "rechazado"
      ? ([...(row.statusHistory ?? [])].reverse().find((h) => h.toStatus === "rechazado") ?? null)
      : null;
  const motivoRechazoTexto = row.motivoRechazo?.trim() || rechazoEntrada?.reason?.trim() || "";
  const rechazoAutor = [rechazoEntrada?.changedByCompania, rechazoEntrada?.changedByName]
    .map((x) => x?.trim())
    .filter(Boolean)
    .join(" · ");

  const header = ({ titleId }: { titleId: string }) => (
    <div className="flex flex-wrap items-start justify-between gap-3 px-1 py-1">
      <div className="min-w-0">
        <div className="flex flex-wrap items-center gap-2">
          <h2
            id={titleId}
            className="text-[22px] font-bold leading-tight text-[color:var(--di-heading)]"
          >
            {titulo}
          </h2>
          {/* HU #14157 — el chip de estado abre/cierra la línea de tiempo (paridad Gestor). */}
          <button
            type="button"
            onClick={toggleTimeline}
            aria-pressed={timelineActive}
            aria-label={`Estado: ${estadoLabel}. Ver línea de tiempo del trámite`}
            title="Ver línea de tiempo del trámite"
            className="rounded-full focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2"
          >
            <StatusBadge className={estadoChipClass(row.status)} label={estadoLabel} icono={ESTADO_ICONO[row.status as EstadoTramite]} {...procedureStatusChip(row.status)} />
          </button>
        </div>
        <p className="mt-1 text-[12px] text-muted-foreground">
          Radicado: <span className="font-mono">{row.referenceNumber}</span> · Tipo de trámite:{" "}
          {row.procedureTypeName ?? row.procedureTypeId} · Placa: {row.placa?.trim() || "—"} · VIN:{" "}
          {row.vin?.trim() || "—"}
        </p>
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <button
          type="button"
          onClick={toggleTimeline}
          aria-pressed={timelineActive}
          className={buttonClass({ variant: timelineActive ? "primary" : "secondary", size: "sm" })}
        >
          Línea de Tiempo del Trámite
        </button>
        <button
          type="button"
          onClick={onClose}
          aria-label="Cerrar"
          className="grid h-9 w-9 shrink-0 place-items-center rounded-full bg-transparent text-[color:var(--di-text-tertiary)] transition hover:bg-[var(--kit-hover)] hover:text-[color:var(--di-action)] focus-visible:outline-2 focus-visible:outline-[var(--di-action)]"
        >
          <Icono nombre="cerrar" size={20} />
        </button>
      </div>

      {/* Banda de aviso del prototipo. Los pendientes (Bug #11585) viven AQUÍ y no dentro de un
          acordeón: son la razón por la que el trámite todavía no se puede resolver, y plegados
          dejarían de avisar justo cuando hacen falta. */}
      {avisos.length > 0 ? (
        <div
          className="mt-3 flex w-full items-start gap-2 rounded-xl px-3 py-2.5"
          style={{ background: "var(--badge-warning-bg)", border: "1px solid var(--badge-warning-border)" }}
          role="status"
          id={avisosId}
        >
          <Icono nombre="alerta" className="mt-0.5 h-4 w-4 shrink-0" style={{ color: OT_WARN }} />
          <div className="text-[11.5px] font-medium" style={{ color: OT_WARN_TEXT }}>
            <strong>Pendientes antes de decidir:</strong>
            <ul className="mt-1 list-disc space-y-0.5 pl-4">
              {avisos.map((aviso) => (
                <li key={aviso}>{aviso}</li>
              ))}
            </ul>
          </div>
        </div>
      ) : null}
      {/* HU #14946 — motivo del rechazo: visible siempre que el trámite esté rechazado, aunque la
          columna de la bandeja esté oculta. Autor y fecha salen de la última transición a rechazado. */}
      {row.status === "rechazado" ? (
        <div
          className="mt-3 flex w-full items-start gap-2 rounded-xl px-3 py-2.5"
          style={{ background: "var(--badge-danger-bg)", border: "1px solid var(--badge-danger-border)" }}
          role="status"
          data-testid="ot-detalle-motivo-rechazo"
        >
          <Icono nombre="alerta" className="mt-0.5 h-4 w-4 shrink-0" style={{ color: "var(--badge-danger-fg)" }} />
          <div className="min-w-0 text-[11.5px] font-medium" style={{ color: "var(--badge-danger-fg)" }}>
            <strong>Motivo del rechazo</strong>
            {motivoRechazoTexto ? (
              <p className="mt-0.5 whitespace-pre-wrap break-words">{motivoRechazoTexto}</p>
            ) : (
              <p className="mt-0.5 opacity-80">Sin motivo registrado</p>
            )}
            {rechazoEntrada ? (
              <p className="mt-0.5 opacity-80" data-testid="ot-detalle-motivo-rechazo-meta">
                {rechazoAutor ? `Rechazado por ${rechazoAutor} · ` : "Rechazado · "}
                {formatFechaHora(rechazoEntrada.changedAt)}
              </p>
            ) : null}
          </div>
        </div>
      ) : null}
      {/* Feature #12565 — deja un rastro de la decisión de revocatoria en el detalle: sin esto, un
          rechazo no dejaba huella (el trámite seguía Aprobado como si nunca se hubiera solicitado) y
          una aprobación tampoco decía cuándo ni con qué motivo. Solo cuando el intento MÁS RECIENTE ya
          se decidió — una solicitud activa la muestra el chip de Estado ("Revocatoria solicitada"). */}
      {row.revocationDecisionStatus ? (
        <div
          className="mt-3 flex w-full items-start gap-2 rounded-xl px-3 py-2.5"
          style={
            row.revocationDecisionStatus === "aprobada"
              ? {
                  background: "var(--badge-danger-bg)",
                  border: "1px solid var(--badge-danger-border)",
                }
              : { background: "var(--badge-warning-bg)", border: "1px solid var(--badge-warning-border)" }
          }
          role="status"
        >
          <Icono nombre="alerta" className="mt-0.5 h-4 w-4 shrink-0" style={{
              color: row.revocationDecisionStatus === "aprobada" ? "var(--badge-danger-fg)" : OT_WARN,
            }} />
          <div
            className="text-[11.5px] font-medium"
            style={{
              color:
                row.revocationDecisionStatus === "aprobada" ? "var(--badge-danger-fg)" : OT_WARN_TEXT,
            }}
          >
            <strong>
              {row.revocationDecisionStatus === "aprobada"
                ? "Revocatoria aprobada: el trámite quedó Revocado."
                : "Revocatoria rechazada: el trámite permanece Aprobado."}
            </strong>
            {row.revocationDecisionReason?.trim() ? (
              <p className="mt-0.5">Motivo: {row.revocationDecisionReason}</p>
            ) : null}
            {row.revocationDecisionAt ? (
              <p className="mt-0.5 opacity-80">
                Decidido el{" "}
                {formatFechaHora(new Date(row.revocationDecisionAt))}
              </p>
            ) : null}
          </div>
        </div>
      ) : null}
    </div>
  );

  const contenido = (id: OtDetalleSeccionId) => {
    if (id === "vehiculo") {
      return detailLoading ? (
        <OtCargando etiqueta="Cargando el detalle del trámite" filas={5} />
      ) : (
        <OtDetalleTramiteVehiculo
          procedure={row}
          onAssignPlate={puedeAsignarPlaca ? onAssignPlate : undefined}
        />
      );
    }
    if (id === "actores") {
      return <OtDetalleActores procedure={row} />;
    }
    return (
      <OtDetalleDocumentos
        procedureId={row.id}
        clientTenantId={row.clientTenantId}
        scope={scope}
        readOnly={readOnly}
        quipuxRadicadoEn={row.quipuxRadicadoEn ?? null}
        quipuxMaestroAttachmentId={row.quipuxMaestroAttachmentId ?? null}
        consolidadoMaestro={row.consolidadoMaestro ?? null}
        referenceNumber={row.referenceNumber}
        placa={row.placa ?? null}
        consolidadoMaestroHistorico={row.consolidadoMaestroHistorico ?? null}
      />
    );
  };

  /**
   * Pie de decisión del prototipo. NO ejecuta la decisión: delega en los manejadores que ya usaba la
   * bandeja, que son los que abren el diálogo de motivos de rechazo o el de adjuntar la licencia de
   * tránsito. Esos diálogos viven en `ClientProceduresSection` y se pintan POR ENCIMA de este modal.
   */
  const footer = hayPie ? (
    <div className="flex flex-wrap items-center justify-center gap-3">
      {onReject ? (
        <button
          type="button"
          onClick={() => onReject(row)}
          disabled={!puedeRechazar}
          aria-describedby={!puedeRechazar && avisos.length > 0 ? avisosId : undefined}
          className="h-11 min-w-[200px] rounded-xl px-6 text-[13px] font-semibold text-white transition hover:opacity-90 disabled:cursor-not-allowed disabled:opacity-40"
          style={{ background: OT_ORANGE, color: "var(--destructive-foreground)" }}
        >
          {COPY.E01Rechazar}
        </button>
      ) : null}
      {onApprove ? (
        <button
          type="button"
          onClick={() => onApprove(row)}
          disabled={!decidible}
          aria-describedby={!decidible && avisos.length > 0 ? avisosId : undefined}
          className={`h-11 min-w-[200px] rounded-xl px-6 text-[13px] font-semibold text-white transition hover:opacity-90 disabled:cursor-not-allowed disabled:opacity-40 ${OT_APROBAR_GRADIENTE}`}
        >
          {COPY.E01Aprobar}
        </button>
      ) : null}
      {/* HU #15124 — botón «Pedir devolver estado» en el pie del modal.
          Solo cuando el estado es aprobado o asignado y no hay solicitud previa. */}
      {onPedirDevolucionEstado &&
       (row.status === "aprobado" || row.status === "asignado") &&
       !row.devolucionEstadoStatus ? (
        <button
          type="button"
          onClick={() => onPedirDevolucionEstado(row)}
          className="h-11 min-w-[200px] rounded-xl border-2 px-6 text-[13px] font-semibold transition hover:opacity-80"
          style={{ borderColor: OT_BLUE, color: OT_BLUE, background: "transparent" }}
        >
          Pedir devolver estado
        </button>
      ) : null}
      {/* HU #15124 — mensaje de solicitud rechazada: el botón no vuelve. */}
      {(row.status === "aprobado" || row.status === "asignado") &&
       row.devolucionEstadoStatus === "rechazada" ? (
        <p className="text-[12px] font-medium" style={{ color: "var(--badge-warning-fg)" }} role="status">
          La solicitud fue rechazada. En este trámite no se puede pedir otra vez.
        </p>
      ) : null}
    </div>
  ) : undefined;

  return (
    <OtDetalleShell open onClose={onClose} title={titulo} header={header} footer={footer}>
      {detailError ? (
        <p className="m-0 text-[11px]" style={{ color: "var(--badge-warning-fg)" }} role="alert">
          {detailError}
        </p>
      ) : null}

      {timelineActive ? (
        <div className="mb-3 space-y-3" data-testid="ot-timeline-panel">
          {detailLoading && history.length === 0 ? (
            <OtCargando etiqueta="Cargando la línea de tiempo del trámite" filas={3} />
          ) : detailError && history.length === 0 ? (
            <div
              className="rounded-2xl border border-border bg-card p-5"
              role="alert"
            >
              <p className="text-sm font-semibold" style={{ color: OT_NAVY }}>
                No se pudo cargar el historial de estados
              </p>
              <p className="mt-1 text-xs opacity-70">
                El resto del detalle sigue disponible. Cierra y vuelve a abrir el trámite, o reintenta
                más tarde.
              </p>
            </div>
          ) : (
            <TimelineTrackPanel
              title="Línea de tiempo del trámite"
              nodes={timelineNodes}
              onVerDocumento={(a) => void visorArchivo.abrir(a)}
              onDescargarPdf={() => descargarOtTrackingPdf(row.id, scope)}
              emptyMessage={
                row.modificaciones != null
                  ? "Todavía no hay modificaciones"
                  : "Este trámite aún no tiene cambios de estado registrados."
              }
            />
          )}
          {visorArchivo.visor}
        </div>
      ) : null}

      {/* Épica #14775 (HU 2.3) + ola muro-gestor (HU #15077 A6 · #15082 B5) — tarjeta de mensajes por
          canal: el organismo ve Plataforma y Empresa; el SuperAdmin en el hub usa sus rótulos por la
          misma ruta OT (que le ofrece Organismo y, en lectura, Empresa y organismo). */}
      <div className="mb-3" data-testid="ot-muro-mensajes-section">
        <TramiteMuroMensajesCard
          procedureInstanceId={row.id}
          viewer={esSuperAdmin ? "superadmin" : "ot"}
          surface="ot"
          transitOfficeId={scope?.transitOfficeId ?? null}
          readOnly={readOnly}
          initialHilo={initialHilo}
        />
      </div>

      {SECCIONES.map((s) => (
        <OtDetalleAcordeon
          key={s.id}
          titulo={s.titulo}
          abierto={abiertos[s.id]}
          onToggle={() => alternar(s.id)}
        >
          {contenido(s.id)}
        </OtDetalleAcordeon>
      ))}
    </OtDetalleShell>
  );
}
