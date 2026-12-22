"use client";

import { useEffect, useId, useMemo, useState } from "react";
import { Button } from "@flit/ui/Button";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import { SelectorColumnas } from "@flit/ui/SelectorColumnas";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { usePaginacion } from "@flit/ui/usePaginacion";
import { ApiError } from "@/lib/api";
import { sufijoFecha } from "@/lib/exportar/csv";
import { descargarArchivo } from "@/lib/exportar/descarga";
import { buildXlsx, XLSX_MIME, type XlsxCell } from "@/lib/exportar/xlsx";
import { formatearNumero, formatearPesos } from "@/lib/formato";
import { reportes as reportesPorDefecto } from "@/lib/reportes/api";
import { OPCIONES_PERIODO_RESUMEN, errorDeRango, rangoDePeriodoResumen, textoDeRango, type PeriodoResumen } from "@/lib/reportes/periodo";
import type { ReportesRepositorio } from "@/lib/reportes/repositorio";
import type { FilaCompania, RangoReporte } from "@/lib/reportes/tipos";
import { useColumnasVisibles } from "@/lib/tablas/useColumnasVisibles";
import { WIZARD_INPUT, WIZARD_LABEL } from "../catalogo/wizard-field-styles";
import { BuscadorTabla } from "./BuscadorTabla";

/** Selección del periodo tal como se edita; solo se aplica al pulsar «Buscar». */
interface PeriodoElegido {
  periodo: PeriodoResumen;
  desde: string;
  hasta: string;
}
const PERIODO_INICIAL: PeriodoElegido = { periodo: "30dias", ...rangoDePeriodoResumen("30dias") };
/** El servidor entrega los últimos 30 días cuando no se le piden fechas: ese es el periodo «de fábrica». */
const esPeriodoDeFabrica = (p: PeriodoElegido) => p.periodo === "30dias";

const SLUG_PERIODO: Record<PeriodoResumen, string> = {
  "7dias": "ultimos-7-dias",
  "30dias": "ultimos-30-dias",
  "90dias": "ultimos-90-dias",
  esteMes: "este-mes",
  mesPasado: "mes-pasado",
  propio: "periodo-propio",
};
const slugDe = (p: PeriodoElegido) => (p.periodo === "propio" && p.desde && p.hasta ? `${p.desde}-a-${p.hasta}` : SLUG_PERIODO[p.periodo]);

/** Rótulo del periodo aplicado: el de siempre, o el elegido con sus fechas. */
function rotuloPeriodo(p: PeriodoElegido): string {
  if (esPeriodoDeFabrica(p)) return "Últimos 30 días";
  const nombre = OPCIONES_PERIODO_RESUMEN.find((o) => o.value === p.periodo)?.label ?? "";
  const rango = textoDeRango(p.desde, p.hasta);
  return p.periodo === "propio" ? rango || "Periodo personalizado" : `${nombre} · ${rango}`;
}

/** Mensaje del servidor para un filtro mal escrito (p. ej. rango de más de 366 días); si no hay, el genérico. */
function mensajeDeError(e: unknown): string {
  if (e instanceof ApiError && e.status === 400) {
    const campo = Object.values(e.errores ?? {})[0]?.[0];
    return campo ?? e.detalle ?? (e.message && !/^Error \d+$/.test(e.message) ? e.message : "No se pudo cargar el reporte.");
  }
  return "No se pudo cargar el reporte.";
}

const PANEL = "flex flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4";
const AYUDA = "text-sm text-[color:var(--di-text-secondary)]";

/** Columnas de la tabla y del Excel. «Margen» solo existe si el servidor lo informa para todas las compañías. */
const COLUMNAS_BASE = [
  { clave: "consultas", texto: "Consultas" },
  { clave: "exitosas", texto: "Exitosas" },
  { clave: "fallidas", texto: "Fallidas" },
  { clave: "ingreso", texto: "Ingreso" },
];
const OPCION_MARGEN = { clave: "margen", texto: "Margen" };

const VALOR_EXCEL: Record<string, (c: FilaCompania) => XlsxCell> = {
  consultas: (c) => c.consultas,
  exitosas: (c) => c.exitosas,
  fallidas: (c) => c.fallidas,
  ingreso: (c) => c.ingreso,
  margen: (c) => c.margen,
};

/**
 * Pestaña «Por compañía» de Reportes (solo Super Admin): el detalle exportable de consultas, ingreso y margen de cada
 * compañía en el periodo. Los gráficos y las tarjetas viven en el Inicio; aquí solo la tabla y el Excel.
 */
