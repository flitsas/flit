"use client";

import { useEffect, useRef, useState } from "react";
import { ArrowUpDown } from "lucide-react";
import { Icono } from "@flit/ui/Icono";
import { iconoComo } from "@flit/ui/iconoComo";
import { StatusBadge } from "@/components/atom/StatusBadge";
import { Placa } from "@flit/ui/Placa";
import {
  TABLA_CELDA_SECUNDARIA_CLS,
  TABLA_HEADER_BG,
  TABLA_HEADER_CELL_CLS,
  TABLA_HEADER_FG,
  TABLA_ROW_HOVER_CLS,
  TABLA_TARJETA_CLS,
} from "@/components/atom/table-styles";
import { COPY } from "@/lib/copy/copy-catalog";
import { ColumnResizeHandle, type ColumnWidthsState } from "@/components/atom/ColumnResizeHandle";
import { OtTablePagination } from "./OtTablePagination";
import { ActionsMenu, type ActionsMenuItem } from "@/components/atom/ActionsMenu";
import { CasillaFilaLote } from "@/components/operacion/BarraSeleccionLote";
import type { OtClientProcedure } from "@/lib/api/types-ot";
import { digitoPlacaOt } from "@/lib/admin/ot-procedures-export";
import { MotivoRechazoCelda } from "@/components/shared/MotivoRechazoCelda";
import { formatOtDate, formatOtProcedureStatus, plateUpdateWindow, procedureStatusChip } from "./ot-utils";
import {
  ESTADO_ICONO,
  estadoChipClass,
  esRevocationRequestStatus,
  type EstadoTramite,
  revocationRequestListColor,
  revocationRequestListLabel,
} from "@/lib/tramites/estados";
import {
  OT_PROCEDURES_COLUMNS,
  otProceduresSortOptions,
  type OtProceduresSortOption,
  otColumnToSortBy,
} from "@/lib/admin/ot-procedures-columns";
import { ETIQUETA_PUNTO_CLS, etiquetaKit } from "@flit/ui/StatusBadge";

const ICONO_PLACA = iconoComo("placa");

/** Íconos del kit como componente, fuera del render (estables). */
const IconoArriba = iconoComo("arriba");
const IconoAbajo = iconoComo("abajo");

