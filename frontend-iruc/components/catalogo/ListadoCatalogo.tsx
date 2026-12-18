"use client";

import Link from "next/link";
import { useCallback, useEffect, useMemo, useState } from "react";
import { Button, buttonClass } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { iconoComo } from "@flit/ui/iconoComo";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import { SelectorColumnas } from "@flit/ui/SelectorColumnas";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { usePaginacion } from "@flit/ui/usePaginacion";
import { catalogo as catalogoPorDefecto } from "@/lib/catalogo/api";
import type { CatalogoRepositorio } from "@/lib/catalogo/repositorio";
import { ESTADOS_SERVICIO, type EstadoServicio, type ServicioCatalogo } from "@/lib/catalogo/tipos";
import { EliminarServicioModal } from "./AccionesServicio";
import { AccionesFila } from "../AccionesFila";
import { GuiaServicioApi } from "@/components/integracion/GuiaServicioApi";
import { encabezadoFiltrable } from "@/components/tablas/EncabezadoFiltrable";
import { filtrarFilas, type ColumnaFiltro } from "@/lib/tablas/filtrar-filas";
import { useColumnasVisibles } from "@/lib/tablas/useColumnasVisibles";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";
import { useRouter } from "next/navigation";

const TONO: Record<EstadoServicio, StatusTone> = { Activo: "success", Prueba: "info", Inactivo: "neutral" };

// Columnas filtrables del catálogo: el `id` une el embudo de la cabecera con su accesor.
const COLUMNAS_FILTRO: ColumnaFiltro[] = [
  { id: "nombre", label: "Servicio", tipo: "texto" },
  { id: "categoria", label: "Categoría", tipo: "texto" },
  { id: "proveedor", label: "Proveedor", tipo: "texto" },
  { id: "estado", label: "Estado", tipo: "seleccion", opciones: ESTADOS_SERVICIO.map((e) => ({ value: e, label: e })) },
];
const ACCESORES = {
  columnas: {
    nombre: (s: ServicioCatalogo) => s.nombre,
    categoria: (s: ServicioCatalogo) => s.categoria,
    proveedor: (s: ServicioCatalogo) => s.proveedor,
    estado: (s: ServicioCatalogo) => s.estado,
  },
  busqueda: (s: ServicioCatalogo) => [s.nombre, s.categoria, s.proveedor],
};

/** Columnas que se pueden ocultar; «Acciones» es fija. */
const OPCIONES_COLUMNAS = COLUMNAS_FILTRO.map((c) => ({ clave: c.id, texto: c.label }));
const CLAVES_COLUMNAS = OPCIONES_COLUMNAS.map((c) => c.clave);

type Accion = { tipo: "eliminar"; servicio: ServicioCatalogo } | null;

