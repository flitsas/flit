"use client";

import { useMemo, useState, type ReactNode } from "react";
import { CELDA_BOTON_PDF_AL_LADO_CLS } from "@/components/atom/BotonDescargarPdf";
import { Icono } from "@flit/ui/Icono";
import type { AuditLogEntry } from "@/lib/api/types";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import { RangoFechas } from "@/components/atom/RangoFechas";
import { EncabezadoFiltrable } from "@/components/atom/FiltroColumna";
import { Modal } from "@/components/atom/Modal";
import { SearchInput } from "@/components/atom/SearchInput";
import { StatusBadge } from "@/components/atom/StatusBadge";
import { iconoDeTono } from "@/components/admin/companies/ConfigUi";
import { TablaFiltrosVacio } from "@/components/atom/TablaFiltrosBar";
import { esRangoVacio, sinRango, type DateRange } from "@/components/atom/modules/_reportes/range";
import type { TablaFiltrosEstado } from "@/lib/tablas/useTablaFiltros";
import { formatFechaHora } from "@/lib/format/date";
import {
  auditValueText,
  eventLabel,
  parseAuditValue,
  technicalKey,
  type ParsedAuditValue,
} from "./auditLogLabels";
import { buttonClass } from "@flit/ui/Button";
import { TRAMITES_INPUT_CLS } from "@/components/operacion/tramites-control-styles";

// Tabla del historial de auditoría (HU #10194, AC5). Columnas: Fecha, Campo modificado, Valor
// anterior, Valor nuevo, Operador. El orden DESC por fecha lo garantiza el backend; la tabla
// preserva el orden recibido. Los nombres técnicos se traducen a etiquetas legibles (el nombre de
// base de datos queda en el tooltip y en el detalle). El API no filtra: los filtros (fechas, tipo
// de evento y texto) se aplican en cliente sobre la página cargada. Además, el encabezado de Fecha,
// Campo modificado, Valor anterior y Operador lleva un embudo (HU #14005) que filtra en el SERVIDOR
// todo el historial; ambos filtros se combinan (AND). «Valor nuevo» no tiene embudo: la API no lo filtra.
export interface AuditLogTableProps {
  entries: AuditLogEntry[];
  totalCount: number;
  page: number;
  pageSize: number;
  onPageChange: (page: number) => void;
  /** Filas por página (Bug #13055). */
  onPageSizeChange?: (pageSize: number) => void;
  /** Filtros por columna (servidor). Sin ellos, los encabezados son solo títulos. */
  filtros?: TablaFiltrosEstado;
  /** Feature B — acciones al final de la barra de filtros (p. ej. «Descargar PDF»), en una celda de tamaño reservado. */
  acciones?: ReactNode | ((ctx: { filtrosRapidosActivos: boolean }) => ReactNode);
}

// HU #14483 — el `.control` del prototipo, el mismo de la barra de Trámites.
const FIELD_CLS = `${TRAMITES_INPUT_CLS} font-medium`;

const ALL_EVENTS = "";

