"use client";

import Link from "next/link";
import { useCallback, useEffect, useMemo, useState } from "react";
import { Button, buttonClass } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { usePaginacion } from "@flit/ui/usePaginacion";
import { catalogo as catalogoPorDefecto } from "@/lib/catalogo/muestra";
import type { CatalogoRepositorio } from "@/lib/catalogo/repositorio";
import { ESTADOS_SERVICIO, type EstadoServicio, type ServicioCatalogo } from "@/lib/catalogo/tipos";

const TONO: Record<EstadoServicio, StatusTone> = { Activo: "success", Prueba: "info", Inactivo: "neutral" };

const COLUMNAS: DataTableColumn<ServicioCatalogo>[] = [
  { key: "nombre", header: "Servicio", render: (s) => <span className="font-semibold">{s.nombre}</span> },
  { key: "categoria", header: "Categoría", render: (s) => s.categoria },
  { key: "proveedor", header: "Proveedor", render: (s) => s.proveedor },
  { key: "estado", header: "Estado", render: (s) => <StatusBadge label={s.estado} tone={TONO[s.estado]} /> },
];

/** Listado del catálogo de servicios: filtros por categoría y estado, tabla paginada y estados de la vista. */
export function ListadoCatalogo({ repo = catalogoPorDefecto }: { repo?: CatalogoRepositorio }) {
  const [categoria, setCategoria] = useState("");
  const [estado, setEstado] = useState("");
  const [categorias, setCategorias] = useState<string[]>([]);
  // El resultado lleva la consulta que lo produjo: si no coincide con la vigente, la vista está cargando.
  const [resultado, setResultado] = useState<{ clave: string; filas: ServicioCatalogo[] | null } | null>(null);
  const [intento, setIntento] = useState(0);
  const pg = usePaginacion("iruc.catalogo");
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
  const filas = actual?.filas ?? [];
  const status: UiStatus = !actual ? "loading" : actual.filas === null ? "error" : "ready";

  const reintentar = useCallback(() => setIntento((n) => n + 1), []);
  const limpiar = () => {
    setCategoria("");
    setEstado("");
    pg.setPage(1);
  };
  const opcionesCategoria = useMemo(() => categorias.map((c) => ({ value: c, label: c })), [categorias]);
  const opcionesEstado = useMemo(() => ESTADOS_SERVICIO.map((e) => ({ value: e, label: e })), []);

  return (
    <section aria-labelledby="titulo-catalogo" className="flex flex-col gap-4">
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

      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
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

      <UiStateBoundary status={status} errorMessage="No se pudo cargar el catálogo." onRetry={reintentar}>
        {filas.length === 0 ? (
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
            columns={COLUMNAS}
            rows={pg.paginar(filas)}
            getRowKey={(s) => s.id}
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