/** Listado del catálogo de servicios: filtros por categoría y estado, tabla paginada, acciones y estados de la vista. */
export function ListadoCatalogo({ repo = catalogoPorDefecto }: { repo?: CatalogoRepositorio }) {
  const router = useRouter();
  const [categoria, setCategoria] = useState("");
  const [estado, setEstado] = useState("");
  const [categorias, setCategorias] = useState<string[]>([]);
  const [accion, setAccion] = useState<Accion>(null);
  const [guiaDe, setGuiaDe] = useState<ServicioCatalogo | null>(null);
  const [aviso, setAviso] = useState<string | null>(null);
  // El resultado lleva la consulta que lo produjo: si no coincide con la vigente, la vista está cargando.
  const [resultado, setResultado] = useState<{ clave: string; filas: ServicioCatalogo[] | null } | null>(null);
  const [intento, setIntento] = useState(0);
  const pg = usePaginacion("iruc.catalogo");
  const filtros = useTablaFiltros({ columnas: COLUMNAS_FILTRO, onCambio: () => pg.setPage(1) });
  const claveConsulta = `${categoria}|${estado}|${intento}`;

  useEffect(() => {
    let vigente = true;
    repo.categorias().then((c) => vigente && setCategorias(c)).catch(() => undefined);
    return () => {
      vigente = false;
    };
  }, [repo]);

  useEffect(() => {
    let vigente = true;
    repo
      .listar({ categoria, estado })
      .then((r) => vigente && setResultado({ clave: claveConsulta, filas: r }))
      .catch(() => vigente && setResultado({ clave: claveConsulta, filas: null }));
    return () => {
      vigente = false;
    };
  }, [repo, categoria, estado, claveConsulta]);

  const actual = resultado?.clave === claveConsulta ? resultado : null;
  const filas = useMemo(() => actual?.filas ?? [], [actual]);
  const visibles = useMemo(() => filtrarFilas(filas, filtros.condiciones, filtros.busqueda, ACCESORES), [filas, filtros.condiciones, filtros.busqueda]);
  const status: UiStatus = !actual ? "loading" : actual.filas === null ? "error" : "ready";

  const reintentar = useCallback(() => setIntento((n) => n + 1), []);

  const columnasVisibles = useColumnasVisibles("catalogo", CLAVES_COLUMNAS, undefined, (ocultas) => ocultas.forEach((c) => filtros.quitarColumna(c)));
  const columnasTabla: DataTableColumn<ServicioCatalogo>[] = [
    { key: "nombre", header: encabezadoFiltrable(COLUMNAS_FILTRO, "nombre", filtros), render: (s) => <span className="font-semibold">{s.nombre}</span> },
    { key: "categoria", header: encabezadoFiltrable(COLUMNAS_FILTRO, "categoria", filtros), render: (s) => s.categoria },
    { key: "proveedor", header: encabezadoFiltrable(COLUMNAS_FILTRO, "proveedor", filtros), render: (s) => s.proveedor },
    { key: "estado", header: encabezadoFiltrable(COLUMNAS_FILTRO, "estado", filtros), render: (s) => <StatusBadge label={s.estado} tone={TONO[s.estado]} /> },
    {
      key: "acciones",
      header: "Acciones",
      render: (s) => (
        <AccionesFila
          ariaLabel={`Acciones para ${s.nombre}`}
          items={[
            { key: "editar", label: "Editar", icon: iconoComo("lapiz"), onSelect: () => router.push(`/catalogo/${encodeURIComponent(s.codigo)}/editar`) },
            { key: "api", label: "Cómo consultarlo por API", icon: iconoComo("integraciones"), onSelect: () => setGuiaDe(s) },
            { key: "eliminar", label: "Eliminar", icon: iconoComo("papelera"), tone: "danger", onSelect: () => setAccion({ tipo: "eliminar", servicio: s }) },
          ]}
        />
      ),
    },
  ];
  const columnas = columnasTabla.filter((c) => c.key === "acciones" || columnasVisibles.esVisible(c.key));
  const limpiar = () => {
    setCategoria("");
    setEstado("");
    filtros.limpiar();
    pg.setPage(1);
  };
  const opcionesCategoria = useMemo(() => categorias.map((c) => ({ value: c, label: c })), [categorias]);
  const opcionesEstado = useMemo(() => ESTADOS_SERVICIO.map((e) => ({ value: e, label: e })), []);

  return (
    <section aria-labelledby="titulo-catalogo" className="flex flex-col gap-4 pb-28">
      <CabeceraModulo
        as="section"
        tituloId="titulo-catalogo"
        aria-labelledby="titulo-catalogo"
        titulo="Catálogo de servicios"
        descripcion="Servicios de consulta disponibles, su proveedor y su estado"
        icono="integraciones"
        acciones={
          <Link href="/catalogo/nuevo" className={buttonClass({ variant: "primary" })}>
            Nuevo servicio
          </Link>
        }
      />

      <div className="flex flex-wrap items-end justify-between gap-3">
      <div className="grid min-w-0 flex-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <SearchableSelect
          label="Categoría"
          options={opcionesCategoria}
          value={categoria}
          defaultLabel="Todas las categorías"
          onChange={(v) => {
            setCategoria(v);
            pg.setPage(1);
          }}
        />
        <SearchableSelect
          label="Estado"
          options={opcionesEstado}
          value={estado}
          defaultLabel="Todos los estados"
          onChange={(v) => {
            setEstado(v);
            pg.setPage(1);
          }}
        />
      </div>
      <SelectorColumnas columnas={OPCIONES_COLUMNAS} visibles={columnasVisibles.visibles} onCambio={columnasVisibles.setVisibles} contador />
      </div>

      {aviso ? (
        <InlineAlert tone="success" title="Listo">
          {aviso}
        </InlineAlert>
      ) : null}

      {guiaDe ? <GuiaServicioApi codigo={guiaDe.codigo} nombre={guiaDe.nombre} onCerrar={() => setGuiaDe(null)} /> : null}

      {accion?.tipo === "eliminar" ? (
        <EliminarServicioModal
          repo={repo}
          servicio={accion.servicio}
          onCerrar={() => setAccion(null)}
          onHecho={(mensaje) => {
            setAccion(null);
            setAviso(mensaje);
            reintentar();
          }}
        />
      ) : null}

      <UiStateBoundary status={status} errorMessage="No se pudo cargar el catálogo." onRetry={reintentar}>
        {visibles.length === 0 ? (
          <EstadoVacio
            titulo="No hay servicios para mostrar"
            mensaje="Ningún servicio coincide con los filtros elegidos."
            acciones={[
              <Button key="limpiar" variant="secondary" onClick={limpiar}>
                Quitar filtros
              </Button>,
            ]}
          />
        ) : (
          <DataTable
            ariaLabel="Catálogo de servicios"
            columns={columnas}
            rows={pg.paginar(visibles)}
            getRowKey={(s) => s.id}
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
    </section>
  );
}
