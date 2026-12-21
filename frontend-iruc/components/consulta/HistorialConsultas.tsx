"use client";

import { useCallback, useEffect, useId, useMemo, useState } from "react";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { iconoComo } from "@flit/ui/iconoComo";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { Modal } from "@flit/ui/Modal";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import { SelectorColumnas } from "@flit/ui/SelectorColumnas";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { usePaginacion } from "@flit/ui/usePaginacion";
import { consulta as consultaPorDefecto } from "@/lib/consulta/api";
import { AccionesFila } from "@/components/AccionesFila";
import type { ConsultaRepositorio } from "@/lib/consulta/repositorio";
import { RESULTADOS_CONSULTA, type DetalleConsulta, type RegistroHistorial, type ResultadoConsulta, type ServicioHabilitado } from "@/lib/consulta/tipos";
import { formatearFechaHora, formatearPesos } from "@/lib/formato";
import { encabezadoFiltrable } from "@/components/tablas/EncabezadoFiltrable";
import { filtrarFilas, type ColumnaFiltro } from "@/lib/tablas/filtrar-filas";
import { useColumnasVisibles } from "@/lib/tablas/useColumnasVisibles";
import { useTablaFiltros, type TablaFiltrosEstado } from "@/lib/tablas/useTablaFiltros";
import { csvDesde, descargarCsv, sufijoFecha, type ColumnaCsv } from "@/lib/exportar/csv";
import { WIZARD_INPUT, WIZARD_LABEL } from "../catalogo/wizard-field-styles";
import { ResultadoConsulta as ResultadoDetalle } from "./ResultadoConsulta";

const TONO: Record<ResultadoConsulta, StatusTone> = { Exitosa: "success", Fallida: "danger" };

/** Origen en lenguaje normal: el backend guarda «web» o «api». */
export function etiquetaOrigen(origen: string): string {
  const o = origen.trim().toLowerCase();
  if (o === "web") return "Portal web";
  if (o === "api") return "Integración (API)";
  return origen;
}

/** Un correo en una fila y un texto genérico en otra confunde: se muestra el nombre o un rótulo único. */
export function quienConsulto(r: RegistroHistorial): string {
  return r.nombreUsuario && !r.nombreUsuario.includes("@") ? r.nombreUsuario : "Usuario de la compañía";
}

// El dato consultado no va en la tabla: se ve al abrir la consulta («Ver consulta»).
// Cada columna filtrable usa el mismo `id` en `COLUMNAS_FILTRO` y en `ACCESORES`.
const ORIGENES = ["Portal web", "Integración (API)"].map((v) => ({ value: v, label: v }));
export const COLUMNAS_FILTRO: ColumnaFiltro[] = [
  { id: "fecha", label: "Fecha", tipo: "fecha" },
  { id: "servicio", label: "Servicio", tipo: "texto" },
  { id: "usuario", label: "Quién consultó", tipo: "texto" },
  { id: "origen", label: "Desde", tipo: "seleccion", opciones: ORIGENES },
  { id: "resultado", label: "Resultado", tipo: "seleccion", opciones: RESULTADOS_CONSULTA.map((r) => ({ value: r, label: r })) },
];
export const ACCESORES = {
  columnas: {
    fecha: (r: RegistroHistorial) => r.fecha,
    servicio: (r: RegistroHistorial) => r.servicio,
    usuario: (r: RegistroHistorial) => quienConsulto(r),
    origen: (r: RegistroHistorial) => etiquetaOrigen(r.origen),
    resultado: (r: RegistroHistorial) => r.resultado,
  },
  busqueda: (r: RegistroHistorial) => [r.servicio, quienConsulto(r)],
};
/** Columnas que la persona puede mostrar u ocultar (la de «Acciones» es fija). El orden es el de la tabla. */
const OPCIONES_COLUMNAS = COLUMNAS_FILTRO.map((c) => ({ clave: c.id, texto: c.label }));
const CLAVES_COLUMNAS = OPCIONES_COLUMNAS.map((c) => c.clave);
const COLUMNAS_CSV: Record<string, ColumnaCsv<RegistroHistorial>> = {
  fecha: { titulo: "Fecha", valor: (r) => formatearFechaHora(r.fecha) },
  servicio: { titulo: "Servicio", valor: (r) => r.servicio },
  usuario: { titulo: "Quién consultó", valor: (r) => quienConsulto(r) },
  origen: { titulo: "Desde", valor: (r) => etiquetaOrigen(r.origen) },
  resultado: { titulo: "Resultado", valor: (r) => r.resultado },
};

