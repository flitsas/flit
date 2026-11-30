"use client";

// HU #14759 (Feature #14758, Épica #12553) — listados de comparendos y de resoluciones de un NIT, en Trámites. Se abren
// desde «Más información» de las tarjetas del dashboard (HU #14765), bajo Inicio. Pestañas para pasar de uno a otro del
// mismo NIT. Tabla con el modelo de Trámites y paginación de
// servidor (10/20/30/50). Un usuario de organismo de tránsito no ve datos; una empresa sin el producto, tampoco.
import Link from "next/link";
import { useCallback, useEffect, useMemo, useState } from "react";
import { Icono, IconoModulo } from "@flit/ui/Icono";
import { TarjetaMetrica } from "@flit/ui/TarjetaMetrica";
import { PESTANAS_LISTA_CLS, pestanaClass } from "@flit/ui/Pestanas";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { CarLoaderModal } from "@/components/atom/CarLoader";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { ModuleTitle } from "@/components/atom/modules/ModuleTitle";
import { TablaFiltrosBar } from "@/components/atom/TablaFiltrosBar";
import { usePaginacion } from "@/components/atom/usePaginacion";
import { EstadoChip } from "@/components/comparendos/EstadoChip";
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
import { listMyApps, type MyApp } from "@/lib/api/platform";
import { baseComparendos, rutaInicio, rutaListadoNit, urlDetalleComparendo, type ListadoNit } from "@/lib/comparendos/destinos";
import { formatCOP } from "@/lib/format/currency";
import { formatDateOnly } from "@/lib/format/date-only";
import { condicionesAParams, type ColumnaFiltro } from "@/lib/tablas/filtrar-filas";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";

const SIN_DATO = "—";
const MSG_SIN_ACCESO = "Tu cuenta no tiene acceso a este listado.";
const MSG_SIN_PRODUCTO = "Comparendos aún no está disponible para tu cuenta.";
const MSG_NO_ENCONTRADO = "No encontramos este documento. Vuelve al inicio y elígelo de nuevo.";
const MSG_NO_DISPONIBLE = "Comparendos no está disponible por ahora. Intenta de nuevo en unos minutos.";
const MSG_ERROR = "No se pudo cargar el listado.";

const texto = (v: string | null | undefined) => (v && v.trim() ? v : SIN_DATO);
const fecha = (v: string | null | undefined) => formatDateOnly(v) || SIN_DATO;
const valor = (v: number | null | undefined) => (v == null ? SIN_DATO : formatCOP(v));

/** Texto largo en una línea; el valor completo queda en `title`. */
const truncado = (v: string | null | undefined) => (
  <span className="block max-w-[16rem] truncate" title={v && v.trim() ? v : undefined}>
    {texto(v)}
  </span>
);

const ESPERA_BUSQUEDA_MS = 300;

/** Con acceso a la suite de Comparendos el número abre el detalle en pestaña nueva; sin acceso es texto (HU #14765). */
function columnasComparendos(base: string | null): DataTableColumn<ComparendoNitItem>[] {
  return [
    {
      key: "numero",
      header: "Número",
      render: (c) =>
        base ? (
          <a
            href={urlDetalleComparendo(base, c.id)}
            target="_blank"
            rel="noopener noreferrer"
            aria-label={`Ver el comparendo ${c.number} en Comparendos (pestaña nueva)`}
            className="inline-flex items-center gap-1 font-semibold text-flit-brand hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
          >
            {c.number}
            <span aria-hidden="true">↗</span>
          </a>
        ) : (
          <span className="font-semibold">{c.number}</span>
        ),
    },
    ...COLUMNAS_COMPARENDOS_RESTO,
  ];
}

const COLUMNAS_COMPARENDOS_RESTO: DataTableColumn<ComparendoNitItem>[] = [
  { key: "fecha", header: "Fecha", render: (c) => fecha(c.imposedOn) },
  { key: "placa", header: "Placa", render: (c) => texto(c.plate) },
  {
    key: "infraccion",
    header: "Infracción",
    render: (c) => truncado([c.infractionCode, c.infractionDescription].filter(Boolean).join(" - ")),
  },
  { key: "organismo", header: "Organismo", render: (c) => truncado(c.transitOffice) },
  { key: "estado", header: "Estado legal", render: (c) => <EstadoChip estado={c.legalStatus} /> },
  { key: "valor", header: "Valor", align: "right", render: (c) => valor(c.value) },
];

