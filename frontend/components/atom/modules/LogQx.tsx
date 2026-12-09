"use client";

import { etiquetaKit } from "@flit/ui/StatusBadge";
import { CHIP_FILTRO_CLS, CHIPS_FILTRO_FILA_CLS } from "@flit/ui/ChipsFiltro";
import { useCallback, useEffect, useMemo, useRef, useState, type ComponentType } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { decodeJwtPayload, isSuperAdmin } from "@/lib/auth/jwt";
import { getToken } from "@/lib/api/client";
import { Icono } from "@flit/ui/Icono";
import { iconoComo, type IconoComoProps } from "@flit/ui/iconoComo";
import { ModuleTitle } from "./ModuleTitle";
import { StatusBadge } from "@/components/atom/StatusBadge";
import { Pagination } from "@/components/atom/Pagination";
import { CarLoaderModal } from "@/components/atom/CarLoader";
import { usePaginacion } from "@/components/atom/usePaginacion";
import {
  TABLA_HEADER_BG,
  TABLA_HEADER_CELL_CLS,
  TABLA_HEADER_FG,
  TABLA_MOVIL_CELL_CLS,
  TABLA_MOVIL_CELL_TITULO_CLS,
  TABLA_MOVIL_FILA_ANCHA_CLS,
  TABLA_MOVIL_ROW_CLS,
  TABLA_MOVIL_TABLE_CLS,
  TABLA_MOVIL_TBODY_CLS,
  TABLA_MOVIL_THEAD_CLS,
  TABLA_ROW_HOVER_CLS,
  TABLA_TARJETA_CLS,
} from "@/components/atom/table-styles";
import { UiStateBoundary } from "@/components/admin/UiStateBoundary";
import { WIZARD_CTA_GRADIENT } from "@/components/operacion/wizard-field-styles";
import {
  fetchLogQxBandeja,
  fetchLogQxTipos,
  type LogQxBandejaEntry,
  type LogQxBandejaEstado,
  type LogQxBandejaParams,
  type LogQxTipoOpcion,
} from "@/lib/api/admin-log-qx";
import {
  TipoTramiteSelect,
  agruparPorFamilia,
} from "@/components/consultas/tipo-tramite";
import type { ProcedureFamily } from "@/lib/api/types/procedure-parametrization";
import {
  ESTADOS_BANDEJA,
  ESTADO_BANDEJA,
  esperaEsAlta,
  formatEspera,
  formatFecha,
  Secretaria,
  secretaria,
} from "@/lib/logqx/labels";
import { buttonClass } from "@flit/ui/Button";
import { TRAMITES_INPUT_CLS } from "@/components/operacion/tramites-control-styles";
import { avisoComo, IconoAviso } from "@flit/ui/IconoAviso";

/**
 * Módulo "LOG QX" — bandeja (HU #11788, Feature #11784). Reemplaza la pantalla que exigía una
 * búsqueda exacta por uno de tres ejes excluyentes para mostrar cualquier dato.
 *
 * Tres cambios de fondo respecto de la anterior:
 *  1. CARGA CON DATOS. No hay que buscar nada: entra y ve el periodo por defecto.
 *  2. UNA FILA POR TRÁMITE, no por radicación (ADR-0051, D1). Un trámite con tres intentos aparece
 *     una vez, con su contador de intentos.
 *  3. INCLUYE LOS "SIN RADICAR": trámites elegibles que nunca se encolaron. Es el caso más caro
 *     para soporte y hasta ahora era invisible, porque sin radicación no había fila que listar.
 *
 * El detalle vive en pantalla propia (`/log-qx/{submissionId}`); aquí solo el vistazo expandible,
 * que resuelve el caso frecuente sin navegar ni perder los filtros.
 */


/** Filtros que viajan en el estado y en el query string, para restituirlos al volver. */
interface Filtros {
  desde: string;
  hasta: string;
  placa: string;
  referencia: string;
  documento: string;
  estado: LogQxBandejaEstado | "";
  /** Id del tipo de trámite concreto. Vacío si se pidió la familia entera o nada. */
  procedureTypeId: string;
  /** Familia (MATRICULAS | TRASPASO | OTROS) cuando se pidió la familia entera. */
  familia: string;
  /**
   * Acotado a un trámite concreto. No tiene campo en el formulario: llega por el deep-link
   * `?m=log-qx&instanceId=…` desde el detalle del trámite (HU #10796). Se muestra como un chip
   * retirable para que quede claro POR QUÉ la lista está acotada.
   */
  instanceId: string;
}

