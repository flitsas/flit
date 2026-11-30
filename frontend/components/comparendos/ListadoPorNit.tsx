"use client";

// HU #14759 (Feature #14758, Épica #12553) — listados de comparendos y de resoluciones de un NIT, en Trámites. Se abren
// desde «Más información» de las tarjetas del dashboard (HU #14765), bajo Inicio. Pestañas para pasar de uno a otro del
// mismo NIT. Tabla con el modelo de Trámites y paginación de
// servidor (10/20/30/50). Un usuario de organismo de tránsito no ve datos; una empresa sin el producto, tampoco.
import Link from "next/link";
import { useCallback, useEffect, useMemo, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { PESTANAS_LISTA_CLS, pestanaClass } from "@flit/ui/Pestanas";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { CarLoaderModal } from "@/components/atom/CarLoader";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { ModuleTitle } from "@/components/atom/modules/ModuleTitle";
import { usePaginacion } from "@/components/atom/usePaginacion";
import { fetchComparendosDeNit, fetchResolucionesDeNit } from "@/lib/api/analytics";
import { getToken } from "@/lib/api/client";
import { ApiError } from "@/lib/api/types";
import type {
  ComparendoNitItem,
  ComparendosNitCabecera,
  ComparendosNitListado,
  ResolucionNitItem,
} from "@/lib/api/types";
import { decodeJwtPayload, isOtUser } from "@/lib/auth/jwt";
import { rutaInicio, rutaListadoNit, type ListadoNit } from "@/lib/comparendos/destinos";
import { formatCOP } from "@/lib/format/currency";
import { formatDateOnly } from "@/lib/format/date-only";

const SIN_DATO = "—";
const MSG_SIN_ACCESO = "Tu cuenta no tiene acceso a este listado.";
const MSG_SIN_PRODUCTO = "Comparendos aún no está disponible para tu cuenta.";
const MSG_NO_ENCONTRADO = "No encontramos este NIT. Vuelve al inicio y elígelo de nuevo.";
const MSG_NO_DISPONIBLE = "Comparendos no está disponible por ahora. Intenta de nuevo en unos minutos.";
const MSG_ERROR = "No se pudo cargar el listado.";

const texto = (v: string | null | undefined) => (v && v.trim() ? v : SIN_DATO);
const fecha = (v: string | null | undefined) => formatDateOnly(v) || SIN_DATO;
const valor = (v: number | null | undefined) => (v == null ? SIN_DATO : formatCOP(v));

const COLUMNAS_COMPARENDOS: DataTableColumn<ComparendoNitItem>[] = [
  { key: "numero", header: "Número", render: (c) => <span className="font-semibold">{c.number}</span> },
  { key: "fecha", header: "Fecha", render: (c) => fecha(c.imposedOn) },
  { key: "placa", header: "Placa", render: (c) => texto(c.plate) },
  {
    key: "infraccion",
    header: "Infracción",
    render: (c) => texto([c.infractionCode, c.infractionDescription].filter(Boolean).join(" - ")),
  },
  { key: "organismo", header: "Organismo", render: (c) => texto(c.transitOffice) },
  { key: "estado", header: "Estado legal", render: (c) => texto(c.legalStatus) },
  { key: "valor", header: "Valor", align: "right", render: (c) => valor(c.value) },
];

const COLUMNAS_RESOLUCIONES: DataTableColumn<ResolucionNitItem>[] = [
  { key: "numero", header: "Número", render: (r) => <span className="font-semibold">{r.number}</span> },
  { key: "fecha", header: "Fecha", render: (r) => fecha(r.date) },
  { key: "comparendo", header: "Comparendo de origen", render: (r) => texto(r.sourceComparendoNumber) },
  { key: "secretaria", header: "Secretaría", render: (r) => texto(r.secretaria) },
  { key: "estado", header: "Estado", render: (r) => texto(r.sourceStatus) },
  { key: "valor", header: "Valor", align: "right", render: (r) => valor(r.value) },
];

type Fila = ComparendoNitItem | ResolucionNitItem;

interface Props {
  listado: ListadoNit;
  nitId: string;
  /** Solo SuperAdmin: la empresa elegida en su Inicio (`?tenantId=`). */
  tenantId?: string;
}

function mensajeDeError(err: unknown): { texto: string; sinAcceso: boolean } {
  if (err instanceof ApiError) {
    if (err.status === 403) return { texto: MSG_SIN_ACCESO, sinAcceso: true };
    if (err.status === 404) return { texto: MSG_NO_ENCONTRADO, sinAcceso: true };
    if (err.status === 503) return { texto: MSG_NO_DISPONIBLE, sinAcceso: false };
  }
  return { texto: MSG_ERROR, sinAcceso: false };
}

export function ListadoPorNit({ listado, nitId, tenantId }: Props) {
  const esComparendos = listado === "comparendos";
  const titulo = esComparendos ? "Comparendos" : "Resoluciones";
  const esOt = useMemo(() => isOtUser(decodeJwtPayload(getToken())), []);
  const pg = usePaginacion(esComparendos ? "comparendos.nit.comparendos" : "comparendos.nit.resoluciones");
  const { page, pageSize, setPage, setPageSize } = pg;

  const [status, setStatus] = useState<UiStatus>("loading");
  const [datos, setDatos] = useState<ComparendosNitListado<Fila> | null>(null);
  const [error, setError] = useState(MSG_ERROR);
  const [sinAcceso, setSinAcceso] = useState(false);
  const [reloadKey, setReloadKey] = useState(0);
  const reintentar = useCallback(() => setReloadKey((k) => k + 1), []);

  useEffect(() => {
    if (esOt) return;
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga async: el resto de setState ocurre tras el await
    setStatus("loading");
    const pedir = esComparendos ? fetchComparendosDeNit : fetchResolucionesDeNit;
    (pedir(nitId, { tenantId, page, pageSize }, controller.signal) as Promise<ComparendosNitListado<Fila>>)
      .then((res) => {
        if (controller.signal.aborted) return;
        setDatos(res);
        setStatus(res.items.length === 0 ? "empty" : "ready");
      })
      .catch((err: unknown) => {
        if (controller.signal.aborted || (err as Error).name === "AbortError") return;
        const m = mensajeDeError(err);
        setError(m.texto);
        setSinAcceso(m.sinAcceso);
        setStatus("error");
      });
    return () => controller.abort();
  }, [esOt, esComparendos, nitId, tenantId, page, pageSize, reloadKey]);

  const cabecera: ComparendosNitCabecera | null | undefined = datos?.nit;
  const total = datos?.total ?? 0;
  const columnas = (esComparendos ? COLUMNAS_COMPARENDOS : COLUMNAS_RESOLUCIONES) as DataTableColumn<Fila>[];
  const iconoModulo = esComparendos ? "comparendos" : "documentos";

  const volver = (
    <Link
      href={rutaInicio(tenantId)}
      className="flex w-fit items-center gap-1.5 text-xs font-semibold text-flit-brand focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
    >
      <Icono nombre="izquierda" className="h-3.5 w-3.5" />
      Volver al inicio
    </Link>
  );

  if (esOt || (status === "error" && sinAcceso)) {
    return (
      <div className="flex flex-col gap-4" data-testid="listado-nit-sin-acceso">
        {volver}
        <ModuleTitle title={titulo} ilustracion={iconoModulo} />
        <InlineAlert tone="warning">{esOt ? MSG_SIN_ACCESO : error}</InlineAlert>
      </div>
    );
  }

  if (status !== "loading" && datos && !datos.moduleEnabled) {
    return (
      <div className="flex flex-col gap-4" data-testid="listado-nit-sin-producto">
        {volver}
        <ModuleTitle title={titulo} ilustracion={iconoModulo} />
        <InlineAlert tone="info">{MSG_SIN_PRODUCTO}</InlineAlert>
      </div>
    );
  }

  const pestanas: { id: ListadoNit; label: string }[] = [
    { id: "comparendos", label: "Comparendos" },
    { id: "resoluciones", label: "Resoluciones" },
  ];

  return (
    <div className="flex flex-col gap-4" data-testid={`listado-nit-${listado}`}>
      {volver}
      <ModuleTitle
        title={titulo}
        ilustracion={iconoModulo}
        subtitle={esComparendos ? "Comparendos del NIT, con su valor y estado legal." : "Resoluciones del NIT y el comparendo del que nacen."}
      />
      {cabecera && (
        <div
          className="flex flex-wrap items-end justify-between gap-x-6 gap-y-1"
          data-testid="listado-nit-encabezado"
        >
          <div className="min-w-0">
            <p className="text-lg font-semibold leading-tight text-[color:var(--kit-azul-texto)] break-words">
              {cabecera.businessName}
            </p>
            <p className="text-[0.8125rem] text-[color:var(--di-text-tertiary)]">
              {cabecera.documentType} - {cabecera.nit}
            </p>
          </div>
          <p className="text-sm text-[color:var(--di-text-secondary)]">
            Total {esComparendos ? "comparendos" : "resoluciones"}:{" "}
            <span className="font-semibold text-[color:var(--di-text-primary)]">{total}</span>
          </p>
        </div>
      )}
      <nav className={PESTANAS_LISTA_CLS} aria-label="Listados del NIT">
        {pestanas.map((p) => (
          <Link
            key={p.id}
            href={rutaListadoNit(p.id, nitId, tenantId)}
            aria-current={p.id === listado ? "page" : undefined}
            className={pestanaClass(p.id === listado, "relative shrink-0")}
          >
            {p.label}
          </Link>
        ))}
      </nav>
      {status === "loading" ? (
        <CarLoaderModal label={`Cargando ${esComparendos ? "comparendos" : "resoluciones"}…`} />
      ) : (
        <UiStateBoundary
          status={status}
          emptyMessage={`Este NIT no tiene ${esComparendos ? "comparendos" : "resoluciones"}.`}
          errorMessage={error}
          onRetry={reintentar}
        >
          <DataTable<Fila>
            ariaLabel={`${titulo} del NIT`}
            columns={columnas}
            rows={datos?.items ?? []}
            getRowKey={(f) => f.id}
            pagination={{
              page,
              pageSize,
              totalCount: total,
              onPageChange: setPage,
              onPageSizeChange: setPageSize,
            }}
          />
        </UiStateBoundary>
      )}
    </div>
  );
}