export interface ClientProceduresTableProps {
  rows: OtClientProcedure[];
  totalCount: number;
  page: number;
  pageSize: number;
  onPageChange: (page: number) => void;
  /** Bug #13055 — «Filas por página». */
  onPageSizeChange?: (pageSize: number) => void;
  onApprove: (row: OtClientProcedure) => void;
  onReject: (row: OtClientProcedure) => void;
  showApprovalActions?: boolean;
  /**
   * Botón único "Ver consolidado" (Feature #10701): muestra el consolidado maestro vigente y, si no
   * lo está (nunca generado o invalidado por un cambio de estado / LT), lo genera y lo muestra. El
   * backend decide regenerar-o-reutilizar por la marca `consolidado_maestro_vigente`.
   */
  onConsolidado?: (row: OtClientProcedure) => void;
  /** Adjunta la Licencia de Transito a un tramite ya aprobado (solo OT admin). */
  onAdjuntarLt?: (row: OtClientProcedure) => void;
  /** ADR-0059 — asignar placa a un trámite en `preasignacion`. */
  onAssignPlate?: (row: OtClientProcedure) => void;
  /** ADR-0059 — «Liberar placa»: devuelve un trámite `asignado` a `preasignacion`. */
  onRevoke?: (row: OtClientProcedure) => void;
  /**
   * HU #12577 (Feature #12565) — decidir (aprobar/rechazar) la solicitud de revocatoria que el
   * gestor haya radicado sobre este trámite Aprobado (HU #12572). Desde la HU #12581
   * (Feature #12566) es la ÚNICA acción del OT que lleva a Revocado: la revocación unilateral
   * de HU #12166 ya no se ofrece. No confundir con `onRevoke`, que tras ADR-0059 es «Liberar
   * placa» y devuelve un `asignado` a `preasignacion` — otro flujo y otro rótulo.
   */
  onDecideRevocation?: (row: OtClientProcedure) => void;
  /**
   * HU #15124 — el organismo de tránsito pide devolver el estado de un trámite Aprobado o Asignado.
   * Solo visible cuando el estado es `aprobado` o `asignado` y `devolucionEstadoStatus` es null.
   */
  onPedirDevolucionEstado?: (row: OtClientProcedure) => void;
  /**
   * HU #15125 — el super admin decide la solicitud de devolución de estado.
   * Solo visible para super admin cuando `devolucionEstadoStatus === 'pendiente'`.
   */
  onDecidirDevolucionEstado?: (row: OtClientProcedure) => void;
  /** HU #12167 (Feature #12156) — corregir la placa dentro de la ventana de 1 hora (una única vez). */
  onUpdatePlate?: (row: OtClientProcedure) => void;
  /** Id de la fila con accion de consolidado en curso (deshabilita sus botones). */
  consolidadoActingId?: string | null;
  /** Abre el panel de documentos del expediente para el trámite. */
  onVerDocumentos?: (row: OtClientProcedure) => void;
  /**
   * Abre el detalle del trámite. Lo disparan la acción del menú, la fila entera y (HU #14157) el
   * chip de Estado —con `panel: 'timeline'` para abrir la línea de tiempo.
   */
  onVerDetalle?: (
    row: OtClientProcedure,
    options?: { panel?: "timeline" },
  ) => void;
  /**
   * Columnas que el usuario tiene encendidas (HU #12218 AC7). Sin la prop se pintan todas: la
   * tabla nunca se queda sin columnas porque una preferencia no cargara.
   */
  visibleColumns?: readonly string[];
  /** HU #14741 — anchos por columna ajustables (arrastrando el borde de la cabecera). */
  columnWidths?: ColumnWidthsState;
  /** sortBy actual del API (vin, placa, vendedor, …). */
  sortBy?: string;
  sortDir?: "asc" | "desc";
  onSortChange?: (sortBy: string, sortDir: "asc" | "desc") => void;
  /**
   * HU #13393 — la bandeja permite seleccionar trámites para la descarga masiva (permiso
   * `consolidado-masivo.download`). Sin él no hay columna ni casillas (AC5). «Seleccionar todos» y
   * el contador NO van aquí sino en la barra sobre la tabla (`BarraSeleccionLote`), que sigue
   * visible y deshabilitada cuando la tabla no se pinta por estar cargando, vacía o en error (AC7).
   */
  seleccionable?: boolean;
  /** HU #13393 — selección vigente (de `useSeleccionLote`): marca cada casilla. */
  seleccion?: { estaSeleccionado: (id: string) => boolean } | null;
  /** HU #13393 — alterna la fila en la selección; `false` si el tope de 10.000 lo impidió. */
  onToggle?: (id: string) => boolean;
}

/**
 * Desplegable de orden para una columna que muestra varios datos (HU #12219).
 *
 * <p>Cierra al pulsar fuera y con Escape, devolviendo el foco al disparador: sin eso, quien navega
 * con teclado se queda dentro de un menú que ya no está.</p>
 */