const FILTROS_VACIOS: Filtros = {
  desde: "",
  hasta: "",
  placa: "",
  referencia: "",
  documento: "",
  estado: "",
  procedureTypeId: "",
  familia: "",
  instanceId: "",
};

/**
 * Restituye los filtros que viajan en el query string al volver de la trazabilidad. Devuelve null
 * si la URL no trae ninguno, para que la bandeja caiga en su ventana por defecto.
 */
function leerFiltrosDeLaUrl(): Filtros | null {
  if (typeof window === "undefined") return null;
  const qs = new URLSearchParams(window.location.search);

  const estadoUrl = qs.get("estado") ?? "";
  const filtros: Filtros = {
    desde: qs.get("desde") ?? "",
    hasta: qs.get("hasta") ?? "",
    placa: qs.get("placa") ?? "",
    referencia: qs.get("referencia") ?? "",
    documento: qs.get("documento") ?? "",
    // Un estado desconocido se descarta en vez de mandarse al backend, que respondería vacío.
    estado: ESTADOS_BANDEJA.includes(estadoUrl as LogQxBandejaEstado)
      ? (estadoUrl as LogQxBandejaEstado)
      : "",
    procedureTypeId: qs.get("procedureTypeId") ?? "",
    familia: qs.get("familia") ?? "",
    instanceId: qs.get("instanceId") ?? "",
  };

  return Object.values(filtros).some(Boolean) ? filtros : null;
}

function hoyMenos(dias: number): string {
  const d = new Date();
  d.setDate(d.getDate() - dias);
  return d.toISOString().slice(0, 10);
}