export function PorCompania({ repo = reportesPorDefecto }: { repo?: Pick<ReportesRepositorio, "resumen"> }) {
  const base = useId();
  const [borrador, setBorrador] = useState<PeriodoElegido>(PERIODO_INICIAL);
  const [aplicado, setAplicado] = useState<PeriodoElegido>(PERIODO_INICIAL);
  const [intento, setIntento] = useState(0);
  const [datos, setDatos] = useState<{ clave: string; filas: FilaCompania[] | null; error: string } | null>(null);
  const [busqueda, setBusqueda] = useState("");
  const pg = usePaginacion("iruc.reporte-por-compania");
  const clave = `${JSON.stringify(aplicado)}|${intento}`;
  // Sin fechas el servidor entrega los últimos 30 días; con otro periodo se piden las elegidas.
  const rango = useMemo<RangoReporte>(() => (esPeriodoDeFabrica(aplicado) ? {} : { desde: aplicado.desde || undefined, hasta: aplicado.hasta || undefined }), [aplicado]);
  const errorBorrador = borrador.periodo === "propio" ? errorDeRango(borrador.desde, borrador.hasta) : "";

  useEffect(() => {
    let vigente = true;
    repo
      .resumen("todas", rango)
      .then((r) => vigente && setDatos({ clave, filas: r.companias, error: "" }))
      .catch((e: unknown) => vigente && setDatos({ clave, filas: null, error: mensajeDeError(e) }));
    return () => {
      vigente = false;
    };
  }, [repo, rango, clave]);

  const actual = datos?.clave === clave ? datos : null;
  const status: UiStatus = !actual ? "loading" : actual.filas === null ? "error" : "ready";
  const filas = useMemo(() => [...(actual?.filas ?? [])].sort((a, b) => b.consultas - a.consultas || a.nombre.localeCompare(b.nombre, "es")), [actual]);
  const conMargen = filas.length > 0 && filas.every((c) => c.margen !== null);
  const opciones = useMemo(() => (conMargen ? [...COLUMNAS_BASE, OPCION_MARGEN] : COLUMNAS_BASE), [conMargen]);
  const claves = useMemo(() => opciones.map((o) => o.clave), [opciones]);
  const columnasVisibles = useColumnasVisibles("reportes-companias", claves);
  const texto = busqueda.trim().toLocaleLowerCase("es");
  const visibles = useMemo(() => (texto ? filas.filter((c) => c.nombre.toLocaleLowerCase("es").includes(texto)) : filas), [filas, texto]);

  const columnas: DataTableColumn<FilaCompania>[] = [
    { key: "compania", header: "Compañía", render: (c) => <span className="font-semibold">{c.nombre}</span> },
    ...(columnasVisibles.esVisible("consultas") ? [{ key: "consultas", header: "Consultas", align: "right" as const, render: (c: FilaCompania) => formatearNumero(c.consultas) }] : []),
    ...(columnasVisibles.esVisible("exitosas") ? [{ key: "exitosas", header: "Exitosas", align: "right" as const, render: (c: FilaCompania) => formatearNumero(c.exitosas) }] : []),
    ...(columnasVisibles.esVisible("fallidas") ? [{ key: "fallidas", header: "Fallidas", align: "right" as const, render: (c: FilaCompania) => formatearNumero(c.fallidas) }] : []),
    ...(columnasVisibles.esVisible("ingreso") ? [{ key: "ingreso", header: "Ingreso", align: "right" as const, render: (c: FilaCompania) => formatearPesos(c.ingreso) }] : []),
    ...(conMargen && columnasVisibles.esVisible("margen")
      ? [{ key: "margen", header: "Margen", align: "right" as const, render: (c: FilaCompania) => (c.margen === null ? "—" : formatearPesos(c.margen)) }]
      : []),
  ];

  const elegirPeriodo = (periodo: PeriodoResumen) => setBorrador((b) => (periodo === "propio" ? { ...b, periodo } : { ...b, periodo, ...rangoDePeriodoResumen(periodo) }));
  const buscar = () => {
    if (errorBorrador) return;
    pg.setPage(1);
    setAplicado({ ...borrador });
    setIntento((n) => n + 1);
  };
  const limpiar = () => {
    setBorrador(PERIODO_INICIAL);
    setAplicado(PERIODO_INICIAL);
    setBusqueda("");
    pg.setPage(1);
    setIntento((n) => n + 1);
  };
  const descargarExcel = () => {
    const elegidas = opciones.filter((o) => columnasVisibles.esVisible(o.clave));
    const libro = buildXlsx({
      name: "Por compañía",
      columns: [{ header: "Compañía", width: 30 }, ...elegidas.map((o) => ({ header: o.texto, width: 18 }))],
      rows: visibles.map((c) => [c.nombre, ...elegidas.map((o) => VALOR_EXCEL[o.clave](c))]),
    });
    descargarArchivo(`reporte-companias-${slugDe(aplicado)}-${sufijoFecha()}.xlsx`, libro, XLSX_MIME);
  };

  return (
    <section aria-label="Por compañía" className="flex flex-col gap-4">
      <form
        aria-label="Periodo del reporte"
        className={PANEL}
        onSubmit={(e) => {
          e.preventDefault();
          buscar();
        }}
      >
        <div className="grid gap-3 sm:grid-cols-3">
          <div className="flex flex-col gap-1">
            <span className={WIZARD_LABEL}>Periodo</span>
            <SearchableSelect label="Periodo" hideLabel options={OPCIONES_PERIODO_RESUMEN} value={borrador.periodo} onChange={(v) => elegirPeriodo(v as PeriodoResumen)} />
          </div>
          <div className="flex flex-col gap-1">
            <label htmlFor={`${base}-desde`} className={WIZARD_LABEL}>
              Desde
            </label>
            <input
              id={`${base}-desde`}
              type="date"
              className={WIZARD_INPUT}
              value={borrador.desde}
              max={borrador.hasta || undefined}
              onChange={(e) => setBorrador((b) => ({ ...b, periodo: "propio", desde: e.target.value }))}
            />
          </div>
          <div className="flex flex-col gap-1">
            <label htmlFor={`${base}-hasta`} className={WIZARD_LABEL}>
              Hasta
            </label>
            <input
              id={`${base}-hasta`}
              type="date"
              className={WIZARD_INPUT}
              value={borrador.hasta}
              min={borrador.desde || undefined}
              onChange={(e) => setBorrador((b) => ({ ...b, periodo: "propio", hasta: e.target.value }))}
            />
          </div>
        </div>
        {errorBorrador ? <InlineAlert tone="error">{errorBorrador}</InlineAlert> : null}
        <div className="flex flex-wrap justify-end gap-2">
          <Button variant="secondary" onClick={limpiar}>
            Limpiar
          </Button>
          <Button type="submit" disabled={Boolean(errorBorrador)}>
            Buscar
          </Button>
        </div>
      </form>

      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex flex-wrap items-center gap-3">
          {status === "ready" && filas.length === 0 ? null : <BuscadorTabla
              etiqueta="Buscar compañía"
              valor={busqueda}
              onCambio={(v) => {
                setBusqueda(v);
                pg.setPage(1);
              }}
            />}
          <p role="status" data-testid="estado-reporte" className={AYUDA}>
            {status === "ready" ? `${rotuloPeriodo(aplicado)} · ${formatearNumero(visibles.length)} ${visibles.length === 1 ? "compañía" : "compañías"}` : ""}
          </p>
        </div>
        <div className="ml-auto flex flex-wrap items-center justify-end gap-3 [&_[aria-haspopup=dialog]]:min-h-11">
          <SelectorColumnas columnas={opciones} visibles={columnasVisibles.visibles} onCambio={columnasVisibles.setVisibles} contador />
          <Button variant="secondary" onClick={descargarExcel} disabled={status !== "ready" || visibles.length === 0}>
            Descargar Excel
          </Button>
        </div>
      </div>

      <UiStateBoundary status={status} errorMessage={actual?.error || "No se pudo cargar el reporte."} onRetry={() => setIntento((n) => n + 1)}>
        {filas.length === 0 ? (
          <EstadoVacio
            titulo={esPeriodoDeFabrica(aplicado) ? "No hay consultas en los últimos 30 días" : "No hay consultas en el periodo elegido"}
            mensaje="Cuando las compañías hagan consultas, aquí verás cuántas se hicieron, cuánto se cobró y cuánto dejó cada una."
          />
        ) : (
          <DataTable
            ariaLabel="Consumo por compañía"
            columns={columnas}
            rows={pg.paginar(visibles)}
            emptyContent="Ninguna compañía coincide con la búsqueda."
            getRowKey={(c) => c.id}
            pagination={{ page: pg.page, pageSize: pg.pageSize, totalCount: visibles.length, onPageChange: pg.setPage, onPageSizeChange: pg.setPageSize }}
          />
        )}
      </UiStateBoundary>
    </section>
  );
}