function SortMenu({
  label,
  opciones,
  sortBy,
  sortDir,
  onSortChange,
}: {
  label: string;
  opciones: OtProceduresSortOption[];
  sortBy?: string;
  sortDir?: "asc" | "desc";
  onSortChange: (sortBy: string, sortDir: "asc" | "desc") => void;
}) {
  const [open, setOpen] = useState(false);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const panelRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) return undefined;
    const onDocDown = (e: MouseEvent) => {
      const target = e.target as Node;
      if (!panelRef.current?.contains(target) && !triggerRef.current?.contains(target)) {
        setOpen(false);
      }
    };
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        setOpen(false);
        triggerRef.current?.focus();
      }
    };
    document.addEventListener("mousedown", onDocDown);
    document.addEventListener("keydown", onKey);
    return () => {
      document.removeEventListener("mousedown", onDocDown);
      document.removeEventListener("keydown", onKey);
    };
  }, [open]);

  const activa = opciones.find((o) => o.sort === sortBy);
  const Icon = !activa ? ArrowUpDown : sortDir === "asc" ? IconoArriba : IconoAbajo;

  return (
    <div className="relative inline-block">
      <button
        ref={triggerRef}
        type="button"
        onClick={() => setOpen((v) => !v)}
        aria-haspopup="menu"
        aria-expanded={open}
        // El nombre accesible dice por qué está ordenando AHORA, no solo que se puede ordenar: es
        // la única forma de saberlo sin ver el icono.
        aria-label={
          activa
            ? `Ordenar ${label}. Ahora: ${activa.label} ${sortDir === "asc" ? "ascendente" : "descendente"}`
            : `Ordenar ${label}`
        }
        className={`inline-flex items-center gap-1.5 rounded-md px-1.5 py-1 normal-case transition-colors hover:opacity-80 ${
          activa ? "underline underline-offset-4" : ""
        }`}
      >
        {label}
        <Icon className={`h-3 w-3 ${activa ? "opacity-100" : "opacity-45"}`} aria-hidden="true" />
      </button>

      {open ? (
        <div
          ref={panelRef}
          role="menu"
          aria-label={`Ordenar por, en ${label}`}
          className="absolute left-0 top-full z-50 mt-1.5 w-[16rem] overflow-hidden rounded-xl border border-border bg-card normal-case text-flit-primary shadow-[var(--kit-sombra)]"
        >
          <p className="border-b border-border px-3 py-2 text-[11px] font-semibold uppercase tracking-wide text-muted-foreground">
            Ordenar por
          </p>
          <div className="p-1.5">
            {opciones.map((opcion) => (
              <div
                key={opcion.id}
                className="rounded-lg px-2 py-1.5 [&+&]:mt-0.5 [&+&]:border-t [&+&]:border-border [&+&]:pt-2"
              >
                <p className="mb-1.5 text-xs font-medium">{opcion.label}</p>
                <span className="flex items-center gap-1.5">
                  {(["asc", "desc"] as const).map((dir) => {
                    const seleccionada = sortBy === opcion.sort && sortDir === dir;
                    const Flecha = dir === "asc" ? IconoArriba : IconoAbajo;
                    return (
                      <button
                        key={dir}
                        type="button"
                        role="menuitemradio"
                        aria-checked={seleccionada}
                        aria-label={`${opcion.label}: ${dir === "asc" ? "A-Z" : "Z-A"}`}
                        onClick={() => {
                          onSortChange(opcion.sort, dir);
                          setOpen(false);
                        }}
                        className={`inline-flex flex-1 items-center justify-center gap-1 rounded-md border px-2 py-1 text-[11px] font-medium transition-colors ${
                          seleccionada
                            ? "border-flit-brand bg-flit-brand text-white"
                            : "border-border text-muted-foreground hover:bg-secondary"
                        }`}
                      >
                        <Flecha className="h-3 w-3" aria-hidden="true" />
                        {dir === "asc" ? "A-Z" : "Z-A"}
                      </button>
                    );
                  })}
                </span>
              </div>
            ))}
          </div>
        </div>
      ) : null}
    </div>
  );
}

/** HU #14741 — ancho por defecto aproximado (solo para `aria-valuenow` si la columna no se puede medir) y piso. */
const OT_COL_DEFAULT_PX = 140;
const OT_COL_MIN_PX = 80;

/** Ancho exacto de una columna ajustada: el contenido que no cabe se recorta con puntos suspensivos. */
const estiloAncho = (px: number) => ({ width: px, minWidth: px, maxWidth: px });