export function LogQx({ initialInstanceId }: { initialInstanceId?: string } = {}) {
  const router = useRouter();

  // Con deep-link se abre SIN rango de fechas: quien llega desde un trámite quiere ver ese trámite,
  // y la ventana por defecto podría dejarlo fuera si es antiguo.
  const [filtros, setFiltros] = useState<Filtros>(() => {
    if (initialInstanceId) return { ...FILTROS_VACIOS, instanceId: initialInstanceId };

    // Al volver de la trazabilidad, los filtros llegan en el query string (los arrastra el enlace
    // «Volver a LOG QX»). Sin esto solo se leía `instanceId` y la bandeja se rearmaba con el rango
    // por defecto: el enlace prometía «filtros conservados» y no conservaba ninguno.
    const guardados = leerFiltrosDeLaUrl();
    if (guardados) return guardados;

    return {
      ...FILTROS_VACIOS,
      desde: hoyMenos(30),
      hasta: new Date().toISOString().slice(0, 10),
    };
  });
  const [aplicados, setAplicados] = useState<Filtros>(filtros);

  // ¿SuperAdmin? Decide si al abrir un trámite se manda el tenant de la fila (?t=). El LOG QX
  // lista trámites de CUALQUIER empresa, así que sin ese parámetro el detalle acaba pidiendo un
  // `X-Tenant-Id` que no tiene. Se resuelve del JWT tras montar, igual que en el listado.
  const [esAdmin, setEsAdmin] = useState(false);
  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setEsAdmin(isSuperAdmin(decodeJwtPayload(getToken())));
  }, []);

  const [entries, setEntries] = useState<LogQxBandejaEntry[] | null>(null);
  const [contadores, setContadores] = useState<Record<string, number>>({});
  const [total, setTotal] = useState(0);
  // Bug #13055 — paginación de servidor estándar, con «Filas por página».
  const { page, pageSize, setPage, setPageSize } = usePaginacion("modulos.LogQx");
  const [error, setError] = useState<string | null>(null);
  const [fetching, setFetching] = useState(false);
  const [abierta, setAbierta] = useState<string | null>(null);

  // Guard anti-race: solo se aplica el resultado de la petición más reciente.
  const reqIdRef = useRef(0);

  const load = useCallback(async (f: Filtros, targetPage: number, tamano: number) => {
    const reqId = ++reqIdRef.current;
    setFetching(true);
    try {
      const params: LogQxBandejaParams = {
        desde: f.desde ? new Date(`${f.desde}T00:00:00`).toISOString() : undefined,
        hasta: f.hasta ? new Date(`${f.hasta}T23:59:59`).toISOString() : undefined,
        placa: f.placa || undefined,
        referencia: f.referencia || undefined,
        documento: f.documento || undefined,
        estado: f.estado || undefined,
        procedureTypeId: f.procedureTypeId || undefined,
        familia: f.familia || undefined,
        instanceId: f.instanceId || undefined,
        page: targetPage,
        pageSize: tamano,
      };
      const res = await fetchLogQxBandeja(params);
      if (reqId !== reqIdRef.current) return;
      setEntries(res.data);
      setTotal(res.totalCount);
      setContadores(Object.fromEntries(res.contadores.map((c) => [c.estado, c.total])));
      setError(null);
    } catch (err) {
      if (reqId !== reqIdRef.current) return;
      setEntries(null);
      setError(err instanceof Error ? err.message : "No se pudo cargar el LOG QX.");
    } finally {
      if (reqId === reqIdRef.current) setFetching(false);
    }
  }, []);

  // Carga inicial y refetch. Sincroniza con el backend (fuente externa); no deriva estado ya
  // disponible en render. Mismo patrón que Auditoria.
  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect
    void load(aplicados, page, pageSize);
  }, [aplicados, page, pageSize, load]);

  const aplicar = useCallback(
    (f: Filtros) => {
      setPage(1);
      setAbierta(null);
      setAplicados(f);
    },
    [setPage],
  );

  const handleSubmit = useCallback(
    (e: React.FormEvent) => {
      e.preventDefault();
      aplicar(filtros);
    },
    [aplicar, filtros],
  );

  const limpiar = useCallback(() => {
    const base = { ...FILTROS_VACIOS, desde: hoyMenos(30), hasta: new Date().toISOString().slice(0, 10) };
    setFiltros(base);
    aplicar(base);
  }, [aplicar]);

  /** El contador actúa como filtro rápido; volver a pulsarlo lo retira. */
  const alternarEstado = useCallback(
    (estado: LogQxBandejaEstado) => {
      const siguiente: Filtros = {
        ...filtros,
        estado: aplicados.estado === estado ? "" : estado,
      };
      setFiltros(siguiente);
      aplicar(siguiente);
    },
    [aplicar, aplicados.estado, filtros],
  );

  const abrirTrazabilidad = useCallback(
    (entry: LogQxBandejaEntry) => {
      if (!entry.submissionId) return;
      const qs = new URLSearchParams();
      Object.entries(aplicados).forEach(([k, v]) => {
        if (v) qs.set(k, String(v));
      });
      if (page > 1) qs.set("page", String(page));
      // Los filtros viajan en la URL para poder restituirlos al volver de la trazabilidad.
      router.push(`/log-qx/${entry.submissionId}?${qs.toString()}`);
    },
    [aplicados, page, router],
  );

  const status: "loading" | "error" | "empty" | "ready" =
    fetching && entries === null
      ? "loading"
      : error !== null && entries === null
        ? "error"
        : entries !== null && entries.length === 0
          ? "empty"
          : "ready";

  // Catálogo del desplegable. Se pide una vez: no depende de los filtros ni del tenant. Si falla se
  // queda vacío y el campo no se ofrece — se pierde un filtro, no la pantalla.
  const [tipos, setTipos] = useState<LogQxTipoOpcion[]>([]);
  useEffect(() => {
    const controller = new AbortController();
    fetchLogQxTipos(controller.signal)
      .then((res) => {
        if (!controller.signal.aborted) setTipos(res);
      })
      .catch(() => {
        /* silencioso: el filtro de tipo simplemente no se ofrece */
      });
    return () => controller.abort();
  }, []);

  const grupos = useMemo(
    () => agruparPorFamilia(tipos.map((t) => ({ id: t.id, name: t.nombre, family: t.familia }))),
    [tipos],
  );

  const hayFiltros = useMemo(
    () =>
      Boolean(
        aplicados.placa || aplicados.referencia || aplicados.documento
          || aplicados.estado || aplicados.procedureTypeId || aplicados.familia
          || aplicados.instanceId,
      ),
    [aplicados],
  );

  const quitarTramite = useCallback(() => {
    const siguiente: Filtros = {
      ...filtros,
      instanceId: "",
      desde: filtros.desde || hoyMenos(30),
      hasta: filtros.hasta || new Date().toISOString().slice(0, 10),
    };
    setFiltros(siguiente);
    aplicar(siguiente);
  }, [aplicar, filtros]);

  return (
    <div className="app-bg px-4 lg:px-6 pt-6 pb-10 flex flex-col gap-4 text-flit-primary">
      <ModuleTitle
        title="LOG QX"
        subtitle="Trámites con integración Quipux. Filtra por fecha, placa, documento o estado, y abre la trazabilidad completa del que necesites."
      />

      {aplicados.instanceId && (
        <div className="flex shrink-0 flex-wrap items-center gap-2 rounded-xl border border-flit-brand/30 bg-flit-brand/[0.07] px-3 py-2 text-xs">
          <span>
            Mostrando solo el trámite{" "}
            <span className="font-mono">{aplicados.instanceId}</span>
          </span>
          <button
            type="button"
            onClick={quitarTramite}
            className="inline-flex items-center gap-1 rounded-full border border-flit-brand/40 px-2 py-0.5 font-medium text-flit-brand hover:bg-flit-brand/10"
          >
            <Icono nombre="cerrar" className="h-3 w-3" /> Ver todos
          </button>
        </div>
      )}

      {/* HU #14476 — chips de conteo del prototipo «Diseño Inteligente» («12 Recibidos»), solo con clases: el icono y la
          barrita quedan ocultos y el conteo pasa delante. Antes: tira de contadores por estado, con la misma presentación que los KPIs de Trámites
          (`EstadoFunnel`): una tarjeta única dividida en columnas, con icono en pastilla del tono
          del estado, etiqueta y conteo. Antes eran siete cajas grises indistinguibles entre sí. */}
      <div
        role="group"
        aria-label="Contadores por estado"
        className={`${CHIPS_FILTRO_FILA_CLS} shrink-0`}
      >
        {ESTADOS_BANDEJA.map((estado) => {
          const meta = ESTADO_BANDEJA[estado];
          const Icon = ESTADO_ICON[estado];
          const activo = aplicados.estado === estado;
          const total = contadores[estado] ?? 0;
          return (
            <button
              key={estado}
              type="button"
              aria-label={`${meta.label}: ${total} trámite${total === 1 ? "" : "s"}`}
              aria-pressed={activo}
              onClick={() => alternarEstado(estado)}
              className={`${CHIP_FILTRO_CLS} group`}
            >
              {/* El icono es elemento gráfico (umbral 3:1): lleva el tono PURO del estado. */}
              <span
                className="hidden"
                style={{ background: meta.style.bg }}
              >
                <Icon className="h-4 w-4" style={{ color: meta.style.accent }} aria-hidden="true" />
              </span>
              <span className="order-2 max-w-full truncate text-[0.8125rem]">
                {meta.label}
              </span>
              <span
                className="order-1 text-base font-bold leading-none tabular-nums text-[color:var(--di-text-primary)] group-aria-pressed:text-[color:var(--di-action)]"
                aria-hidden="true"
              >
                {total}
              </span>
              {/* El filtro activo no depende solo del fondo. */}
              <span
                className="hidden"
                style={{ background: activo ? meta.style.color : "transparent" }}
                aria-hidden="true"
              />
            </button>
          );
        })}
      </div>

      <form
        onSubmit={handleSubmit}
        className="flex flex-wrap items-end gap-2 shrink-0 rounded-2xl border border-border bg-card p-3"
        role="search"
        aria-label="Filtros del LOG QX"
      >
        <Campo label="Desde" htmlFor="lq-desde">
          <input
            id="lq-desde"
            type="date"
            value={filtros.desde}
            onChange={(e) => setFiltros({ ...filtros, desde: e.target.value })}
            className={inputCls}
          />
        </Campo>
        <Campo label="Hasta" htmlFor="lq-hasta">
          <input
            id="lq-hasta"
            type="date"
            value={filtros.hasta}
            onChange={(e) => setFiltros({ ...filtros, hasta: e.target.value })}
            className={inputCls}
          />
        </Campo>
        <Campo label="Placa" htmlFor="lq-placa">
          <input
            id="lq-placa"
            type="text"
            placeholder="ABC123"
            value={filtros.placa}
            onChange={(e) => setFiltros({ ...filtros, placa: e.target.value })}
            className={`${inputCls} w-[110px]`}
          />
        </Campo>
        <Campo label="Trámite" htmlFor="lq-ref">
          <input
            id="lq-ref"
            type="text"
            placeholder="FT1-0000012"
            value={filtros.referencia}
            onChange={(e) => setFiltros({ ...filtros, referencia: e.target.value })}
            className={`${inputCls} w-[150px]`}
          />
        </Campo>
        {grupos.length > 0 && (
          <Campo label="Tipo de trámite" htmlFor="lq-tipo">
            {/*
              La bandeja no tenía filtro por tipo pese a que el endpoint ya lo aceptaba. Las opciones
              NO salen del catálogo completo: solo los tipos con homologación Quipux, que son los
              únicos que pueden aparecer aquí. Con los 21 habría 17 opciones que devuelven cero.
            */}
            <TipoTramiteSelect
              id="lq-tipo"
              grupos={grupos}
              value={{
                tipoId: filtros.procedureTypeId || undefined,
                familia: (filtros.familia || undefined) as ProcedureFamily | undefined,
              }}
              onChange={(sel) =>
                setFiltros({
                  ...filtros,
                  procedureTypeId: sel.tipoId ?? "",
                  familia: sel.familia ?? "",
                })
              }
              className={`${inputCls} w-[190px]`}
            />
          </Campo>
        )}
        <Campo label="Documento QX" htmlFor="lq-doc">
          <input
            id="lq-doc"
            type="text"
            placeholder="placa o VIN"
            value={filtros.documento}
            onChange={(e) => setFiltros({ ...filtros, documento: e.target.value })}
            className={`${inputCls} w-[150px]`}
          />
        </Campo>
        <span className="flex-1" />
        {(hayFiltros || fetching) && (
          <button type="button" onClick={limpiar} className={ghostCls}>
            <Icono nombre="cerrar" className="h-3.5 w-3.5" /> Limpiar
          </button>
        )}
        <button
          type="submit"
          disabled={fetching}
          className={buttonClass({ variant: "primary", size: "sm" })}
        >
          <Icono nombre="buscar" className="h-3.5 w-3.5" /> Aplicar
        </button>
      </form>

      {/* Bug #13055 — carga con el loader del carrito (antes, esqueleto). */}
      {status === "loading" && <CarLoaderModal label="Cargando LOG QX…" />}
      <UiStateBoundary
        status={status === "loading" ? "ready" : status}
        errorMessage={error ?? "No se pudo cargar el LOG QX."}
        onRetry={() => void load(aplicados, page, pageSize)}
        emptyMessage="Ningún trámite con integración Quipux coincide con los filtros. Amplía el rango de fechas o quita algún filtro."
      >
        {entries && entries.length > 0 && (
          <div className={TABLA_TARJETA_CLS}>
            {/* Tabla en el patrón del resto de la consola (companies / trámites): cabecera en
                pastilla #DFE5ED y cada fila como tarjeta blanca separada, no una rejilla de
                bordes. */}
            <div className="overflow-x-auto">
              <table className={`w-full min-w-[1040px] text-xs ${TABLA_MOVIL_TABLE_CLS}`} style={{ borderCollapse: "separate", borderSpacing: "0 8px" }}>
                <thead className={TABLA_MOVIL_THEAD_CLS}>
                  <tr>
                    <th
                      scope="col"
                      className={`${TABLA_HEADER_CELL_CLS} rounded-l-xl`}
                      style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG, width: 34 }}
                    >
                      <span className="sr-only">Detalle</span>
                    </th>
                    {COLUMNAS.map((c) => (
                      <th
                        key={c}
                        scope="col"
                        className={TABLA_HEADER_CELL_CLS}
                        style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                      >
                        {c}
                      </th>
                    ))}
                    <th
                      scope="col"
                      className={`${TABLA_HEADER_CELL_CLS} rounded-r-xl`}
                      style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                    >
                      Antigüedad
                    </th>
                  </tr>
                </thead>
                <tbody className={TABLA_MOVIL_TBODY_CLS}>
                  {entries.map((entry) => (
                    <FilaTramite
                      key={entry.procedureInstanceId}
                      entry={entry}
                      abierta={abierta === entry.procedureInstanceId}
                      onToggle={() =>
                        setAbierta(
                          abierta === entry.procedureInstanceId ? null : entry.procedureInstanceId,
                        )
                      }
                      onAbrir={() => abrirTrazabilidad(entry)}
                      esAdmin={esAdmin}
                    />
                  ))}
                </tbody>
              </table>
            </div>
            <Pagination
              page={page}
              pageSize={pageSize}
              totalCount={total}
              ariaLabel="Paginación del LOG QX"
              noun="trámites"
              onPageChange={(p) => {
                setAbierta(null);
                setPage(Math.max(1, p));
              }}
              onPageSizeChange={(n) => {
                setAbierta(null);
                setPageSize(n);
              }}
            />
          </div>
        )}
      </UiStateBoundary>
    </div>
  );
}

