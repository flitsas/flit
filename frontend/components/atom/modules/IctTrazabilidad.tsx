"use client";

// Trazabilidad ICT (Feature #11814). Módulo NUEVO: no sustituye a «Log ICT», que se queda como la
// capa técnica de bajo nivel, ni a «Reportes ICT», que sigue siendo la vista agregada por compañía.
// Lo que aporta es el nivel que faltaba: el trámite.
import { ETIQUETA_PUNTO_CLS, etiquetaKit } from "@flit/ui/StatusBadge";
import { CHIP_FILTRO_CLS, CHIPS_FILTRO_FILA_CLS } from "@flit/ui/ChipsFiltro";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { ModuleTitle } from "./ModuleTitle";
import { Pagination } from "@/components/atom/Pagination";
import { CarLoaderModal } from "@/components/atom/CarLoader";
import { TAMANO_DE_PAGINA_POR_DEFECTO, usePaginacion } from "@/components/atom/usePaginacion";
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
import {
  TipoTramiteSelect,
  agruparPorFamilia,
} from "@/components/consultas/tipo-tramite";
import type { ProcedureFamily } from "@/lib/api/types/procedure-parametrization";
import {
  fetchTramitesIct,
  fetchTiposTramiteIct,
  type FiltrosTramitesIct,
  type TipoTramiteOpcion,
  type PaginaTramitesIct,
  type TramiteIct,
} from "@/lib/api/ict-trazabilidad";
import { CompanySelector } from "./_reportes/CompanySelector";
import { fetchAllCompanies } from "@/lib/api/admin-companies";
import type { CompanyListItem } from "@/lib/api/types";
import {
  ESTADOS_ICT,
  ESTADO_ICT,
  MINUTOS_ESPERA_ALTA,
  estadoIctLabel,
  formatearEspera,
  type EstadoIct,
} from "@/lib/ict/trazabilidad";
import { bogotaClock, buildXlsx, XLSX_MIME, type XlsxCell } from "@/lib/xlsx";
import { download, EXPORT_BATCH_SIZE, exportarPorLotes } from "@/components/consultas/export";
import { DetalleTramiteIct } from "@/components/ict/DetalleTramiteIct";
import { decodeJwtPayload, isSuperAdmin } from "@/lib/auth/jwt";
import { getToken } from "@/lib/api/client";
import { buttonClass } from "@flit/ui/Button";
import { TRAMITES_INPUT_CLS } from "@/components/operacion/tramites-control-styles";

const TAMANO_PAGINA = TAMANO_DE_PAGINA_POR_DEFECTO;

/**
 * Tamaño de página al exportar. El backend acota el suyo a 200; pedir más no trae más filas y sí
 * alarga cada consulta, así que se pide justo el máximo que sirve.
 */
const TAMANO_PAGINA_EXPORT = 200;

/** Cabeceras de la tabla; la última («Esperando») se pinta aparte por el redondeo. */
const COLUMNAS = [
  "N.º",
  "Placa",
  "Trámite",
  "Compañía",
  "Radicador",
  "Estado",
  "Señales",
] as const;

const tdCls = "border-y px-4 py-3 align-middle";

// HU #14484 — el `.control` del prototipo y los botones `.btn sm`, los mismos de la barra de Trámites.
const inputCls = TRAMITES_INPUT_CLS;

const ghostCls = buttonClass({ variant: "secondary", size: "sm" });

interface Filtros {
  desde: string;
  hasta: string;
  placas: string;
  numero: string;
  estado: string;
  /** tenantId de la compañía. Solo lo usa el SuperAdmin; vacío = todas. */
  compania: string;
  /** id del tipo de trámite, como texto porque viene de un <select>. */
  tipo: string;
  /** Familia (MATRICULAS | TRASPASO | OTROS) cuando se pidió la familia entera en vez de un tipo. */
  familia: string;
}

const FILTROS_VACIOS: Filtros = {
  desde: "",
  hasta: "",
  placas: "",
  numero: "",
  estado: "",
  compania: "",
  tipo: "",
  familia: "",
};

