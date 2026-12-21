"use client";

import { useCallback, useEffect, useId, useMemo, useState } from "react";
import { Button } from "@flit/ui/Button";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import { SelectorColumnas } from "@flit/ui/SelectorColumnas";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { usePaginacion } from "@flit/ui/usePaginacion";
import { consulta as consultaPorDefecto } from "@/lib/consulta/api";
import type { ConsultaRepositorio, Historial } from "@/lib/consulta/repositorio";
import type { RegistroHistorial, ResultadoConsulta } from "@/lib/consulta/tipos";
import { ACCESORES, COLUMNAS_FILTRO, etiquetaOrigen, quienConsulto } from "@/components/consulta/HistorialConsultas";
import { encabezadoFiltrable } from "@/components/tablas/EncabezadoFiltrable";
import { WIZARD_INPUT, WIZARD_LABEL } from "../catalogo/wizard-field-styles";
import { BuscadorTabla } from "./BuscadorTabla";
import { formatearFechaHora, formatearNumero, formatearPesos } from "@/lib/formato";
import { bogotaClock, buildXlsx, XLSX_MIME, type XlsxCell, type XlsxSheet } from "@/lib/exportar/xlsx";
import { descargarArchivo, rangoDePeriodoRapido } from "@/lib/exportar/descarga";
import { sufijoFecha } from "@/lib/exportar/csv";
import { filtrarFilas, type ColumnaFiltro } from "@/lib/tablas/filtrar-filas";
import { useColumnasVisibles } from "@/lib/tablas/useColumnasVisibles";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";
import { porcentaje } from "@/lib/reportes/calculos";

type Periodo = "hoy" | "7dias" | "30dias" | "todo" | "propio";

const OPCIONES_PERIODO = [
  { value: "hoy", label: "Hoy" },
  { value: "7dias", label: "Últimos 7 días" },
  { value: "30dias", label: "Últimos 30 días" },
  { value: "todo", label: "Todo el historial" },
  { value: "propio", label: "Rango propio" },
];


interface Filtros {
  periodo: Periodo;
  desde: string;
  hasta: string;
  servicioId: string;
}

const FILTROS_INICIALES: Filtros = { periodo: "todo", desde: "", hasta: "", servicioId: "" };

const TONO: Record<ResultadoConsulta, StatusTone> = { Exitosa: "success", Fallida: "danger" };

/** Una columna del Excel por cada columna de la tabla: lo que se ve es lo que se exporta. */
const desdeDe = (r: RegistroHistorial) => r.desde || etiquetaOrigen(r.origen);
const COLUMNAS_XLSX: Record<string, { header: string; width: number; valor: (r: RegistroHistorial) => XlsxCell }> = {
  fecha: { header: "Fecha", width: 18, valor: (r) => bogotaClock(r.fecha) },
  servicio: { header: "Servicio", width: 36, valor: (r) => r.servicio },
  resultado: { header: "Resultado", width: 12, valor: (r) => r.resultado },
  usuario: { header: "Quién consultó", width: 26, valor: (r) => quienConsulto(r) },
  placa: { header: "Placa", width: 12, valor: (r) => r.placa ?? "" },
  origen: { header: "Desde", width: 18, valor: desdeDe },
  valor: { header: "Valor cobrado", width: 16, valor: (r) => r.precioCobrado ?? "" },
  compania: { header: "Compañía", width: 30, valor: (r) => r.compania ?? "" },
};

/**
 * Mismas columnas y mismo orden que «Consulta personalizada»: Fecha, Servicio, Resultado, Quién consultó, Placa, Desde,
 * Valor cobrado (solo quien ve dinero) y Compañía (solo Super Admin).
 */