// HU #14484 — el `.control` del prototipo y los botones `.btn sm`, los mismos de la barra de Trámites.
const inputCls = TRAMITES_INPUT_CLS;

const ghostCls = buttonClass({ variant: "secondary", size: "sm" });

/** Cabeceras entre el chevron y «Antigüedad»; el orden lo fijó el PO. */
const COLUMNAS = [
  "Trámite",
  "Placa",
  "Tipo",
  "Estado",
  "Empresa",
  "Secretaría",
  "Documento QX",
  "Última actividad",
] as const;

/** Icono por estado, en la línea de `ESTADO_ICON` de la tira de KPIs de trámites. */
const ESTADO_ICON: Record<LogQxBandejaEstado, ComponentType<IconoComoProps>> = {
  sin_radicar: iconoComo("espera"),
  pendiente: avisoComo("pendiente"),
  radicado: iconoComo("check"),
  en_tramite: iconoComo("reintento"),
  aprobado: avisoComo("ok"),
  rechazado: avisoComo("error"),
  fallido: avisoComo("error"),
};

const tdCls = "border-y px-4 py-3 align-middle";

function Campo({
  label,
  htmlFor,
  children,
}: {
  label: string;
  htmlFor: string;
  children: React.ReactNode;
}) {
  return (
    <label htmlFor={htmlFor} className="flex flex-col gap-1 text-[10px]">
      <span className="font-semibold uppercase tracking-wider opacity-55">{label}</span>
      {children}
    </label>
  );
}