function hoyMenos(dias: number): string {
  const d = new Date();
  d.setDate(d.getDate() - dias);
  return d.toISOString().slice(0, 10);
}

function filtrosIniciales(): Filtros {
  // Ventana por defecto de 30 días: sin acotar, la bandeja arranca escaneando cientos de miles de
  // filas para enseñar las 25 primeras.
  return { ...FILTROS_VACIOS, desde: hoyMenos(30), hasta: new Date().toISOString().slice(0, 10) };
}

function aParametros(f: Filtros, page: number, pageSize = TAMANO_PAGINA): FiltrosTramitesIct {
  const numero = Number.parseInt(f.numero.trim(), 10);
  return {
    desde: f.desde || undefined,
    hasta: f.hasta || undefined,
    placas: f.placas.trim() || undefined,
    // Se manda solo si es un número: el backend busca por igualdad exacta y una cadena con letras
    // no es un número de trámite, es un error de tecleo.
    numero: Number.isSafeInteger(numero) && numero > 0 ? numero : undefined,
    estado: f.estado || undefined,
    compania: f.compania || undefined,
    tipo: f.tipo ? Number.parseInt(f.tipo, 10) : undefined,
    familia: f.familia || undefined,
    page,
    pageSize,
  };
}

export function IctTrazabilidad() {
  const [filtros, setFiltros] = useState<Filtros>(filtrosIniciales);
  const [aplicados, setAplicados] = useState<Filtros>(filtrosIniciales);
  // Bug #13055 — paginación de servidor estándar, con «Filas por página».
  const { page, pageSize, setPage, setPageSize } = usePaginacion("modulos.IctTrazabilidad");
  const [pagina, setPagina] = useState<PaginaTramitesIct | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [cargando, setCargando] = useState(true);
  const [abierto, setAbierto] = useState<number | null>(null);
  // El enlace al trámite solo necesita el tenant de la fila cuando quien mira es SuperAdmin; para
  // el resto lo deriva su sesión. Se resuelve tras montar: en el servidor no hay localStorage.
  const [esAdmin, setEsAdmin] = useState(false);
  useEffect(() => {
    // El JWT vive en localStorage y no existe en el servidor: leerlo durante el render rompería la
    // hidratación. Mismo patrón que LogQx.
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setEsAdmin(isSuperAdmin(decodeJwtPayload(getToken())));
  }, []);

  // Catálogo de compañías del selector, solo para SuperAdmin. Un fallo aquí no bloquea la bandeja:
  // el selector queda vacío y se sigue viendo todo, que es el comportamiento sin filtro.
  const [companias, setCompanias] = useState<CompanyListItem[]>([]);
  useEffect(() => {
    if (!esAdmin) return;
    const controller = new AbortController();
    fetchAllCompanies({ estadoActivo: true }, controller.signal)
      .then((data) => {
        if (!controller.signal.aborted) setCompanias(data);
      })
      .catch(() => {
        /* silencioso */
      });
    return () => controller.abort();
  }, [esAdmin]);

  // Evita que una respuesta lenta de una búsqueda anterior pise a la de la búsqueda actual.
  const peticion = useRef(0);

  const cargar = useCallback(async (f: Filtros, p: number, tamano: number) => {
    const propia = ++peticion.current;
    setCargando(true);
    try {
      const datos = await fetchTramitesIct(aParametros(f, p, tamano));
      if (peticion.current !== propia) return;
      setPagina(datos);
      setError(null);
    } catch {
      if (peticion.current !== propia) return;
      // Mensaje comprensible: nunca el código HTTP ni la ruta técnica.
      setError("No se pudieron cargar los trámites. Revisa los filtros e inténtalo de nuevo.");
    } finally {
      if (peticion.current === propia) setCargando(false);
    }
  }, []);

  useEffect(() => {
    // `cargar` marca el indicador de carga ANTES de esperar la respuesta; hacerlo después dejaría
    // la pantalla sin señal de que está trabajando durante toda la consulta, que es cuando más
    // falta hace.
    // eslint-disable-next-line react-hooks/set-state-in-effect
    void cargar(aplicados, page, pageSize);
  }, [cargar, aplicados, page, pageSize]);

  const aplicar = useCallback((f: Filtros) => {
    setAplicados(f);
    setPage(1);
    setAbierto(null);
  }, [setPage]);

  const limpiar = useCallback(() => {
    const iniciales = filtrosIniciales();
    setFiltros(iniciales);
    aplicar(iniciales);
  }, [aplicar]);

  const alternarEstado = useCallback(
    (estado: EstadoIct) => {
      // Volver a pulsar el contador activo retira el filtro: es la única forma de salir sin buscar
      // el botón de limpiar.
      const siguiente = { ...filtros, estado: filtros.estado === estado ? "" : estado };
      setFiltros(siguiente);
      aplicar(siguiente);
    },
    [aplicar, filtros],
  );

  // Los tipos dependen de la compañía elegida: al cambiarla, un tipo que ya no existe entre sus
  // trámites dejaría el desplegable mostrando una opción que devuelve cero, así que se recarga.
  const [tipos, setTipos] = useState<TipoTramiteOpcion[]>([]);
  useEffect(() => {
    const controller = new AbortController();
    fetchTiposTramiteIct(filtros.compania || undefined, controller.signal)
      .then((res) => {
        if (!controller.signal.aborted) setTipos(res);
      })
      .catch(() => {
        /* silencioso: el filtro de tipo simplemente no se ofrece */
      });
    return () => controller.abort();
  }, [filtros.compania]);

  const grupos = useMemo(
    () =>
      agruparPorFamilia(
        tipos.map((t) => ({ id: String(t.id), name: t.nombre, family: t.familia })),
      ),
    [tipos],
  );

  // Cómo se nombra el filtro de tipo en la nota que viaja dentro del .xlsx. El id crudo no le dice
  // nada a quien recibe el archivo por correo sin haber ejecutado la búsqueda.
  const etiquetaTipo = useMemo(() => {
    if (aplicados.tipo) {
      return tipos.find((t) => String(t.id) === aplicados.tipo)?.nombre ?? aplicados.tipo;
    }
    if (aplicados.familia) {
      return grupos.find((g) => g.familia === aplicados.familia)?.label ?? aplicados.familia;
    }
    return "";
  }, [aplicados.tipo, aplicados.familia, tipos, grupos]);

  const hayFiltros = useMemo(
    () =>
      Boolean(
        aplicados.placas ||
          aplicados.numero ||
          aplicados.estado ||
          aplicados.compania ||
          aplicados.tipo ||
          aplicados.familia,
      ),
    [aplicados],
  );

  const items = pagina?.items ?? null;
  const total = pagina?.total ?? 0;

  // El export recorre todas las páginas, así que puede tardar: sin señal, el usuario vuelve a
  // pulsar y se lleva el mismo archivo dos veces.
  const [exportando, setExportando] = useState(false);
  const [avisoExport, setAvisoExport] = useState<string | null>(null);

  const exportarTodo = useCallback(async () => {
    setExportando(true);
    setAvisoExport(null);
    try {
      const { exportadas, archivos } = await exportar(aplicados, total, etiquetaTipo);
      setAvisoExport(
        archivos > 1
          ? `Se exportaron ${exportadas} trámites en ${archivos} archivos de hasta ${EXPORT_BATCH_SIZE} filas cada uno.`
          : `Se exportaron ${exportadas} trámites.`,
      );
    } catch {
      setAvisoExport("No se pudo completar la exportación. Inténtalo de nuevo.");
    } finally {
      setExportando(false);
    }
  }, [aplicados, total, etiquetaTipo]);


  const status = cargando && pagina === null
    ? "loading"
    : error !== null && pagina === null
      ? "error"
      : items !== null && items.length === 0
        ? "empty"
        : "ready";

  return (
    <div className="app-bg px-4 lg:px-6 pt-6 pb-10 flex flex-col gap-4 text-flit-primary">
      <ModuleTitle
        title="Trazabilidad ICT"
        subtitle="Qué pasó con cada trámite que entró por la integración con terceros. Busca por número, placa o VIN y abre su recorrido completo."
      />

      {/* HU #14476 — chips de conteo del prototipo «Diseño Inteligente» («12 Recibidos»), solo con clases: el icono y la
          barrita quedan ocultos y el conteo pasa delante. Antes: tira de contadores por estado, con la presentación de los KPIs de Trámites
          (`EstadoFunnel`): tarjeta única dividida en columnas, icono en pastilla del tono del
          estado, etiqueta y conteo. Los siete estados tienen color propio. */}
      <div
        role="group"
        aria-label="Contadores por estado"
        className={`${CHIPS_FILTRO_FILA_CLS} shrink-0`}
      >
        {ESTADOS_ICT.map((estado) => {
          const meta = ESTADO_ICT[estado];
          const Icon = meta.Icon;
          const activo = aplicados.estado === estado;
          const conteo = pagina?.conteoPorEstado?.[estado] ?? 0;
          return (
            <button
              key={estado}
              type="button"
              aria-label={`${meta.label}: ${conteo} trámite${conteo === 1 ? "" : "s"}`}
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
                {conteo}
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
        onSubmit={(e) => {
          e.preventDefault();
          aplicar(filtros);
        }}
        className="flex flex-wrap items-end gap-2 shrink-0 rounded-2xl border border-border bg-card p-3"
        role="search"
        aria-label="Filtros de la trazabilidad ICT"
      >
        <Campo label="Desde" htmlFor="it-desde">
          <input
            id="it-desde"
            type="date"
            value={filtros.desde}
            onChange={(e) => setFiltros({ ...filtros, desde: e.target.value })}
            className={inputCls}
          />
        </Campo>
        <Campo label="Hasta" htmlFor="it-hasta">
          <input
            id="it-hasta"
            type="date"
            value={filtros.hasta}
            onChange={(e) => setFiltros({ ...filtros, hasta: e.target.value })}
            className={inputCls}
          />
        </Campo>
        <Campo label="N.º de trámite" htmlFor="it-numero">
          <input
            id="it-numero"
            type="text"
            inputMode="numeric"
            placeholder="10461"
            value={filtros.numero}
            onChange={(e) => setFiltros({ ...filtros, numero: e.target.value })}
            className={`${inputCls} w-[110px]`}
          />
        </Campo>
        {/* Un solo campo para placas y VIN: quien busca pega lo que le mandan sin distinguir cuál
            de los dos tiene delante. */}
        <Campo label="Placas o VIN" htmlFor="it-placas">
          <input
            id="it-placas"
            type="text"
            placeholder="NPT415, LTS304"
            value={filtros.placas}
            onChange={(e) => setFiltros({ ...filtros, placas: e.target.value })}
            className={`${inputCls} w-[210px]`}
            aria-describedby="it-placas-pista"
          />
        </Campo>
        <span id="it-placas-pista" className="sr-only">
          Puedes escribir varias separadas por coma.
        </span>
        {/* Solo el SuperAdmin ve trámites de más de una compañía; para una empresa el selector
            sería un desplegable de una sola opción, la suya, que ya está aplicada. */}
        {esAdmin && (
          <CompanySelector
            companies={companias}
            value={filtros.compania}
            onChange={(tenantId) =>
              // Al cambiar de compañía se suelta el tipo: los tipos son los de la compañía anterior
              // y dejarlo puesto devolvería cero sin que se vea por qué.
              setFiltros({ ...filtros, compania: tenantId, tipo: "", familia: "" })
            }
            defaultLabel="Todas las compañías"
            id="it-compania"
          />
        )}
        {grupos.length > 0 && (
          <Campo label="Tipo de trámite" htmlFor="it-tipo">
            {/*
              Los dieciséis tipos de transacción de la integración salían en lista plana, y no hay
              forma de saber de memoria cuál cae en qué familia. Se agrupan con la familia que les
              asigna `ict.procedure_type_mapping`, y cada grupo abre con «toda la familia» para poder
              pedir «todos los traspasos» sin enumerarlos.
            */}
            <TipoTramiteSelect
              id="it-tipo"
              grupos={grupos}
              value={{
                tipoId: filtros.tipo || undefined,
                familia: (filtros.familia || undefined) as ProcedureFamily | undefined,
              }}
              onChange={(sel) =>
                setFiltros({ ...filtros, tipo: sel.tipoId ?? "", familia: sel.familia ?? "" })
              }
              className={`${inputCls} w-[190px]`}
            />
          </Campo>
        )}
        <span className="flex-1" />
        {items && items.length > 0 && (
          <button
            type="button"
            onClick={() => void exportarTodo()}
            disabled={exportando}
            className={`${ghostCls} disabled:opacity-50`}
          >
            {exportando ? "Exportando…" : "Exportar a Excel"}
          </button>
        )}
        {(hayFiltros || cargando) && (
          <button type="button" onClick={limpiar} className={ghostCls}>
            <Icono nombre="cerrar" className="h-3.5 w-3.5" /> Limpiar
          </button>
        )}
        <button
          type="submit"
          disabled={cargando}
          className={buttonClass({ variant: "primary", size: "sm" })}
        >
          Buscar
        </button>
      </form>

      {avisoExport && (
        // `role="status"` y no un texto suelto: el export termina sin cambiar nada en pantalla, así
        // que quien navega con lector necesita que se le anuncie.
        <p
          role="status"
          className="shrink-0 text-xs text-flit-primary/70 dark:text-muted-foreground"
        >
          {avisoExport}
        </p>
      )}

      {/* Bug #13055 — carga con el loader del carrito (antes, esqueleto). */}
      {status === "loading" && <CarLoaderModal label="Cargando trazabilidad ICT…" />}
      <UiStateBoundary
        status={status === "loading" ? "ready" : status}
        errorMessage={error ?? "No se pudo cargar la trazabilidad ICT."}
        onRetry={() => void cargar(aplicados, page, pageSize)}
        emptyMessage="Ningún trámite de la integración coincide con los filtros. Amplía el rango de fechas o quita algún filtro."
      >
        {items && items.length > 0 && (
          <div className={TABLA_TARJETA_CLS}>
            {/* Tabla en el patrón del resto de la consola (companies / trámites): cabecera en
                pastilla #DFE5ED y cada fila como tarjeta blanca separada. */}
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
                      Esperando
                    </th>
                  </tr>
                </thead>
                <tbody className={TABLA_MOVIL_TBODY_CLS}>
                  {items.map((t) => (
                    <FilaTramite
                      key={t.id}
                      tramite={t}
                      esAdmin={esAdmin}
                      abierta={abierto === t.numero}
                      onToggle={() => setAbierto(abierto === t.numero ? null : t.numero)}
                    />
                  ))}
                </tbody>
              </table>
            </div>

            <Pagination
              page={page}
              pageSize={pageSize}
              totalCount={total}
              onPageChange={setPage}
              onPageSizeChange={setPageSize}
              noun="trámites"
              ariaLabel="Paginación de la trazabilidad ICT"
            />
          </div>
        )}
      </UiStateBoundary>
    </div>
  );
}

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

function FilaTramite({
  tramite,
  esAdmin,
  abierta,
  onToggle,
}: {
  tramite: TramiteIct;
  esAdmin: boolean;
  abierta: boolean;
  onToggle: () => void;
}) {
  const meta = ESTADO_ICT[tramite.estado];
  const estilo = meta?.style;
  // Un trámite pausado lleva parado porque el cliente lo pidió así, no porque la integración se
  // haya atascado. Pintarlo en rojo acusaría a la integración de una demora que no es suya, y la
  // alerta perdería el sentido: lo que hay que mirar es lo que está esperando sin que nadie lo
  // haya frenado. El tiempo se sigue mostrando, pero sin señal de alarma.
  const alta =
    !tramite.pausado &&
    tramite.minutosEsperando !== null &&
    tramite.minutosEsperando >= MINUTOS_ESPERA_ALTA;

  const señales: string[] = [];
  if (tramite.pausado) señales.push("Pausado");
  if (tramite.sinAdjuntos) señales.push("Sin adjuntos");

  return (
    <>
      <tr
        className={`cursor-pointer bg-card text-flit-primary ${TABLA_ROW_HOVER_CLS} ${TABLA_MOVIL_ROW_CLS} ${
          abierta ? "border-flit-brand/40" : "border-border"
        }`}
        onClick={onToggle}
        tabIndex={0}
        role="button"
        aria-expanded={abierta}
        aria-label={`Trámite ${tramite.numero}, placa ${tramite.placa}`}
        onKeyDown={(e) => {
          if (e.key === "Enter" || e.key === " ") {
            e.preventDefault();
            onToggle();
          }
        }}
      >
        <td className={`${tdCls} rounded-l-xl border-l px-3 max-lg:hidden`}>
          <Icono nombre="derecha" className={`h-3.5 w-3.5 text-flit-brand transition-transform ${abierta ? "rotate-90" : ""}`} />
        </td>
        <td data-label="N.º" className={`${tdCls} ${TABLA_MOVIL_CELL_CLS} ${TABLA_MOVIL_CELL_TITULO_CLS}`}>
          <span className="font-mono font-semibold text-flit-brand">{tramite.numero}</span>
        </td>
        <td data-label="Placa" className={`${tdCls} ${TABLA_MOVIL_CELL_CLS}`}>
          {/* Un solo hijo: en la tarjeta la celda es flex y la placa y el VIN van juntos a la derecha. */}
          <span>
            <span className="font-mono font-semibold tracking-wide">{tramite.placa}</span>
            {tramite.vin && (
              <span className="block font-mono text-[10px] opacity-55">{tramite.vin}</span>
            )}
          </span>
        </td>
        <td data-label="Trámite" className={`${tdCls} ${TABLA_MOVIL_CELL_CLS}`}>
          <span>
            {tramite.tipoTramite ?? "—"}
            <span className="block text-[10px] opacity-55">{tramite.operacion ?? "—"}</span>
          </span>
        </td>
        <td data-label="Compañía" className={`${tdCls} ${TABLA_MOVIL_CELL_CLS}`}>{tramite.compania ?? "—"}</td>
        <td data-label="Radicador" className={`${tdCls} ${TABLA_MOVIL_CELL_CLS}`}>{tramite.radicador || "—"}</td>
        <td data-label="Estado" className={`${tdCls} ${TABLA_MOVIL_CELL_CLS}`}>
          <span {...etiquetaKit(estilo ? { c: estilo.border, ct: estilo.color } : "neutral")}>
            <span className={ETIQUETA_PUNTO_CLS} aria-hidden="true" />
            {estadoIctLabel(tramite.estado)}
          </span>
        </td>
        <td data-label="Señales" className={`${tdCls} ${TABLA_MOVIL_CELL_CLS}`}>
          {señales.length === 0 ? (
            <span className="opacity-45">—</span>
          ) : (
            <span className="flex flex-col gap-0.5">
              {señales.map((s) => (
                <span key={s} className="text-[10px] font-semibold text-destructive">
                  {s}
                </span>
              ))}
            </span>
          )}
        </td>
        <td data-label="Esperando" className={`${tdCls} rounded-r-xl border-r ${TABLA_MOVIL_CELL_CLS}`}>
          <span
            className={`font-mono tabular-nums ${alta ? "font-semibold text-[var(--badge-pending-fg)]" : "opacity-70"}`}
          >
            {formatearEspera(tramite.minutosEsperando)}
          </span>
        </td>
      </tr>
      {abierta && (
        <tr className={TABLA_MOVIL_FILA_ANCHA_CLS}>
          <td colSpan={COLUMNAS.length + 2} className={`px-0 pb-2 pt-0 ${TABLA_MOVIL_FILA_ANCHA_CLS}`}>
            <DetalleTramiteIct tramite={tramite} esAdmin={esAdmin} />
          </td>
        </tr>
      )}
    </>
  );
}

/**
 * Exportación a XLSX con el escritor propio del repositorio (`lib/xlsx`), sin dependencias externas.
 *
 * Recorre TODO el resultado filtrado, no la página a la vista, repartido en archivos de hasta
 * `EXPORT_BATCH_SIZE` filas — la misma mecánica que la consola de Consultas, compartida en
 * `exportarPorLotes` para que no puedan divergir.
 *
 * Los filtros aplicados viajan DENTRO del archivo: el .xlsx es lo que se reenvía por correo a quien
 * no ejecutó la búsqueda, y sin esa nota no hay forma de saber sobre qué recorte se está mirando.
 */
async function exportar(filtros: Filtros, total: number, etiquetaTipo: string) {
  const notasBase: string[] = [];
  const aplicados: string[] = [];
  if (filtros.desde || filtros.hasta) {
    aplicados.push(`fechas ${filtros.desde || "sin inicio"} a ${filtros.hasta || "sin fin"}`);
  }
  if (filtros.numero) aplicados.push(`n.º ${filtros.numero}`);
  if (filtros.placas) aplicados.push(`placas o VIN ${filtros.placas}`);
  if (filtros.estado) aplicados.push(`estado ${estadoIctLabel(filtros.estado)}`);
  if (etiquetaTipo) aplicados.push(`tipo de trámite ${etiquetaTipo}`);
  if (filtros.compania) aplicados.push("una compañía concreta");
  if (aplicados.length > 0) notasBase.push(`Filtros aplicados: ${aplicados.join(" · ")}.`);

  return exportarPorLotes<TramiteIct>({
    total,
    // El backend acota el tamaño de página; pedir más no trae más y sí alarga cada consulta.
    pageSize: TAMANO_PAGINA_EXPORT,
    traerPagina: async (page, pageSize) =>
      (await fetchTramitesIct(aParametros(filtros, page, pageSize))).items,
    volcar: (lote, parte) => {
      const rows: XlsxCell[][] = lote.map((t) => [
        t.numero,
        t.placa,
        t.vin ?? "",
        t.tipoTramite ?? "",
        t.operacion ?? "",
        t.compania ?? "",
        t.radicador || "",
        estadoIctLabel(t.estado),
        formatearEspera(t.minutosEsperando),
        t.pausado ? "Sí" : "No",
        t.sinAdjuntos ? "Sí" : "No",
        bogotaClock(t.recibidoEn),
      ]);

      const notes = [
        parte.total > 1
          ? `Exportado desde Trazabilidad ICT · archivo ${parte.numero} de ${parte.total} · ${lote.length} de ${total} trámites que cumplen los filtros.`
          : `Exportado desde Trazabilidad ICT · ${lote.length} de ${total} trámites que cumplen los filtros.`,
        ...notasBase,
      ];

      const xlsx = buildXlsx({
        name: "Trazabilidad ICT",
        columns: [
          { header: "N.º de trámite", width: 15 },
          { header: "Placa", width: 11 },
          { header: "VIN", width: 20 },
          { header: "Tipo de trámite", width: 24 },
          { header: "Operación", width: 13 },
          { header: "Compañía", width: 30 },
          { header: "Radicador", width: 28 },
          { header: "Estado", width: 20 },
          { header: "Esperando", width: 14 },
          { header: "Pausado", width: 10 },
          { header: "Sin adjuntos", width: 13 },
          { header: "Recibido", width: 20 },
        ],
        rows,
        notes,
      });

      const sufijo = parte.total > 1 ? `-parte-${parte.numero}-de-${parte.total}` : "";
      download(
        xlsx as BlobPart,
        `trazabilidad-ict-${filtros.desde}-a-${filtros.hasta}${sufijo}.xlsx`,
        XLSX_MIME,
      );
    },
  });
}