const POR_ID = new Map(COLUMNAS_FILTRO.map((c) => [c.id, c] as const));
const COLUMNA_PLACA: ColumnaFiltro = { id: "placa", label: "Placa", tipo: "texto" };
const COLUMNA_VALOR = { id: "valor", label: "Valor cobrado" };
export function columnasDelReporte(superAdmin: boolean, verDinero: boolean): { filtrables: ColumnaFiltro[]; opciones: { clave: string; texto: string }[] } {
  const f = (id: string) => POR_ID.get(id)!;
  const filtrables = [f("fecha"), f("servicio"), f("resultado"), f("usuario"), COLUMNA_PLACA, f("origen"), ...(superAdmin ? [COLUMNA_COMPANIA] : [])];
  const opciones = filtrables.map((c) => ({ clave: c.id, texto: c.label }));
  if (verDinero) opciones.splice(opciones.findIndex((o) => o.clave === "origen") + 1, 0, { clave: COLUMNA_VALOR.id, texto: COLUMNA_VALOR.label });
  return { filtrables, opciones };
}

/** Solo el Super Admin de FLIT ve consultas de todas las compañías; la compañía filtrada y mostrada es la suya. */
const COLUMNA_COMPANIA: ColumnaFiltro = { id: "compania", label: "Compañía", tipo: "texto" };

/**
 * Reporte detallado de consultas (mismo modelo que «Reportes Detallados» de Trámites): filtros con botón Buscar,
 * cifras del resultado, tabla con filtros por columna y «Descargar Excel» de lo que la tabla muestra.
 */