/** Fila del trámite + su vistazo expandible. */
function FilaTramite({
  entry,
  abierta,
  onToggle,
  onAbrir,
  esAdmin,
}: {
  entry: LogQxBandejaEntry;
  abierta: boolean;
  onToggle: () => void;
  onAbrir: () => void;
  esAdmin: boolean;
}) {
  const meta = ESTADO_BANDEJA[entry.estado] ?? { label: entry.estado, tone: "neutral" as const };
  const espera = formatEspera(entry.horasEsperando);
  const alta = esperaEsAlta(entry.horasEsperando);

  return (
    <>
      <tr
        className={`cursor-pointer bg-card ${TABLA_ROW_HOVER_CLS} ${TABLA_MOVIL_ROW_CLS} ${
          abierta ? "shadow-none" : ""
        }`}
        onClick={onToggle}
        tabIndex={0}
        role="button"
        aria-expanded={abierta}
        onKeyDown={(e) => {
          if (e.key === "Enter" || e.key === " ") {
            e.preventDefault();
            onToggle();
          }
        }}
      >
        <td className={`${tdCls} rounded-l-xl border-l px-3 max-lg:hidden`}>
          <Icono nombre="derecha" className={`h-3.5 w-3.5 opacity-50 transition-transform ${abierta ? "rotate-90" : ""}`} />
        </td>
        <td data-label="Trámite" className={`${tdCls} ${TABLA_MOVIL_CELL_CLS} ${TABLA_MOVIL_CELL_TITULO_CLS}`}>
          <span className="font-mono font-semibold text-flit-brand">{entry.referenceNumber}</span>
          {entry.intentos > 1 && (
            <span {...etiquetaKit("danger", { className: "ml-1.5 font-mono" })}>
              {entry.intentos} intentos
            </span>
          )}
        </td>
        <td data-label="Placa" className={`${tdCls} ${TABLA_MOVIL_CELL_CLS}`}>
          {entry.plate ? (
            <span className="rounded border border-border bg-secondary px-1.5 py-0.5 font-mono font-bold tracking-wide dark:bg-secondary">
              {entry.plate}
            </span>
          ) : (
            <span className="opacity-40">sin placa</span>
          )}
        </td>
        <td data-label="Tipo" className={`${tdCls} ${TABLA_MOVIL_CELL_CLS}`}>{entry.procedureTypeName}</td>
        <td data-label="Estado" className={`${tdCls} ${TABLA_MOVIL_CELL_CLS}`}>
          {/* Mismo chip que el listado de trámites: la paleta por estado, no los cinco tonos
              semánticos, que dejaban tres de estos siete estados con el mismo color. */}
          <StatusBadge
            label={meta.label}
            bg={meta.style.bg}
            color={meta.style.color}
            border={meta.style.border}
          />
        </td>
        <td data-label="Empresa" className={`${tdCls} opacity-75 ${TABLA_MOVIL_CELL_CLS}`}>{entry.clientTenantName}</td>
        <td data-label="Secretaría" className={`${tdCls} opacity-75 ${TABLA_MOVIL_CELL_CLS}`}>{entry.transitOfficeName}</td>
        <td data-label="Documento QX" className={`${tdCls} ${TABLA_MOVIL_CELL_CLS}`}>
          {entry.documentoQx ? (
            <span className="font-mono opacity-80" title={entry.documentoQx}>
              {entry.documentoQx.length > 26
                ? `…${entry.documentoQx.slice(-24)}`
                : entry.documentoQx}
            </span>
          ) : (
            <span className="opacity-40">—</span>
          )}
        </td>
        <td data-label="Última actividad" className={`${tdCls} whitespace-nowrap opacity-75 ${TABLA_MOVIL_CELL_CLS}`}>
          {entry.ultimaActividad ? formatFecha(entry.ultimaActividad) : "—"}
        </td>
        <td data-label="Antigüedad" className={`${tdCls} rounded-r-xl border-r ${TABLA_MOVIL_CELL_CLS}`}>
          {espera ? (
            <span
              className={`whitespace-nowrap font-mono tabular-nums ${alta ? "font-bold text-destructive" : ""}`}
            >
              {espera}
              {alta ? <IconoAviso tipo="alerta" className="ml-1 inline-block h-3.5 w-3.5 align-text-bottom" /> : null}
            </span>
          ) : (
            <span className="opacity-40">—</span>
          )}
        </td>
      </tr>
      {abierta && (
        <tr className={TABLA_MOVIL_FILA_ANCHA_CLS}>
          {/* El detalle es su propia tarjeta, coherente con las filas-tarjeta de la tabla. */}
          <td colSpan={10} className={`rounded-xl border bg-secondary p-0 ${TABLA_MOVIL_FILA_ANCHA_CLS}`}>
            <Vistazo entry={entry} onAbrir={onAbrir} esAdmin={esAdmin} />
          </td>
        </tr>
      )}
    </>
  );
}