/** Encabezado con embudo de filtro para la columna `id` (el rótulo sale de `COLUMNAS_FILTRO`). */
const encabezado = (id: string, filtros: TablaFiltrosEstado) => encabezadoFiltrable(COLUMNAS_FILTRO, id, filtros);

/** Lo que se consultó y lo que respondió el proveedor, con la misma vista Resumen/JSON del resultado de la consulta. */
function CuerpoDetalle({ d }: { d: DetalleConsulta }) {
  const tieneContenido = d.dato !== null || d.datos !== null || d.respuesta !== null;
  const campos: [string, string][] = [
    ["Servicio", d.servicio],
    ["Fecha", formatearFechaHora(d.fecha)],
    ["Quién consultó", quienConsulto(d)],
    ["Desde", etiquetaOrigen(d.origen)],
    ["Resultado", d.resultado],
    ["Cobrado", formatearPesos(d.precioCobrado)],
  ];
  return (
    <div className="flex min-w-0 flex-col gap-4">
      <dl className="grid gap-x-6 gap-y-4 rounded-[9px] border border-[color:var(--di-border)] bg-white p-5 sm:grid-cols-2 lg:grid-cols-3">
        {campos.map(([etiqueta, valor]) => (
          <div key={etiqueta}>
            <dt className="text-xs font-semibold uppercase tracking-wide text-[color:var(--di-text-tertiary)]">{etiqueta}</dt>
            <dd className="text-sm font-semibold text-[color:var(--di-text-primary)]">{valor}</dd>
          </div>
        ))}
      </dl>
      {tieneContenido ? (
        <>
          <div className="flex min-w-0 flex-col gap-1.5">
            <span className={WIZARD_LABEL}>Dato consultado</span>
            <p className="break-all text-sm text-[color:var(--di-text-primary)]">{d.dato ?? "No hay dato guardado para esta consulta."}</p>
          </div>
          <ResultadoDetalle datos={d.datos} jsonCompleto={d.respuesta} />
        </>
      ) : (
        <InlineAlert tone="info">Esta consulta se hizo antes de guardar su contenido: no hay dato ni respuesta para mostrar.</InlineAlert>
      )}
    </div>
  );
}