function SortableTh({
  label,
  sortLabel,
  columnKey,
  sortBy,
  sortDir,
  onSortChange,
  className = "",
  anchoPx,
  columnWidths,
}: {
  /** HU #14741 — ancho propio (px) de la columna, si el usuario la ajustó. */
  anchoPx?: number;
  /** HU #14741 — con esto la cabecera lleva el tirador de ancho. */
  columnWidths?: ColumnWidthsState;
  label: string;
  /** Por qué ordena, si no es lo que dice el rótulo (ver `sortLabel` en el catálogo). */
  sortLabel?: string;
  columnKey: string;
  sortBy?: string;
  sortDir?: "asc" | "desc";
  onSortChange?: (sortBy: string, sortDir: "asc" | "desc") => void;
  className?: string;
}) {
  const apiKey = otColumnToSortBy(columnKey);
  const active = sortBy === apiKey || (columnKey === "fechaRadicacion" && sortBy === "createdAt");
  const nextDir: "asc" | "desc" = active && sortDir === "asc" ? "desc" : "asc";
  const Icon = !active ? ArrowUpDown : sortDir === "asc" ? IconoArriba : IconoAbajo;

  const cls = `${TABLA_HEADER_CELL_CLS} ${className}`.trim();
  const style = {
    background: TABLA_HEADER_BG,
    color: TABLA_HEADER_FG,
    ...(anchoPx ? estiloAncho(anchoPx) : {}),
  };
  const tirador = columnWidths ? (
    <ColumnResizeHandle
      label={label}
      width={anchoPx ?? OT_COL_DEFAULT_PX}
      min={OT_COL_MIN_PX}
      onPreview={(px) => columnWidths.preview(columnKey, px)}
      onCommit={(px) => columnWidths.commit(columnKey, px)}
      onReset={() => columnWidths.reset(columnKey)}
    />
  ) : null;

  if (!onSortChange) {
    return (
      <th className={cls} style={style}>
        {label}
        {tirador}
      </th>
    );
  }

  // HU #12219 — una columna que apila varios datos no puede ordenarse con un clic: no habría forma
  // de decir por cuál. Con más de una opción, la cabecera abre un desplegable.
  const opciones = otProceduresSortOptions(columnKey);
  if (opciones.length > 1) {
    return (
      <th className={cls} style={style}>
        <SortMenu
          label={label}
          opciones={opciones}
          sortBy={sortBy}
          sortDir={sortDir}
          onSortChange={onSortChange}
        />
        {tirador}
      </th>
    );
  }

  return (
    <th className={cls} style={style}>
      <button
        type="button"
        className="inline-flex items-center gap-1 normal-case hover:opacity-80"
        aria-label={`Ordenar por ${sortLabel ?? label}${active ? ` (${sortDir === "asc" ? "ascendente" : "descendente"})` : ""}`}
        onClick={() => onSortChange(apiKey, nextDir)}
      >
        {label}
        <Icon className="h-3 w-3 opacity-60" aria-hidden="true" />
      </button>
      {tirador}
    </th>
  );
}

/**
 * Clases propias de cada celda, más allá de las comunes. Viven aquí y no dentro del render para que
 * añadir una columna sea una entrada en dos mapas y no un `if` en medio del JSX.
 */
const CELDA_CLS: Record<string, string> = {
  // HU #12372 — sin partir: FT2-0000010 tiene un guion y el navegador lo usaba para envolver en
  // dos líneas («FT2-» / «0000010») cuando la fila iba justa. Un identificador partido se lee mal
  // y, peor, se copia mal. Con el número pelado no había por dónde partir.
  radicado: "font-semibold whitespace-nowrap",
  vin: "font-mono text-[11px]",
  placa: "font-semibold",
  fechaRadicacion: "opacity-70",
};