/**
 * El vistazo: qué pasó, en una frase, más los pasos alcanzados. Deliberadamente SIN payloads —
 * quien necesita el detalle técnico abre la trazabilidad.
 */
function Vistazo({
  entry,
  onAbrir,
  esAdmin,
}: {
  entry: LogQxBandejaEntry;
  onAbrir: () => void;
  esAdmin: boolean;
}) {
  return (
    <div className="flex flex-wrap items-start gap-5 px-8 py-4">
      <div className="min-w-[min(380px,100%)] flex-1">
        <p className="max-w-[70ch] text-[13px] leading-relaxed">{resumen(entry)}</p>
        <div className="mt-3 flex flex-wrap gap-1.5">
          {pasos(entry).map((p) => (
            <span
              key={p.label}
              {...etiquetaKit({ c: p.color, ct: "var(--di-text-primary)" })}
            >
              <p.Icon className="h-3.5 w-3.5" style={{ color: p.color }} aria-hidden="true" />
              {p.label}
            </span>
          ))}
        </div>
        {entry.rejectionReason && (
          <p className="mt-3 rounded-lg border-l-2 border-destructive bg-[var(--badge-danger-bg)] px-3 py-2 text-xs text-destructive">
            Motivo del rechazo: {entry.rejectionReason}
          </p>
        )}
      </div>
      <div className="flex flex-col gap-2">
        {entry.submissionId ? (
          <button
            type="button"
            onClick={onAbrir}
            className="whitespace-nowrap rounded-lg px-4 py-2 text-xs font-semibold text-white transition hover:opacity-95 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2"
            style={{ background: WIZARD_CTA_GRADIENT }}
          >
            Ver trazabilidad completa
          </button>
        ) : (
          <span className="max-w-[220px] text-[11px] italic opacity-55">
            Todavía no hay radicación que trazar.
          </span>
        )}
        <Link
          href={hrefTramite(entry.procedureInstanceId, entry.clientTenantId, esAdmin)}
          onClick={(e) => e.stopPropagation()}
          className="inline-flex items-center justify-center whitespace-nowrap rounded-lg border border-border bg-card px-4 py-2 text-xs font-semibold text-flit-brand transition hover:bg-flit-brand/[0.08] focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
        >
          Ver trámite
        </Link>
      </div>
    </div>
  );
}