export function ReporteDetallado({
  repo = consultaPorDefecto,
  superAdmin = false,
  verDinero: verDineroProp,
}: {
  repo?: ConsultaRepositorio;
  superAdmin?: boolean;
  /** Valor cobrado y total: solo el administrador de la compañía y el Super Admin. Por defecto, igual que `superAdmin`. */
  verDinero?: boolean;
}) {
  const verDinero = verDineroProp ?? superAdmin;
  const base = useId();
  const [borrador, setBorrador] = useState<Filtros>(FILTROS_INICIALES);
  const [aplicados, setAplicados] = useState<Filtros>(FILTROS_INICIALES);
  const [servicios, setServicios] = useState<{ value: string; label: string }[]>([]);
  const [datos, setDatos] = useState<{ clave: string; filas: Historial | null } | null>(null);
  const [intento, setIntento] = useState(0);
  const pg = usePaginacion("iruc.reporte-detallado");
  const { filtrables: columnasFiltro, opciones: opcionesColumnas } = useMemo(() => columnasDelReporte(superAdmin, verDinero), [superAdmin, verDinero]);
  const accesores = useMemo(
    () => ({
      columnas: {
        ...ACCESORES.columnas,
        placa: (r: RegistroHistorial) => r.placa ?? "",
        ...(superAdmin ? { compania: (r: RegistroHistorial) => r.compania ?? "" } : {}),
      },
      busqueda: (r: RegistroHistorial) => [r.servicio, quienConsulto(r), r.placa ?? "", ...(superAdmin ? [r.compania ?? ""] : [])],
    }),
    [superAdmin],
  );
  const filtros = useTablaFiltros({ columnas: columnasFiltro, onCambio: () => pg.setPage(1) });
  const clavesColumnas = useMemo(() => opcionesColumnas.map((c) => c.clave), [opcionesColumnas]);
  const columnasVisibles = useColumnasVisibles("reporte-detallado", clavesColumnas, undefined, (ocultas) => ocultas.forEach((c) => filtros.quitarColumna(c)));
  const clave = `${JSON.stringify(aplicados)}|${intento}`;

  useEffect(() => {
    let vigente = true;
    repo
      .servicios()
      .then((s) => vigente && setServicios(s.map((x) => ({ value: x.id, label: x.nombre }))))
      .catch(() => undefined);
    return () => {
      vigente = false;
    };
  }, [repo]);

  useEffect(() => {
    let vigente = true;
    repo
      .historial({ desde: aplicados.desde, hasta: aplicados.hasta, servicioId: aplicados.servicioId })
      .then((r) => vigente && setDatos({ clave, filas: r }))
      .catch(() => vigente && setDatos({ clave, filas: null }));
    return () => {
      vigente = false;
    };
  }, [repo, aplicados, clave]);

  const actual = datos?.clave === clave ? datos : null;
  const cargadas = useMemo(() => actual?.filas ?? [], [actual]);
  const status: UiStatus = !actual ? "loading" : actual.filas === null ? "error" : "ready";
  const visibles = useMemo(() => filtrarFilas(cargadas, filtros.condiciones, filtros.busqueda, accesores), [cargadas, filtros.condiciones, filtros.busqueda, accesores]);

  const exitosas = visibles.filter((r) => r.resultado === "Exitosa").length;
  const fallidas = visibles.length - exitosas;
  const totalCobrado = visibles.reduce((n, r) => n + (r.precioCobrado ?? 0), 0);
  // Sin datos listos no hay cifras: un cero se leería como «no hubo consultas».
  const cifra = (texto: string) => (status === "ready" ? texto : "—");
  const rangoInvalido = borrador.periodo === "propio" && borrador.desde !== "" && borrador.hasta !== "" && borrador.desde > borrador.hasta;

  const reintentar = useCallback(() => setIntento((n) => n + 1), []);

  const buscar = () => {
    if (rangoInvalido) return;
    pg.setPage(1);
    setAplicados({ ...borrador });
    // Con los mismos filtros también se vuelve a pedir: puede haber consultas nuevas.
    setIntento((n) => n + 1);
  };
  const limpiar = () => {
    setBorrador(FILTROS_INICIALES);
    setAplicados(FILTROS_INICIALES);
    filtros.limpiar();
    pg.setPage(1);
    setIntento((n) => n + 1);
  };
  const elegirPeriodo = (periodo: Periodo) => {
    if (periodo === "propio") {
      setBorrador((b) => ({ ...b, periodo }));
      return;
    }
    const rango = rangoDePeriodoRapido(periodo);
    setBorrador((b) => ({ ...b, periodo, ...rango }));
  };

  const columnasTabla: DataTableColumn<RegistroHistorial>[] = [
    { key: "fecha", header: encabezadoFiltrable(columnasFiltro, "fecha", filtros), render: (r) => formatearFechaHora(r.fecha) },
    { key: "servicio", header: encabezadoFiltrable(columnasFiltro, "servicio", filtros), render: (r) => <span className="font-semibold">{r.servicio}</span> },
    { key: "resultado", header: encabezadoFiltrable(columnasFiltro, "resultado", filtros), render: (r) => <StatusBadge label={r.resultado} tone={TONO[r.resultado]} /> },
    { key: "usuario", header: encabezadoFiltrable(columnasFiltro, "usuario", filtros), render: (r) => quienConsulto(r) },
    { key: "placa", header: encabezadoFiltrable(columnasFiltro, "placa", filtros), render: (r) => r.placa || "—" },
    { key: "origen", header: encabezadoFiltrable(columnasFiltro, "origen", filtros), render: (r) => desdeDe(r) },
  ];
  if (verDinero) {
    columnasTabla.push({ key: "valor", header: COLUMNA_VALOR.label, render: (r) => (r.precioCobrado == null ? "—" : <span className="block text-right">{formatearPesos(r.precioCobrado)}</span>) });
  }
  if (superAdmin) {
    columnasTabla.push({ key: "compania", header: encabezadoFiltrable(columnasFiltro, "compania", filtros), render: (r) => r.compania ?? "—" });
  }

  const columnas = columnasTabla.filter((c) => columnasVisibles.esVisible(c.key));

  const descargarExcel = () => {
    const elegidas = columnasVisibles.visibles.map((k) => COLUMNAS_XLSX[k]);
    const hoja: XlsxSheet = {
      name: "Reporte detallado",
      columns: elegidas.map(({ header, width }) => ({ header, width })),
      rows: visibles.map((r) => elegidas.map((c) => c.valor(r))),
    };
    descargarArchivo(`reporte-detallado-${sufijoFecha()}.xlsx`, buildXlsx(hoja), XLSX_MIME);
  };

  return (
    <section aria-label="Reporte detallado" className="flex flex-col gap-4">
      <div className="flex flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4">
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
          <div className="flex flex-col gap-1">
            <span className={WIZARD_LABEL}>Periodo</span>
            <SearchableSelect label="Periodo" hideLabel options={OPCIONES_PERIODO} value={borrador.periodo} onChange={(v) => elegirPeriodo(v as Periodo)} />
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
          <div className="flex flex-col gap-1">
            <span className={WIZARD_LABEL}>Servicio</span>
            <SearchableSelect
              label="Servicio"
              hideLabel
              options={servicios}
              value={borrador.servicioId}
              defaultLabel="Todos los servicios"
              onChange={(v) => setBorrador((b) => ({ ...b, servicioId: v }))}
            />
          </div>
        </div>
        {rangoInvalido ? <InlineAlert tone="error">La fecha inicial no puede ser posterior a la final.</InlineAlert> : null}
        <div className="flex flex-wrap justify-end gap-2">
          <Button variant="secondary" onClick={limpiar}>
            Limpiar
          </Button>
          <Button onClick={buscar} disabled={rangoInvalido}>
            Buscar
          </Button>
        </div>
      </div>

      <div className={METRICAS_GRID_CLS}>
        <TarjetaMetrica etiqueta="Consultas" cifra={cifra(formatearNumero(visibles.length))} pie="Exitosas y fallidas juntas" icono="rapido" />
        <TarjetaMetrica etiqueta="Exitosas" cifra={cifra(formatearNumero(exitosas))} pie="Consultas que respondieron" icono="finalizados" />
        <TarjetaMetrica etiqueta="Fallidas" cifra={cifra(formatearNumero(fallidas))} pie="Consultas que no respondieron" icono="pago" />
        <TarjetaMetrica etiqueta="Tasa de éxito" cifra={cifra(`${porcentaje(exitosas, visibles.length)} %`)} pie="Sobre las consultas de la tabla" icono="productos" />
        {verDinero ? <TarjetaMetrica etiqueta="Total cobrado" cifra={cifra(formatearPesos(totalCobrado))} pie="Las fallidas no se cobran" icono="pago" data-testid="total-cobrado" /> : null}
      </div>

      {status === "ready" && actual?.filas?.recortado ? (
        <InlineAlert tone="warning">Se muestran las 5.000 consultas más recientes; acota el periodo.</InlineAlert>
      ) : null}

      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex flex-wrap items-center gap-3">
          {status === "ready" && cargadas.length === 0 ? null : <BuscadorTabla etiqueta="Buscar en la tabla" valor={filtros.busqueda} onCambio={filtros.setBusqueda} />}
          <p role="status" className="text-sm text-[color:var(--di-text-secondary)]">
            {status === "ready" ? `${formatearNumero(visibles.length)} ${visibles.length === 1 ? "consulta" : "consultas"}` : ""}
          </p>
        </div>
        <div className="ml-auto flex flex-wrap items-center justify-end gap-3 [&_[aria-haspopup=dialog]]:min-h-11">
          <SelectorColumnas columnas={opcionesColumnas} visibles={columnasVisibles.visibles} onCambio={columnasVisibles.setVisibles} contador />
          <Button variant="secondary" onClick={descargarExcel} disabled={status !== "ready" || visibles.length === 0}>
            Descargar Excel
          </Button>
        </div>
      </div>

      <UiStateBoundary status={status} errorMessage="No se pudo cargar el reporte detallado." onRetry={reintentar}>
        {cargadas.length === 0 ? (
          <EstadoVacio
            titulo="No hay consultas para mostrar"
            mensaje="Ninguna consulta coincide con el periodo y los filtros elegidos."
          />
        ) : (
          <DataTable
            ariaLabel="Reporte detallado de consultas"
            columns={columnas}
            rows={pg.paginar(visibles)}
            emptyContent="Ninguna fila coincide con los filtros. Cambia o quita el filtro de la columna."
            getRowKey={(r) => r.id}
            pagination={{ page: pg.page, pageSize: pg.pageSize, totalCount: visibles.length, onPageChange: pg.setPage, onPageSizeChange: pg.setPageSize }}
          />
        )}
      </UiStateBoundary>
    </section>
  );
}