export function AuditLogTable({
  entries,
  totalCount,
  page,
  pageSize,
  onPageChange,
  onPageSizeChange,
  filtros,
  acciones,
}: AuditLogTableProps) {
  const titulo = (columnaId: string, texto: string) =>
    filtros ? (
      <EncabezadoFiltrable filtros={filtros} columnaId={columnaId}>
        {texto}
      </EncabezadoFiltrable>
    ) : (
      texto
    );
  const [range, setRange] = useState<DateRange>(sinRango());
  const [eventFilter, setEventFilter] = useState(ALL_EVENTS);
  const [query, setQuery] = useState("");
  const [detail, setDetail] = useState<AuditLogEntry | null>(null);

  const eventOptions = useMemo(
    () =>
      Array.from(new Set(entries.map((e) => eventLabel(e.entityName, e.fieldName)))).sort((a, b) =>
        a.localeCompare(b, "es"),
      ),
    [entries],
  );

  const filtersActive = !esRangoVacio(range) || eventFilter !== ALL_EVENTS || query.trim() !== "";

  const rows = useMemo(() => {
    const needle = query.trim().toLowerCase();
    return entries.filter((e) => {
      if (eventFilter !== ALL_EVENTS && eventLabel(e.entityName, e.fieldName) !== eventFilter) return false;
      if (!esRangoVacio(range)) {
        const day = localIsoDay(e.changedAt);
        if (!day) return false;
        if (range.from && day < range.from) return false;
        if (range.to && day > range.to) return false;
      }
      if (needle) {
        const haystack = [
          eventLabel(e.entityName, e.fieldName),
          technicalKey(e.entityName, e.fieldName),
          auditValueText(e.oldValue, e.fieldName),
          auditValueText(e.newValue, e.fieldName),
          e.changedBy ?? "",
        ]
          .join(" ")
          .toLowerCase();
        if (!haystack.includes(needle)) return false;
      }
      return true;
    });
  }, [entries, eventFilter, range, query]);

  const clearFilters = () => {
    setRange(sinRango());
    setEventFilter(ALL_EVENTS);
    setQuery("");
  };

  const columns: DataTableColumn<AuditLogEntry>[] = [
    {
      key: "date",
      header: titulo("fecha", "Fecha"),
      cellClassName: "whitespace-nowrap opacity-80",
      render: (entry) => formatDateTime(entry.changedAt),
    },
    {
      key: "field",
      header: titulo("campo", "Campo modificado"),
      render: (entry) => (
        <span
          className="font-medium text-flit-primary"
          title={technicalKey(entry.entityName, entry.fieldName)}
        >
          {eventLabel(entry.entityName, entry.fieldName)}
        </span>
      ),
    },
    {
      key: "old",
      header: titulo("valorAnterior", "Valor anterior"),
      render: (entry) => (
        <AuditValue raw={entry.oldValue} fieldName={entry.fieldName} onDetail={() => setDetail(entry)} />
      ),
    },
    {
      key: "new",
      header: (
        <span className="inline-flex items-center gap-1.5">
          <Icono nombre="derecha" className="h-3.5 w-3.5" />
          Valor nuevo
        </span>
      ),
      render: (entry) => (
        <AuditValue raw={entry.newValue} fieldName={entry.fieldName} onDetail={() => setDetail(entry)} />
      ),
    },
    {
      key: "operator",
      header: titulo("operador", "Operador"),
      align: "right",
      render: (entry) => <Operator changedBy={entry.changedBy} />,
    },
  ];

  return (
    <div className="flex flex-col gap-3">
      <div role="search" aria-label="Filtros del historial" className="flex flex-wrap items-end gap-3">
        <RangoFechas
          etiqueta="Fechas"
          etiquetaTodo="Todas las fechas"
          value={range}
          onChange={setRange}
          permiteSinRango
          idPrefix="audit-filter-fechas"
        />
        <div className="flex flex-col gap-1">
          <label htmlFor="audit-filter-event" className="text-xs font-semibold">
            Tipo de cambio
          </label>
          <select
            id="audit-filter-event"
            value={eventFilter}
            onChange={(e) => setEventFilter(e.target.value)}
            className={FIELD_CLS}
          >
            <option value={ALL_EVENTS}>Todos</option>
            {eventOptions.map((label) => (
              <option key={label} value={label}>
                {label}
              </option>
            ))}
          </select>
        </div>
        <SearchInput
          value={query}
          onChange={setQuery}
          label="Buscar en el historial"
          placeholder="Buscar cambio, valor u operador"
          className="h-9 flex-1"
        />
        {/* MENOR 8c: desde lg, «Limpiar filtros» queda montado (invisible y fuera del orden de tabulación) sin filtros, para
            que el buscador no se encoja al aparecer. Por debajo de lg se monta solo con filtros, como antes: reservarlo ahí
            dejaba el buscador en ~150 px en reposo. */}
        <button
          type="button"
          onClick={clearFilters}
          className={`${buttonClass({ variant: "secondary", size: "sm" })} ${filtersActive ? "" : "max-lg:hidden lg:invisible"}`}
          aria-hidden={filtersActive ? undefined : true}
          tabIndex={filtersActive ? undefined : -1}
        >
          Limpiar filtros
        </button>
      </div>
      {/* MENOR 8a: el botón del PDF (y su aviso) va en la fila bajo la barra, junto al resumen de los filtros de esta página,
          y no le quita ancho al buscador. La fila existe siempre que haya acciones: el resumen ya no empuja la tabla. */}
      {acciones ? (
        <div className="flex flex-wrap items-center justify-between gap-x-3 gap-y-1">
          <p role="status" className="min-w-0 flex-1 text-xs opacity-70">
            {filtersActive ? `Los filtros se aplican a los ${entries.length} registros de esta página (${rows.length} coinciden).` : ""}
          </p>
          <div className={CELDA_BOTON_PDF_AL_LADO_CLS}>
            {typeof acciones === "function" ? acciones({ filtrosRapidosActivos: filtersActive }) : acciones}
          </div>
        </div>
      ) : filtersActive ? (
        <p role="status" className="text-xs opacity-70">
          Los filtros se aplican a los {entries.length} registros de esta página ({rows.length} coinciden).
        </p>
      ) : null}

      <DataTable
        ariaLabel="Historial de auditoría"
        columns={columns}
        rows={rows}
        getRowKey={(entry) => `${entry.changedAt}|${entry.entityName}|${entry.fieldName}|${entry.newValue ?? ""}|${entry.changedBy ?? ""}`}
        emptyMessage={
          filtersActive ? "Ningún cambio de esta página coincide con los filtros." : "Aún no hay cambios registrados."
        }
        emptyContent={
          entries.length === 0 && filtros?.hayFiltros ? (
            <TablaFiltrosVacio
              onLimpiar={() => {
                filtros?.limpiar();
                clearFilters();
              }}
            />
          ) : undefined
        }
        minWidth={720}
        pagination={{
          page,
          pageSize,
          totalCount,
          onPageChange,
          onPageSizeChange,
        }}
      />

      <AuditDetailModal entry={detail} onClose={() => setDetail(null)} />
    </div>
  );
}

