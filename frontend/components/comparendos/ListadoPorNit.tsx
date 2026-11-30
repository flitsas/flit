"use client";

// HU #14759 (Feature #14758, Épica #12553) — listados de comparendos y de resoluciones de un NIT, en Trámites. Se abren
// desde «Más información» de las tarjetas del dashboard (HU #14765). Tabla con el modelo de Trámites y paginación de
// servidor (10/20/30/50). Un usuario de organismo de tránsito no ve datos; una empresa sin el producto, tampoco.
import Link from "next/link";
import { useCallback, useEffect, useMemo, useState } from "react";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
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
import type { ListadoNit } from "@/lib/comparendos/destinos";
import { formatCOP } from "@/lib/format/currency";
import { formatDateOnly } from "@/lib/format/date-only";

const SIN_DATO = "—";
const MSG_SIN_ACCESO = "Tu cuenta no tiene acceso a este listado.";
const MSG_SIN_PRODUCTO = "Comparendos aún no está disponible para tu cuenta.";
const MSG_NO_ENCONTRADO = "No encontramos este NIT. Vuelve al dashboard y elígelo de nuevo.";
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

  const volver = (
    <Link
      href="/"
      className="inline-flex w-fit items-center gap-1 text-sm font-semibold text-flit-primary underline-offset-2 hover:underline focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2"
    >
      Volver al dashboard
    </Link>
  );

  if (esOt || (status === "error" && sinAcceso)) {
    return (
      <div className="flex flex-col gap-4" data-testid="listado-nit-sin-acceso">
        <ModuleTitle title={titulo} />
        <div role="alert" className="rounded-2xl border border-border bg-card p-6 text-sm text-foreground">
          {esOt ? MSG_SIN_ACCESO : error}
        </div>
        {volver}
      </div>
    );
  }

  if (status !== "loading" && datos && !datos.moduleEnabled) {
    return (
      <div className="flex flex-col gap-4" data-testid="listado-nit-sin-producto">
        <ModuleTitle title={titulo} />
        <div role="status" className="rounded-2xl border border-border bg-card p-6 text-sm text-foreground">
          {MSG_SIN_PRODUCTO}
        </div>
        {volver}
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-4" data-testid={`listado-nit-${listado}`}>
      <ModuleTitle title={titulo} />
      {volver}
      {cabecera && (
        <p className="text-sm text-[color:var(--di-text-secondary)]" data-testid="listado-nit-encabezado">
          <span className="font-semibold">{cabecera.businessName}</span> · {cabecera.documentType} - {cabecera.nit}
          {" · "}
          Total {esComparendos ? "comparendos" : "resoluciones"}: <span className="font-semibold">{total}</span>
        </p>
      )}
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
    </div>
  );
}