/**
 * Enlace al detalle del trámite. Para el SuperAdmin lleva el tenant de la FILA en `?t=`, que el
 * detalle traduce a la cabecera `X-Tenant-Id`: el LOG QX lista trámites de cualquier empresa, y sin
 * ese parámetro el detalle fallaba con «Falta header X-Tenant-Id». Mismo criterio que el listado
 * de trámites.
 */
function hrefTramite(instanceId: string, tenantId: string, esAdmin: boolean): string {
  return esAdmin && tenantId
    ? `/tramites/${instanceId}?t=${encodeURIComponent(tenantId)}`
    : `/tramites/${instanceId}`;
}

/**
 * El resumen en lenguaje natural: lo que un agente de soporte le repite al cliente por teléfono.
 * Antes había que deducirlo leyendo JSON.
 */
function resumen(e: LogQxBandejaEntry): string {
  const espera = formatEspera(e.horasEsperando);

  switch (e.estado) {
    case "sin_radicar":
      return `Este trámite cumple los requisitos para ir a Quipux${
        espera ? ` desde hace ${espera}` : ""
      }, pero todavía no se ha encolado. Conviene revisar que ${secretaria(
        e.transitOfficeName,
      )} tenga el DIVIPO configurado y la integración activa para este tipo de trámite.`;

    case "pendiente":
      return `Está en cola para radicarse en Quipux${
        espera ? `, esperando desde hace ${espera}` : ""
      }. Aún no se ha enviado a ${secretaria(e.transitOfficeName)}.`;

    case "radicado":
      return `Radicado en Quipux como ${e.documentoQx}. Todavía no se ha ejecutado la primera consulta de estado a ${secretaria(e.transitOfficeName)}.`;

    case "en_tramite":
      return `Radicado en Quipux como ${e.documentoQx}. ${Secretaria(
        e.transitOfficeName,
      )} aún no lo resuelve${espera ? `: llevamos ${espera} esperando` : ""}, con ${
        e.pollCount
      } consultas de estado realizadas.`;

    case "aprobado":
      return `${Secretaria(e.transitOfficeName)} lo aprobó. Se radicó como ${e.documentoQx} y el trámite quedó resuelto.`;

    case "rechazado":
      return `${Secretaria(e.transitOfficeName)} lo rechazó${
        e.rejectionReason ? "" : " sin dejar un motivo registrado"
      }. Se había radicado como ${e.documentoQx}.`;

    case "fallido":
      return `La radicación falló tras ${e.attempts} ${
        e.attempts === 1 ? "intento" : "intentos"
      }${
        e.intentos > 1 ? ` y ${e.intentos} radicaciones` : ""
      }. Este trámite nunca llegó a ${secretaria(e.transitOfficeName)}.`;

    default:
      return `Estado ${e.estado} en ${secretaria(e.transitOfficeName)}.`;
  }
}