/** Qué pinta cada columna. Un solo sitio donde mirar cuando una celda muestra lo que no debe. */
function renderCelda(
  columnKey: string,
  row: OtClientProcedure,
  onVerDetalle?: ClientProceduresTableProps["onVerDetalle"],
) {
  switch (columnKey) {
    case "radicado":
      return (
        <span className="flex items-center gap-1.5">
          {row.prioritario && (
            <Icono nombre="medalla" className="h-3.5 w-3.5 shrink-0" style={{ color: "var(--badge-warning-fg)", fill: "var(--color-flit-alert)" }} etiqueta="Trámite prioritario" />
          )}
          {/* Ajuste 2026-11-10 (D3=b) — el radicado es el ÚNICO control que abre el detalle: la fila
              ya no lo hace, para poder seleccionar y copiar datos sin abrir nada. Mismo aspecto que
              el radicado del listado del gestor (TramitesTable): font-mono semibold, subrayado al pasar. */}
          {onVerDetalle ? (
            <button
              type="button"
              onClick={() => onVerDetalle(row)}
              aria-label={`Ver detalle del trámite ${row.referenceNumber}`}
              className="font-mono font-semibold text-flit-primary underline-offset-2 hover:underline focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2 dark:text-white"
            >
              {row.referenceNumber}
            </button>
          ) : (
            row.referenceNumber
          )}
        </span>
      );
    case "digitoPlaca":
      return <span data-testid="ot-digito-placa">{digitoPlacaOt(row)}</span>;
    case "motivoRechazo":
      // HU #14946 — render compartido con la bandeja del gestor (2 líneas + «Ver completo»).
      return <MotivoRechazoCelda rechazado={row.status === "rechazado"} motivo={row.motivoRechazo} testIdPrefix="ot" />;
    case "vin":
      return row.vin?.trim() || "—";
    case "placa":
      // Propuesta: placa amarilla (`Placa` de @flit/ui), con el texto tal cual viene; sin placa, el guion.
      return row.placa?.trim() ? (
        <Placa placa={row.placa.trim()} />
      ) : (
        "—"
      );
    case "vendedor":
      return row.vendedorNombre?.trim() || "—";
    case "comprador":
      return row.compradorNombre?.trim() || "—";
    case "tipoTramite":
      return row.procedureTypeName ?? row.procedureTypeId;
    // Empresa arriba, gestor debajo y atenuado: la empresa es la responsable del trámite; el
    // gestor, la persona concreta con la que hablar.
    case "empresaGestor":
      return (
        <span className="block min-w-0">
          <span className="block truncate font-semibold">
            {row.clientTenantName ?? row.clientTenantId}
          </span>
          <span className={`block truncate ${TABLA_CELDA_SECUNDARIA_CLS}`}>
            {row.gestorNombre?.trim() || "—"}
          </span>
        </span>
      );
    case "estado": {
      const estadoLabel = formatOtProcedureStatus(row.status);
      const chip = (
        <StatusBadge
          className={estadoChipClass(row.status)}
          label={estadoLabel}
          icono={ESTADO_ICONO[row.status as EstadoTramite]}
          {...procedureStatusChip(row.status)}
        />
      );
      return (
        <div className="flex flex-wrap items-center gap-1.5">
          {/* HU #14157 — clic en Estado abre el detalle con la línea de tiempo (paridad Gestor).
              stopPropagation: se conserva aunque la fila ya no abre el detalle (ajuste 2026-11-10). */}
          {onVerDetalle ? (
            <button
              type="button"
              className="rounded-full focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-1"
              aria-label={`Estado: ${estadoLabel}. Ver línea de tiempo del trámite ${row.referenceNumber}`}
              title="Ver línea de tiempo del trámite"
              onClick={(e) => {
                e.stopPropagation();
                onVerDetalle(row, { panel: "timeline" });
              }}
            >
              {chip}
            </button>
          ) : (
            chip
          )}
          {/* Feature #12565 — indicativo de revocatoria: sin esto la fila se ve igual a cualquier
              "Aprobado" mientras el gestor espera la decisión, o incluso DESPUÉS de un rechazo (el
              trámite vuelve a Aprobado sin más rastro). Icono + texto en vez de un StatusBadge sólido:
              junto al chip de Estado, dos píldoras del mismo peso visual competían por la atención.
              `aprobada` se excluye: es el estado del intento MÁS RECIENTE, pero ese desenlace ya se ve
              solo (el trámite pasa a "Revocado") — repetirlo al lado sería ruido. */}
          {row.revocationRequestStatus && row.revocationRequestStatus !== "aprobada" ? (
            <span
              className="inline-flex items-center gap-1 text-[11px] font-semibold"
              style={{ color: revocationRequestListColor(row.revocationRequestStatus) }}
              title={`Sub-estado de revocatoria: ${revocationRequestListLabel(row.revocationRequestStatus)}`}
            >
              <Icono nombre="devolucion" className="h-3 w-3" />
              {revocationRequestListLabel(row.revocationRequestStatus)}
            </span>
          ) : null}
        </div>
      );
    }
    case "fechaRadicacion":
      return formatOtDate(row.createdAt);
    default:
      return null;
  }
}

