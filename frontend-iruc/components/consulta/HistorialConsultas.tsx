"use client";

import { useCallback, useEffect, useId, useMemo, useState } from "react";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { usePaginacion } from "@flit/ui/usePaginacion";
import { consulta as consultaPorDefecto } from "@/lib/consulta/muestra";
import type { ConsultaRepositorio } from "@/lib/consulta/repositorio";
import { RESULTADOS_CONSULTA, type RegistroHistorial, type ResultadoConsulta, type ServicioHabilitado } from "@/lib/consulta/tipos";
import { formatearFechaHora } from "@/lib/formato";
import { WIZARD_INPUT, WIZARD_LABEL } from "../catalogo/wizard-field-styles";

const TONO: Record<ResultadoConsulta, StatusTone> = { Exitosa: "success", Fallida: "danger" };

// Sin columna del dato consultado: el historial nunca lo guarda ni lo muestra.
const COLUMNAS: DataTableColumn<RegistroHistorial>[] = [
  { key: "fecha", header: "Fecha", render: (r) => formatearFechaHora(r.fecha) },
  { key: "servicio", header: "Servicio", render: (r) => <span className="font-semibold">{r.servicio}</span> },
  { key: "usuario", header: "Usuario", render: (r) => r.usuario },
  { key: "origen", header: "Origen", render: (r) => r.origen },
  { key: "resultado", header: "Resultado", render: (r) => <StatusBadge label={r.resultado} tone={TONO[r.resultado]} /> },
];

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

  const actual = datos?.clave === clave ? datos : null;
  const filas = actual?.filas ?? [];
  const status: UiStatus = !actual ? "loading" : actual.filas === null ? "error" : "ready";
  const hayFiltros = Boolean(desde || hasta || servicioId || resultado);

  const reintentar = useCallback(() => setIntento((n) => n + 1), []);
  const limpiar = () => {
    setDesde("");
    setHasta("");
    setServicioId("");
    setResultado("");
    pg.setPage(1);
  };
  const opcionesServicio = useMemo(() => servicios.map((s) => ({ value: s.id, label: s.nombre })), [servicios]);
  const opcionesResultado = useMemo(() => RESULTADOS_CONSULTA.map((r) => ({ value: r, label: r })), []);
  const alFiltrar = (fn: () => void) => {
    fn();
    pg.setPage(1);
  };

  return (
    <section aria-labelledby="titulo-historial" className="flex flex-col gap-4">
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
        <SearchableSelect label="Servicio" options={opcionesServicio} value={servicioId} defaultLabel="Todos los servicios" onChange={(v) => alFiltrar(() => setServicioId(v))} />
        <SearchableSelect label="Resultado" options={opcionesResultado} value={resultado} defaultLabel="Todos los resultados" onChange={(v) => alFiltrar(() => setResultado(v))} />
      </div>

      <UiStateBoundary status={status} errorMessage="No se pudo cargar el historial." onRetry={reintentar}>
        {filas.length === 0 ? (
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
            columns={COLUMNAS}
            rows={pg.paginar(filas)}
            getRowKey={(r) => r.id}
            pagination={{
              page: pg.page,
              pageSize: pg.pageSize,
              totalCount: filas.length,
              onPageChange: pg.setPage,
              onPageSizeChange: pg.setPageSize,
            }}
          />
        )}
      </UiStateBoundary>
    </section>
  );
}