function AuditValue({
  raw,
  fieldName,
  onDetail,
}: {
  raw?: string | null;
  fieldName: string;
  onDetail: () => void;
}) {
  const parsed = parseAuditValue(raw, fieldName);
  return <ParsedValue parsed={parsed} onDetail={onDetail} />;
}

function ParsedValue({ parsed, onDetail }: { parsed: ParsedAuditValue; onDetail?: () => void }) {
  switch (parsed.kind) {
    case "empty":
      return <span aria-label="Sin valor">—</span>;
    case "boolean": {
      const label = parsed.value ? parsed.positive : parsed.negative;
      return <StatusBadge tone={parsed.tone} icono={iconoDeTono(parsed.tone)} ariaLabel={label} label={label} />;
    }
    case "text":
      return <span className="break-words">{parsed.text}</span>;
    case "complex":
      return (
        <button
          type="button"
          onClick={onDetail}
          className="inline-flex items-center gap-1.5 rounded-lg px-2 py-1 text-xs font-semibold text-flit-brand hover:bg-flit-brand/10 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
          title={parsed.summary}
        >
          <Icono nombre="ojo" className="h-4 w-4" />
          Ver detalle
        </button>
      );
  }
}

function Operator({ changedBy }: { changedBy?: string | null }) {
  if (!changedBy) return <span aria-label="Sin operador">—</span>;
  const short = changedBy.length > 8 ? `${changedBy.slice(0, 8)}…` : changedBy;
  return (
    <span className="font-mono opacity-80" title={`Usuario ${changedBy}`} aria-label={`Usuario ${changedBy}`}>
      {short}
    </span>
  );
}

function AuditDetailModal({ entry, onClose }: { entry: AuditLogEntry | null; onClose: () => void }) {
  if (!entry) return null;
  const oldParsed = parseAuditValue(entry.oldValue, entry.fieldName);
  const newParsed = parseAuditValue(entry.newValue, entry.fieldName);
  return (
    <Modal
      icono="portapapeles"
      open
      onClose={onClose}
      size="lg"
      title="Detalle del cambio"
      description={`${eventLabel(entry.entityName, entry.fieldName)} · ${formatDateTime(entry.changedAt)}`}
      footer={
        <div className="flex justify-end">
          <button
            type="button"
            onClick={onClose}
            className="rounded-xl border border-border px-4 py-2 text-xs font-semibold hover:bg-secondary focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
          >
            Cerrar
          </button>
        </div>
      }
    >
      <div className="space-y-4 text-xs">
        <div>
          <p className="font-semibold">Campo técnico</p>
          <p className="font-mono opacity-80">{technicalKey(entry.entityName, entry.fieldName)}</p>
        </div>
        <div>
          <p className="font-semibold">Operador</p>
          <p className="font-mono opacity-80">{entry.changedBy ?? "—"}</p>
        </div>
        <DetailBlock title="Valor anterior" parsed={oldParsed} />
        <DetailBlock title="Valor nuevo" parsed={newParsed} />
      </div>
    </Modal>
  );
}

function DetailBlock({ title, parsed }: { title: string; parsed: ParsedAuditValue }) {
  return (
    <div>
      <p className="mb-1 font-semibold">{title}</p>
      {parsed.kind === "complex" ? (
        <pre className="max-h-64 overflow-auto rounded-xl border border-border bg-secondary p-3 font-mono text-xs">
          {parsed.pretty}
        </pre>
      ) : (
        <ParsedValue parsed={parsed} />
      )}
    </div>
  );
}

/** Día local `YYYY-MM-DD` de un instante ISO (mismo criterio que muestra la columna Fecha). */
function localIsoDay(iso: string): string | null {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return null;
  const m = String(d.getMonth() + 1).padStart(2, "0");
  const day = String(d.getDate()).padStart(2, "0");
  return `${d.getFullYear()}-${m}-${day}`;
}

function formatDateTime(iso: string): string {
  const parsed = new Date(iso);
  if (Number.isNaN(parsed.getTime())) {
    return iso;
  }
  return formatFechaHora(parsed);
}