const COLUMNAS_RESOLUCIONES: DataTableColumn<ResolucionNitItem>[] = [
  { key: "numero", header: "Número", render: (r) => <span className="font-semibold">{r.number}</span> },
  { key: "fecha", header: "Fecha", render: (r) => fecha(r.date) },
  { key: "comparendo", header: "Comparendo de origen", render: (r) => texto(r.sourceComparendoNumber) },
  { key: "secretaria", header: "Secretaría", render: (r) => truncado(r.secretaria) },
  { key: "estado", header: "Estado", render: (r) => <EstadoChip estado={r.sourceStatus} /> },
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
  const [opciones, setOpciones] = useState<{ statuses: string[]; offices: string[] }>({ statuses: [], offices: [] });

  const columnasFiltro = useMemo<ColumnaFiltro[]>(
    () => [
      { id: "fecha", label: "Fecha", tipo: "fecha", paramDesde: "from", paramHasta: "to" },
      {
        id: "status",
        label: esComparendos ? "Estado legal" : "Estado",
        tipo: "seleccion",
        opciones: opciones.statuses.map((v) => ({ value: v, label: v })),
      },
      {
        id: "office",
        label: esComparendos ? "Organismo" : "Secretaría",
        tipo: "seleccion",
        opciones: opciones.offices.map((v) => ({ value: v, label: v })),
      },
    ],
    [esComparendos, opciones],
  );
  const filtros = useTablaFiltros({ columnas: columnasFiltro, periodoColumnaId: "fecha", onCambio: () => setPage(1) });
  const { condicionesTotales, busqueda } = filtros;
  const paramsFiltro = useMemo(() => {
    const base: Record<string, string | string[]> = condicionesAParams(condicionesTotales, columnasFiltro, busqueda, {
      busquedaParam: "q",
    });
    // Estado y organismo viajan como parámetros repetidos: unirlos con coma partiría «SECRETARIA …, D.C.».
    delete base.status;
    delete base.office;
    for (const c of condicionesTotales) {
      if (c.tipo === "seleccion" && (c.columnaId === "status" || c.columnaId === "office") && c.valores.length > 0) {
        base[c.columnaId] = [...c.valores];
      }
    }
    return base;
  }, [condicionesTotales, columnasFiltro, busqueda]);
  const chips = useMemo(() => {
    const lista: { id: string; etiqueta: string; texto: string }[] = [];
    if (busqueda.trim()) lista.push({ id: "q", etiqueta: "Búsqueda", texto: `Búsqueda: «${busqueda.trim()}»` });
    for (const c of condicionesTotales) {
      const col = columnasFiltro.find((x) => x.id === c.columnaId);
      if (!col) continue;
      let detalle = "";
      if (c.tipo === "seleccion") detalle = c.valores.join(", ");
      else if (c.tipo === "fecha") detalle = c.desde && c.hasta ? `${c.desde} a ${c.hasta}` : c.desde ? `desde ${c.desde}` : `hasta ${c.hasta}`;
      else detalle = c.texto;
      lista.push({ id: c.columnaId, etiqueta: col.label, texto: `${col.label}: ${detalle}` });
    }
    return lista;
  }, [busqueda, condicionesTotales, columnasFiltro]);
  // El texto se espera un instante para no pedir en cada tecla; lo demás se aplica al momento.
  const paramsClave = JSON.stringify(paramsFiltro);
  const [claveAplicada, setClaveAplicada] = useState(paramsClave);
  useEffect(() => {
    const t = setTimeout(() => setClaveAplicada(paramsClave), ESPERA_BUSQUEDA_MS);
    return () => clearTimeout(t);
  }, [paramsClave]);
  const params = useMemo(() => JSON.parse(claveAplicada) as Record<string, string | string[]>, [claveAplicada]);

  // me/apps una sola vez (HU #14765): con Comparendos habilitado el número abre su detalle; si falla, texto.
  const [apps, setApps] = useState<MyApp[] | null>(null);
  useEffect(() => {
    if (esOt) return;
    let vigente = true;
    listMyApps()
      .then((lista) => vigente && setApps(lista))
      .catch(() => vigente && setApps(null));
    return () => {
      vigente = false;
    };
  }, [esOt]);
  const baseApp = baseComparendos(apps);

  const reintentar = useCallback(() => setReloadKey((k) => k + 1), []);

  useEffect(() => {
    if (esOt) return;
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga async: el resto de setState ocurre tras el await
    setStatus("loading");
    const pedir = esComparendos ? fetchComparendosDeNit : fetchResolucionesDeNit;
    (pedir(nitId, { tenantId, page, pageSize, ...params }, controller.signal) as Promise<ComparendosNitListado<Fila>>)
      .then((res) => {
        if (controller.signal.aborted) return;
        setDatos(res);
        if (res.filterOptions) setOpciones(res.filterOptions);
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
  }, [esOt, esComparendos, nitId, tenantId, page, pageSize, params, reloadKey]);

  const cabecera: ComparendosNitCabecera | null | undefined = datos?.nit;
  const total = datos?.total ?? 0;
  const valorTotal = typeof datos?.totalValue === "number" ? datos.totalValue : null;
  const columnas = (esComparendos ? columnasComparendos(baseApp) : COLUMNAS_RESOLUCIONES) as DataTableColumn<Fila>[];
  const titular = cabecera?.businessName?.trim() || (cabecera ? `${cabecera.documentType} ${cabecera.nit}` : "");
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
        subtitle={esComparendos ? "Comparendos del documento, con su valor y estado legal." : "Resoluciones del documento y el comparendo del que nacen."}
      />
      {cabecera && (
        <section
          className="grid gap-4 lg:grid-cols-[minmax(0,1fr)_minmax(0,1.4fr)]"
          aria-labelledby="listado-nit-titular"
          data-testid="listado-nit-encabezado"
        >
          <div className="flex min-w-0 items-center gap-4 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4">
            <IconoModulo clave="empresas" disco size={48} className="shrink-0" />
            <div className="min-w-0">
              <h2
                id="listado-nit-titular"
                className="break-words text-lg font-semibold leading-tight text-[color:var(--di-text-primary)]"
              >
                {titular}
              </h2>
              <span
                className="mt-1.5 inline-flex items-center rounded-full border border-[color:var(--di-border)] bg-[var(--di-accent-soft)] px-2.5 py-0.5 text-xs font-semibold text-[color:var(--kit-azul-texto)]"
                data-testid="listado-nit-documento"
              >
                {cabecera.documentType} {cabecera.nit}
              </span>
            </div>
          </div>
          <div
            className={`grid gap-4 ${valorTotal != null ? "sm:grid-cols-2" : ""}`}
            data-testid="listado-nit-kpis"
          >
            {valorTotal != null && (
              <TarjetaMetrica
                className="h-full content-center"
                icono={iconoModulo}
                etiqueta="Valor total"
                cifra={formatCOP(valorTotal)}
                pie={filtros.hayFiltros ? "con filtros" : undefined}
                aria-label={`Valor total: ${formatCOP(valorTotal)}${filtros.hayFiltros ? ", con filtros" : ""}`}
                data-testid="listado-nit-valor-total"
              />
            )}
            <TarjetaMetrica
              className="h-full content-center"
              icono={iconoModulo}
              etiqueta={titulo}
              cifra={total}
              pie={filtros.hayFiltros ? "con filtros" : undefined}
              aria-label={`Total de ${esComparendos ? "comparendos" : "resoluciones"}: ${total}${filtros.hayFiltros ? ", con filtros" : ""}`}
              data-testid="listado-nit-total"
            />
          </div>
        </section>
      )}
      <nav className={PESTANAS_LISTA_CLS} aria-label="Listados del documento">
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
      <TablaFiltrosBar
        filtros={filtros}
        buscador={{
          placeholder: esComparendos ? "Número o placa" : "Número o comparendo de origen",
        }}
      />
      {chips.length > 0 && (
        <ul className="flex flex-wrap items-center gap-1.5" aria-label="Filtros activos" data-testid="listado-nit-chips">
          {chips.map((c) => (
            <li
              key={c.id}
              className="inline-flex items-center gap-1 rounded-full border border-flit-brand/40 bg-flit-brand/10 py-1 pl-3 pr-1 text-xs font-semibold text-flit-brand-ink"
            >
              <span className="max-w-[16rem] truncate" title={c.texto}>
                {c.texto}
              </span>
              <button
                type="button"
                onClick={() => (c.id === "q" ? filtros.setBusqueda("") : filtros.quitarColumna(c.id))}
                aria-label={`Quitar filtro ${c.etiqueta}`}
                className="min-h-6 rounded-full px-1.5 text-sm leading-none opacity-60 hover:opacity-100 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
              >
                ×
              </button>
            </li>
          ))}
          <li>
            <button
              type="button"
              onClick={filtros.limpiar}
              className="min-h-9 rounded-xl px-2 text-xs font-semibold text-flit-brand hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
            >
              Limpiar
            </button>
          </li>
        </ul>
      )}
      {status === "loading" ? (
        <CarLoaderModal label={`Cargando ${esComparendos ? "comparendos" : "resoluciones"}…`} />
      ) : (
        <UiStateBoundary
          status={status}
          emptyMessage={
            filtros.hayFiltros
              ? "Ningún registro coincide con los filtros."
              : `Este documento no tiene ${esComparendos ? "comparendos" : "resoluciones"}.`
          }
          errorMessage={error}
          onRetry={reintentar}
        >
          <DataTable<Fila>
            ariaLabel={`${titulo} del documento`}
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