/**
 * Los pasos alcanzados, sin entrar en el detalle técnico.
 *
 * Los iconos son del set de la app (lucide) y no glifos sueltos (⏳, ✓, ○): esos se renderizan
 * como emoji, con su propio color y su propia caja, y desentonan con el resto de la consola.
 */
function pasos(e: LogQxBandejaEntry): { Icon: ComponentType<IconoComoProps>; color: string; label: string }[] {
  const gris = ESTADO_BANDEJA.sin_radicar.style.accent;
  const espera = ESTADO_BANDEJA.en_tramite.style.accent;
  const ok = ESTADO_BANDEJA.aprobado.style.accent;
  const mal = ESTADO_BANDEJA.rechazado.style.accent;

  if (e.estado === "sin_radicar") {
    return [
      { Icon: iconoComo("espera"), color: gris, label: "Sin encolar" },
      { Icon: iconoComo("reloj"), color: espera, label: "Elegible, a la espera" },
    ];
  }

  const out: { Icon: ComponentType<IconoComoProps>; color: string; label: string }[] = [];

  if (e.estado === "pendiente") {
    out.push({ Icon: iconoComo("espera"), color: gris, label: "En cola" });
  } else if (e.estado !== "fallido") {
    out.push({ Icon: iconoComo("check"), color: ok, label: "Radicado" });
  }

  if (e.pollCount > 0) {
    out.push({ Icon: iconoComo("reintento"), color: espera, label: `${e.pollCount} consultas` });
  }

  if (e.estado === "en_tramite") out.push({ Icon: iconoComo("reloj"), color: espera, label: "Sin decisión" });
  if (e.estado === "radicado") {
    out.push({ Icon: iconoComo("reloj"), color: espera, label: "Primera consulta pendiente" });
  }
  if (e.estado === "aprobado") out.push({ Icon: avisoComo("ok"), color: ok, label: "Aprobado" });
  if (e.estado === "rechazado") out.push({ Icon: avisoComo("error"), color: mal, label: "Rechazado" });
  if (e.estado === "fallido") {
    out.push({ Icon: avisoComo("error"), color: ESTADO_BANDEJA.fallido.style.accent, label: "Radicación fallida" });
  }

  return out;
}
