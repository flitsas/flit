"use client";

import { useEffect, useMemo, useState } from "react";
import { Button } from "@flit/ui/Button";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { VehicleLoader } from "@flit/ui/Loader";
import { usePaginacion } from "@flit/ui/usePaginacion";
import { catalogo } from "@/lib/catalogo/api";
import type { ServicioCatalogo } from "@/lib/catalogo/tipos";
import { urlIdentidadConfigurada } from "@/lib/integracion/guia";
import { useUrlsPublicasIruc } from "@/components/integracion/UrlsPublicasIruc";
import { Codigo, TarjetaPaso } from "./Tarjetas";
import { GuiaServicioApi } from "./GuiaServicioApi";

/**
 * Épica #14780 — «Probar por API» del Super Admin. Entra con su correo y contraseña, igual que un usuario de compañía, y usa
 * el token contra la misma ruta de la consulta web (`/api/v1/iruc/consultas/{codigo}`), en modo prueba: sin cupo, sin cobro
 * y sin historial. Cada servicio muestra su ruta real con su código, sin marcadores.
 */
export function PruebaApiFlit() {
  const [servicios, setServicios] = useState<ServicioCatalogo[] | null>(null);
  const [error, setError] = useState(false);
  const [busqueda, setBusqueda] = useState("");
  const [seleccionado, setSeleccionado] = useState<ServicioCatalogo | null>(null);
  const pg = usePaginacion("iruc.integracion.servicios");

  useEffect(() => {
    let vigente = true;
    catalogo
      .listar({ estado: "Activo" })
      .then((lista) => {
        if (!vigente) return;
        setServicios(lista);
      })
      .catch(() => vigente && setError(true));
    return () => {
      vigente = false;
    };
  }, []);

  const filtrados = useMemo(() => {
    const termino = busqueda.trim().toLowerCase();
    if (!servicios) return [];
    if (!termino) return servicios;
    return servicios.filter(
      (s) => s.nombre.toLowerCase().includes(termino) || s.codigo.toLowerCase().includes(termino) || s.categoria.toLowerCase().includes(termino),
    );
  }, [servicios, busqueda]);

  const columnas = useMemo<DataTableColumn<ServicioCatalogo>[]>(
    () => [
      {
        key: "nombre",
        header: "Servicio",
        render: (s) => (
          <span className={s.id === seleccionado?.id ? "font-semibold text-[color:var(--di-action)]" : "font-semibold"}>{s.nombre}</span>
        ),
      },
      { key: "codigo", header: "Código", render: (s) => <code className="text-xs">{s.codigo}</code> },
      { key: "categoria", header: "Categoría", render: (s) => s.categoria },
      {
        key: "ver",
        header: "",
        align: "right",
        render: (s) => (
          <Button variant="secondary" onClick={() => setSeleccionado(s)}>
            Cómo consultarlo por API
          </Button>
        ),
      },
    ],
    [],
  );

  const urls = useUrlsPublicasIruc();
  const identidad = (urls.desdeServidor ? urls.identidad : urlIdentidadConfigurada()) || "{URL_IDENTIDAD}";

  return (
    <div className="flex flex-col gap-5 text-sm">
      <section aria-labelledby="prueba-token" className="flex flex-col gap-3">
        <h3 id="prueba-token" className="font-semibold text-[color:var(--di-text-primary)]">
          Autenticación
        </h3>
        <div className="grid gap-3 md:grid-cols-2">
          <TarjetaPaso n={1} titulo="Obtén tu token de acceso" className="md:col-span-2">
            <p className="text-[color:var(--di-text-secondary)]">
              Inicia sesión con tu correo y contraseña de Super Admin.
            </p>
            <div className="grid gap-3 lg:grid-cols-2">
              <Codigo>{`POST ${identidad}/api/v1/auth/login
Content-Type: application/json

{"email": "<tu correo>", "password": "<tu contraseña>"}`}</Codigo>
              <Codigo>{`curl -X POST "${identidad}/api/v1/auth/login" \\
  -H "Content-Type: application/json" \\
  -d '{"email": "<tu correo>", "password": "<tu contraseña>"}'`}</Codigo>
            </div>
          </TarjetaPaso>
          <TarjetaPaso n={2} titulo="Guarda el accessToken">
            <p className="text-[color:var(--di-text-secondary)]">La respuesta trae el token en <code className="font-mono text-xs">accessToken</code>.</p>
            <Codigo>{`{
  "accessToken": "<token>",
  "tokenType": "Bearer",
  "expiresInSeconds": 43200
}`}</Codigo>
          </TarjetaPaso>
          <TarjetaPaso n={3} titulo="Úsalo en cada consulta">
            <p className="text-[color:var(--di-text-secondary)]">Envíalo en el encabezado Authorization.</p>
            <Codigo>{`Authorization: Bearer <accessToken>`}</Codigo>
          </TarjetaPaso>
        </div>
      </section>

      <section aria-labelledby="prueba-servicios" className="flex flex-col gap-3">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h3 id="prueba-servicios" className="font-semibold text-[color:var(--di-text-primary)]">
            Servicios activos
          </h3>
          <input
            type="search"
            aria-label="Buscar servicio por nombre, código o categoría"
            value={busqueda}
            onChange={(e) => {
              setBusqueda(e.target.value);
              pg.setPage(1);
            }}
            placeholder="Buscar por nombre, código o categoría"
            className="w-full max-w-sm rounded-[9px] border border-[color:var(--di-border)] bg-[color:var(--di-surface)] px-3 py-2 text-sm"
          />
        </div>

        {error ? (
          <EstadoVacio titulo="No se pudo cargar el catálogo" mensaje="Intenta de nuevo en un momento." />
        ) : servicios === null ? (
          <VehicleLoader label="Cargando servicios…" />
        ) : servicios.length === 0 ? (
          <EstadoVacio titulo="No hay servicios activos" mensaje="Activa un servicio en el catálogo para consultarlo por API." />
        ) : filtrados.length === 0 ? (
          <EstadoVacio titulo="Ningún servicio coincide" mensaje="Prueba con otro nombre, código o categoría." />
        ) : (
          <DataTable
            ariaLabel="Servicios activos para consultar por API"
            columns={columnas}
            rows={pg.paginar(filtrados)}
            getRowKey={(s) => s.id}
            pagination={{
              page: pg.page,
              pageSize: pg.pageSize,
              totalCount: filtrados.length,
              onPageChange: pg.setPage,
              onPageSizeChange: pg.setPageSize,
            }}
          />
        )}
      </section>
      {seleccionado ? (
        <GuiaServicioApi prueba codigo={seleccionado.codigo} nombre={seleccionado.nombre} onCerrar={() => setSeleccionado(null)} />
      ) : null}
    </div>
  );
}