/** Historial de consultas del cliente: filtros por fecha, servicio y resultado, tabla paginada y estados de la vista. */
export function HistorialConsultas({ repo = consultaPorDefecto }: { repo?: ConsultaRepositorio }) {
  const base = useId();
  const [desde, setDesde] = useState("");
  const [hasta, setHasta] = useState("");
  const [servicioId, setServicioId] = useState("");
  const [resultado, setResultado] = useState("");
  const [servicios, setServicios] = useState<ServicioHabilitado[]>([]);
  // El resultado lleva la consulta que lo produjo: si no coincide con la vigente, la vista está cargando.
  const [datos, setDatos] = useState<{ clave: string; filas: RegistroHistorial[] | null } | null>(null);
  const [intento, setIntento] = useState(0);
  const pg = usePaginacion("iruc.historial");
  const filtros = useTablaFiltros({ columnas: COLUMNAS_FILTRO, onCambio: () => pg.setPage(1) });
  const [seleccion, setSeleccion] = useState<string | null>(null);
  const [detalle, setDetalle] = useState<{ id: string; valor: DetalleConsulta | null } | null>(null);
  const [intentoDetalle, setIntentoDetalle] = useState(0);
  const clave = `${desde}|${hasta}|${servicioId}|${resultado}|${intento}`;

  useEffect(() => {
    let vigente = true;
    repo.servicios().then((s) => vigente && setServicios(s)).catch(() => undefined);
    return () => {
      vigente = false;
    };
  }, [repo]);

  useEffect(() => {
    let vigente = true;
    repo
      .historial({ desde, hasta, servicioId, resultado })
      .then((r) => vigente && setDatos({ clave, filas: r }))
      .catch(() => vigente && setDatos({ clave, filas: null }));
    return () => {
      vigente = false;
    };
  }, [repo, desde, hasta, servicioId, resultado, clave]);

  useEffect(() => {
    if (!seleccion) return;
    let vigente = true;
    repo
      .detalle(seleccion)
      .then((valor) => vigente && setDetalle({ id: seleccion, valor }))
      .catch(() => vigente && setDetalle({ id: seleccion, valor: null }));
    return () => {
      vigente = false;
    };
  }, [repo, seleccion, intentoDetalle]);

  const detalleActual = detalle && detalle.id === seleccion ? detalle : null;
  const columnasTabla: DataTableColumn<RegistroHistorial>[] = [
    { key: "fecha", header: encabezado("fecha", filtros), render: (r) => formatearFechaHora(r.fecha) },
    { key: "servicio", header: encabezado("servicio", filtros), render: (r) => <span className="font-semibold">{r.servicio}</span> },
    { key: "usuario", header: encabezado("usuario", filtros), render: (r) => quienConsulto(r) },
    { key: "origen", header: encabezado("origen", filtros), render: (r) => etiquetaOrigen(r.origen) },
    { key: "resultado", header: encabezado("resultado", filtros), render: (r) => <StatusBadge label={r.resultado} tone={TONO[r.resultado]} /> },
    {
      key: "acciones",
      header: "Acciones",
      render: (r) => <AccionesFila ariaLabel={`Acciones para la consulta de ${r.servicio}`} items={[{ key: "ver", label: "Ver consulta", icon: iconoComo("ojo"), onSelect: () => setSeleccion(r.id) }]} />,
    },
  ];

  // Lo que se ve es lo que se exporta. Al ocultar una columna se quita su filtro para no dejar filtros invisibles.
  const columnasVisibles = useColumnasVisibles("historial", CLAVES_COLUMNAS, undefined, (ocultas) => ocultas.forEach((c) => filtros.quitarColumna(c)));
  const columnas = columnasTabla.filter((c) => c.key === "acciones" || columnasVisibles.esVisible(c.key));

  const actual = datos?.clave === clave ? datos : null;
  const filas = useMemo(() => actual?.filas ?? [], [actual]);
  const visibles = useMemo(() => filtrarFilas(filas, filtros.condiciones, filtros.busqueda, ACCESORES), [filas, filtros.condiciones, filtros.busqueda]);
  const status: UiStatus = !actual ? "loading" : actual.filas === null ? "error" : "ready";
  const hayFiltros = Boolean(desde || hasta || servicioId || resultado) || filtros.hayFiltros;

  const reintentar = useCallback(() => setIntento((n) => n + 1), []);
  const limpiar = () => {
    setDesde("");
    setHasta("");
    setServicioId("");
    setResultado("");
    filtros.limpiar();
    pg.setPage(1);
  };
  const exportar = () => descargarCsv(`historial-consultas-${sufijoFecha()}.csv`, csvDesde(columnasVisibles.visibles.map((k) => COLUMNAS_CSV[k]), visibles));
  const opcionesServicio = useMemo(() => servicios.map((s) => ({ value: s.id, label: s.nombre })), [servicios]);
  const opcionesResultado = useMemo(() => RESULTADOS_CONSULTA.map((r) => ({ value: r, label: r })), []);
  const alFiltrar = (fn: () => void) => {
    fn();
    pg.setPage(1);
  };

  return (
    <section aria-labelledby="titulo-historial" className="flex flex-col gap-4 pb-28">
      <CabeceraModulo
        as="section"
        tituloId="titulo-historial"
        aria-labelledby="titulo-historial"
        titulo="Historial de consultas"
        descripcion="Quién consultó, desde dónde y con qué resultado"
        icono="historial-placa"
      />

      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <div className="flex flex-col gap-1">
          <label htmlFor={`${base}-desde`} className={WIZARD_LABEL}>
            Desde
          </label>
          <input id={`${base}-desde`} type="date" className={WIZARD_INPUT} value={desde} max={hasta || undefined} onChange={(e) => alFiltrar(() => setDesde(e.target.value))} />
        </div>
        <div className="flex flex-col gap-1">
          <label htmlFor={`${base}-hasta`} className={WIZARD_LABEL}>
            Hasta
          </label>
          <input id={`${base}-hasta`} type="date" className={WIZARD_INPUT} value={hasta} min={desde || undefined} onChange={(e) => alFiltrar(() => setHasta(e.target.value))} />
        </div>
        <div className="flex flex-col gap-1">
          <span className={WIZARD_LABEL}>Servicio</span>
          <SearchableSelect label="Servicio" hideLabel options={opcionesServicio} value={servicioId} defaultLabel="Todos los servicios" onChange={(v) => alFiltrar(() => setServicioId(v))} />
        </div>
        <div className="flex flex-col gap-1">
          <span className={WIZARD_LABEL}>Resultado</span>
          <SearchableSelect label="Resultado" hideLabel options={opcionesResultado} value={resultado} defaultLabel="Todos los resultados" onChange={(v) => alFiltrar(() => setResultado(v))} />
        </div>
      </div>

      <div className="flex flex-wrap items-center justify-end gap-2">
        <SelectorColumnas columnas={OPCIONES_COLUMNAS} visibles={columnasVisibles.visibles} onCambio={columnasVisibles.setVisibles} contador />
        <Button variant="secondary" onClick={exportar} disabled={status !== "ready" || visibles.length === 0}>
          Exportar CSV
        </Button>
      </div>

      <UiStateBoundary status={status} errorMessage="No se pudo cargar el historial." onRetry={reintentar}>
        {visibles.length === 0 ? (
          <EstadoVacio
            titulo="No hay consultas para mostrar"
            mensaje={hayFiltros ? "Ninguna consulta coincide con los filtros elegidos." : "Todavía no se ha hecho ninguna consulta."}
            acciones={
              hayFiltros
                ? [
                    <Button key="limpiar" variant="secondary" onClick={limpiar}>
                      Quitar filtros
                    </Button>,
                  ]
                : undefined
            }
          />
        ) : (
          <DataTable
            ariaLabel="Historial de consultas"
            columns={columnas}
            rows={pg.paginar(visibles)}
            getRowKey={(r) => r.id}
            pagination={{
              page: pg.page,
              pageSize: pg.pageSize,
              totalCount: visibles.length,
              onPageChange: pg.setPage,
              onPageSizeChange: pg.setPageSize,
            }}
          />
        )}
      </UiStateBoundary>

      {seleccion ? (
        <Modal open onClose={() => setSeleccion(null)} title="Consulta realizada" description="Lo que se consultó y lo que respondió el proveedor." size="2xl">
          <UiStateBoundary
            status={!detalleActual ? "loading" : !detalleActual.valor ? "error" : "ready"}
            errorMessage="No se pudo cargar la consulta."
            onRetry={() => {
              setDetalle(null);
              setIntentoDetalle((n) => n + 1);
            }}
          >
            {detalleActual?.valor ? <CuerpoDetalle d={detalleActual.valor} /> : null}
          </UiStateBoundary>
        </Modal>
      ) : null}
    </section>
  );
}