/** Tabla paginada tramites clientes OT — patron CompanyListTable (HU #10220). */
export function ClientProceduresTable({
  rows,
  totalCount,
  page,
  pageSize,
  onPageChange,
  onPageSizeChange,
  onApprove,
  onReject,
  showApprovalActions = true,
  onConsolidado,
  onAdjuntarLt,
  onAssignPlate,
  onRevoke,
  onDecideRevocation,
  onUpdatePlate,
  onPedirDevolucionEstado,
  onDecidirDevolucionEstado,
  consolidadoActingId = null,
  onVerDocumentos,
  onVerDetalle,
  visibleColumns,
  columnWidths,
  sortBy,
  sortDir,
  onSortChange,
  seleccionable = false,
  seleccion = null,
  onToggle,
}: ClientProceduresTableProps) {
  // HU #13393 — con casillas, la columna de selección abre la fila y se lleva el borde redondeado.
  const conCasillas = seleccionable && Boolean(onToggle);
  // Sin preferencia (o con una que dejara la tabla vacía) se pintan todas: una tabla sin columnas
  // no es una tabla, y eso NO puede depender de que una llamada de preferencias haya respondido.
  const columnasVisibles =
    visibleColumns && visibleColumns.length > 0
      ? visibleColumns
          .map((k) => OT_PROCEDURES_COLUMNS.find((c) => c.key === k))
          .filter((c): c is (typeof OT_PROCEDURES_COLUMNS)[number] => c !== undefined)
      : OT_PROCEDURES_COLUMNS.filter((c) => !c.soloTodosYMatriculas && !c.opcional);

  /**
   * Acciones disponibles para una fila, en el orden en que el operador las necesita: primero
   * decidir, luego la placa, luego consultar. ADR-0059 — cada estado ofrece SOLO lo que aplica:
   *  · entregado: Aprobar / Rechazar (la decisión solo existe aquí).
   *  · preasignacion: Asignar placa / Rechazar (la cola de placa también se puede rechazar).
   *  · asignado: Actualizar placa (ventana de 1 h) / Liberar placa. Ni aprobar, ni rechazar.
   */
  const buildRowActions = (row: OtClientProcedure): ActionsMenuItem[] => {
    const items: ActionsMenuItem[] = [];
    const decidible = row.status === "entregado" && showApprovalActions;
    const enColaDePlaca = row.status === "preasignacion" && showApprovalActions;

    if (decidible) {
      items.push({
        key: "aprobar",
        label: COPY.E01Aprobar,
        icon: iconoComo("check"),
        onSelect: () => onApprove(row),
      });
    }

    if (enColaDePlaca && onAssignPlate) {
      items.push({
        key: "asignar-placa",
        label: "Asignar placa",
        icon: ICONO_PLACA,
        onSelect: () => onAssignPlate(row),
      });
    }

    if (decidible || enColaDePlaca) {
      items.push({
        key: "rechazar",
        label: COPY.E01Rechazar,
        icon: iconoComo("cerrar"),
        onSelect: () => onReject(row),
      });
    }

    if (row.status === "asignado" && showApprovalActions && onRevoke) {
      items.push({ key: "liberar-placa", label: "Liberar placa", icon: iconoComo("devolucion"), onSelect: () => onRevoke(row) });
    }

    // HU #12577 (Feature #12565) AC1 — decidir la solicitud de revocatoria del gestor. Solo es
    // accionable cuando el gestor radicó una y sigue ACTIVA: `revocationRequestStatus` de la fila
    // vale `solicitada`/`en_revision` mientras lo esté, y null si nunca se solicitó o ya se decidió
    // (mismo dato del que sale el contador de la cabecera y el indicativo de la celda de estado).
    // Sin solicitud activa la opción NO se omite: se ofrece deshabilitada con el motivo, igual que
    // "Actualizar placa" y "Ver consolidado" abajo — que el OT vea por qué no puede decidir es lo
    // que le dice que la iniciativa es del gestor, no suya.
    if (row.status === "aprobado" && onDecideRevocation) {
      const conSolicitudActiva = esRevocationRequestStatus(row.revocationRequestStatus);
      items.push({
        key: "decidir-revocatoria",
        label: "Decidir revocatoria",
        icon: iconoComo("mazo"),
        disabled: !conSolicitudActiva,
        disabledReason: "El gestor no ha solicitado la revocatoria de este trámite.",
        onSelect: () => onDecideRevocation(row),
      });
    }

    // HU #15124 — pedir devolver estado (organismo): aprobado o asignado, sin solicitud previa.
    const puedeDevolucion =
      (row.status === "aprobado" || row.status === "asignado") &&
      !row.devolucionEstadoStatus;
    if (puedeDevolucion && onPedirDevolucionEstado) {
      items.push({
        key: "pedir-devolucion-estado",
        label: "Pedir devolver estado",
        icon: iconoComo("devolucion"),
        onSelect: () => onPedirDevolucionEstado(row),
      });
    }

    // HU #15125 — decidir devolución de estado (super admin): solo cuando hay solicitud pendiente.
    if (row.devolucionEstadoStatus === "pendiente" && onDecidirDevolucionEstado) {
      items.push({
        key: "decidir-devolucion-estado",
        label: "Decidir devolución de estado",
        icon: iconoComo("mazo"),
        onSelect: () => onDecidirDevolucionEstado(row),
      });
    }

    // HU #12168 AC2/AC3 — "Actualizar placa" existe mientras haya una placa asignada por este flujo
    // (plateAssignedAt) y el trámite siga en `asignado` (ADR-0059: liberar o enviar al OT cierran la
    // corrección), y se autodeshabilita con motivo cuando la ventana cerró o ya se usó la única
    // corrección — igual que "Ver consolidado" arriba, nunca se OMITE la opción: verla
    // deshabilitada con el motivo es lo que le dice al OT por qué ya no puede corregirla.
    if (row.status === "asignado" && row.plateAssignedAt && onUpdatePlate) {
      const ventana = plateUpdateWindow(row.plateAssignedAt, row.plateUpdatedAt);
      items.push({
        key: "actualizar-placa",
        label: ventana.disabled ? "Actualizar placa" : `Actualizar placa (${ventana.minutosRestantes} min)`,
        icon: iconoComo("lapiz"),
        disabled: ventana.disabled,
        disabledReason: ventana.disabledReason,
        onSelect: () => onUpdatePlate(row),
      });
    }

    if (row.status === "aprobado" && onAdjuntarLt) {
      items.push({ key: "adjuntar-lt", label: COPY.E02, icon: iconoComo("archivo"), onSelect: () => onAdjuntarLt(row) });
    }

    if ((row.status === "entregado" || row.status === "aprobado") && onConsolidado) {
      items.push({
        key: "consolidado",
        label: COPY.A12,
        icon: iconoComo("archivo"),
        // Se deshabilita mientras se abre: el consolidado puede tener que generarse, y un segundo
        // clic dispararía una segunda generación del mismo expediente.
        disabled: consolidadoActingId === row.id,
        disabledReason: "Abriendo el consolidado…",
        onSelect: () => onConsolidado(row),
      });
    }

    if (onVerDocumentos) {
      items.push({
        key: "documentos",
        label: "Ver documentos",
        icon: iconoComo("documento"),
        onSelect: () => onVerDocumentos(row),
      });
    }

    if (onVerDetalle) {
      items.push({
        key: "detalle",
        label: "Detalle del trámite",
        icon: iconoComo("ojo"),
        onSelect: () => onVerDetalle(row),
      });
    }

    return items;
  };

  return (
    <div className={`flex min-w-0 flex-1 flex-col ${TABLA_TARJETA_CLS}`}>
      <div className="overflow-x-auto">
      <table className="di-tabla-tarjetas w-full min-w-[1100px] border-separate border-spacing-y-2 text-xs">
        <thead>
          <tr>
            {conCasillas ? (
              <th
                className={`${TABLA_HEADER_CELL_CLS} w-10 rounded-l-xl`}
                style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
              >
                <span className="sr-only">Selección para la descarga masiva</span>
              </th>
            ) : null}
            {columnasVisibles.map((columna, indice) => (
              <SortableTh
                key={columna.key}
                label={columna.label}
                sortLabel={columna.sortLabel}
                columnKey={columna.key}
                sortBy={sortBy}
                sortDir={sortDir}
                onSortChange={columna.sortable ? onSortChange : undefined}
                className={indice === 0 && !conCasillas ? "rounded-l-xl" : ""}
                anchoPx={columnWidths?.widths[columna.key]}
                columnWidths={columnWidths}
              />
            ))}
            <th
              className={`${TABLA_HEADER_CELL_CLS} rounded-r-xl text-right`}
              style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
            >
              Acciones
            </th>
          </tr>
        </thead>
        <tbody>
          {rows.map((row) => (
            <tr
              key={row.id}
              // Bug #13055 — tabla homologada con el modelo de trámites.
              // Ajuste 2026-11-10 (D3=b) — la fila ya no abre el detalle (ni con clic ni con
              // teclado): lo abre el botón del radicado, que da además la puerta de teclado.
              className={`bg-[var(--di-surface-elevated)] [&>td]:bg-[var(--di-surface-elevated)] ${TABLA_ROW_HOVER_CLS}`}
            >
              {conCasillas && onToggle ? (
                // La casilla corta clic y teclado (CasillaFilaLote): marcar no abre el detalle (AC1).
                <td className="w-10 rounded-l-xl border-y border-l border-[color:var(--di-border)] px-4 py-3 align-middle">
                  <CasillaFilaLote
                    radicado={row.referenceNumber}
                    seleccionado={seleccion?.estaSeleccionado(row.id) ?? false}
                    onAlternar={() => onToggle(row.id)}
                  />
                </td>
              ) : null}
              {columnasVisibles.map((columna, indice) => (
                <td
                  key={columna.key}
                  // Excepción aprobada: en celular la fila es tarjeta y la celda dice su columna.
                  data-label={columna.label}
                  className={`${indice === 0 && !conCasillas ? "rounded-l-xl border-l " : ""}border-y px-4 py-3 ${CELDA_CLS[columna.key] ?? ""}`}
                  style={{
                    borderColor: "var(--di-border)",
                    ...(columnWidths?.widths[columna.key]
                      ? { ...estiloAncho(columnWidths.widths[columna.key]), overflow: "hidden", textOverflow: "ellipsis" }
                      : {}),
                  }}
                >
                  {renderCelda(columna.key, row, onVerDetalle)}
                </td>
              ))}
              {/*
                Las ACCIONES van en un menú (`ActionsMenu`, el mismo del listado del gestor). Sueltas
                eran hasta ocho botones condicionales en una celda: la columna crecía o encogía según
                el estado de cada fila y la tabla nunca tenía el mismo ancho dos filas seguidas.

                Lo que NO entra en el menú es lo INFORMATIVO —"Esperando proceso del gestor" y los
                sellos de SOAT/Impuesto—: no son cosas que el operador pueda ejecutar, y escondidas
                tras un clic dejarían de avisar, que es justo para lo que están.
              */}
              {/* Las acciones cortan la propagación: pulsar «Aprobar» abriría además el detalle. */}
              <td
                className="rounded-r-xl border-y border-r px-4 py-3 text-right"
                style={{ borderColor: "var(--di-border)" }}
                onClick={(e) => e.stopPropagation()}
                onKeyDown={(e) => e.stopPropagation()}
              >
                <div className="flex items-center justify-end gap-2">
                  {/* ADR-0059 — los checks del gestor se ven cuando ya envió el trámite (entregado). */}
                  {row.status === "entregado" && (
                    <span className="flex flex-wrap justify-end gap-1">
                      {row.soatPagado && (
                        <span {...etiquetaKit("success", { className: "di-estado di-estado--check" })}>
                          <span className={ETIQUETA_PUNTO_CLS} aria-hidden="true" />
                          SOAT
                        </span>
                      )}
                      {row.impuestoDepartamentalPagado && (
                        <span {...etiquetaKit("info", { className: "di-estado di-estado--check" })}>
                          <span className={ETIQUETA_PUNTO_CLS} aria-hidden="true" />
                          Impuesto
                        </span>
                      )}
                    </span>
                  )}
                  <ActionsMenu
                    ariaLabel={`Acciones del trámite ${row.referenceNumber}`}
                    items={buildRowActions(row)}
                  />
                </div>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      </div>
      <OtTablePagination
        totalCount={totalCount}
        page={page}
        pageSize={pageSize}
        onPageChange={onPageChange}
        onPageSizeChange={onPageSizeChange}
      />
    </div>
  );
}
