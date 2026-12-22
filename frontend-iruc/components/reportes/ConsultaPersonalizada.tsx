"use client";

import { useCallback, useEffect, useId, useMemo, useState } from "react";
import { Button } from "@flit/ui/Button";
import { ChipFiltro } from "@flit/ui/ChipsFiltro";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import { SelectorColumnas } from "@flit/ui/SelectorColumnas";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import { UiStateBoundary } from "@flit/ui/UiStateBoundary";
import { usePaginacion } from "@flit/ui/usePaginacion";
import { BuscadorTabla } from "./BuscadorTabla";
import { FiltroMultiple } from "./FiltroMultiple";
import { MisConsultas } from "./MisConsultas";
import { ToastProvider, useToast } from "../Toast";
import { WIZARD_INPUT, WIZARD_LABEL } from "../catalogo/wizard-field-styles";
import { ApiError } from "@/lib/api";
import { consulta as consultaPorDefecto } from "@/lib/consulta/api";
import type { ConsultaRepositorio } from "@/lib/consulta/repositorio";
import { sufijoFecha } from "@/lib/exportar/csv";
import { descargarArchivo, rangoDePeriodoRapido } from "@/lib/exportar/descarga";
import { XLSX_MIME } from "@/lib/exportar/xlsx";
import { formatearFechaHora, formatearNumero, formatearPesos } from "@/lib/formato";
import { habilitaciones as habilitacionesPorDefecto } from "@/lib/habilitaciones/repositorio";
import type { HabilitacionesRepositorio } from "@/lib/habilitaciones/repositorio";
import {
  CAMPOS_EN_PESOS,
  FILTROS_INICIALES,
  TEXTO_CAMPO,
  TEXTO_ORDEN,
  camposDisponibles,
  consultaPersonalizada as consultaPersonalizadaPorDefecto,
  filtrosDesdeApi,
  formatearDuracion,
  filtrosParaApi,
  misConsultas as misConsultasPorDefecto,
  opcionesConsulta as opcionesPorDefecto,
  type Campo,
  type ConsultaGuardada,
  type ConsultaPersonalizadaRepositorio,
  type FilaPersonalizada,
  type FiltrosPantalla,
  type MisConsultasRepositorio,
  type OpcionesConsulta,
  type OpcionesConsultaRepositorio,
  type Periodo,
  type RespuestaPersonalizada,
  type Resultado,
} from "@/lib/reportes/consulta-personalizada";
import { useColumnasVisibles } from "@/lib/tablas/useColumnasVisibles";
import type { ProgramacionRepositorio } from "@/lib/reportes/programacion";
import { excelDeConsulta, todasLasFilas } from "@/lib/reportes/consulta-personalizada-excel";

const OPCIONES_PERIODO = [
  { value: "hoy", label: "Hoy" },
  { value: "7dias", label: "Últimos 7 días" },
  { value: "30dias", label: "Últimos 30 días" },
  { value: "todo", label: "Todo el historial" },
  { value: "propio", label: "Rango propio" },
];

const OPCIONES_ESTADO = [
  { value: "Exitosa", label: "Exitosas" },
  { value: "Fallida", label: "Fallidas" },
];

const TONO: Record<Resultado, StatusTone> = { Exitosa: "success", Fallida: "danger" };
// Para un cliente la compañía siempre es la propia y el dinero solo lo ve su administrador: `camposDisponibles` lo decide.
const CAMPOS_OPCIONALES: readonly Campo[] = ["motivo", "ciclo", "duracion", "proveedor", "costoProveedor", "margen"];
const BASICA = ["fecha", "servicio", "resultado"];
const GRUPOS_CAMPOS = [
  { titulo: "La consulta", claves: [...BASICA, "motivo"] },
  { titulo: "Quién y qué", claves: ["quienConsulto", "placa", "desde", "compania"] },
  { titulo: "Dinero", claves: ["valorCobrado", "ciclo"] },
  { titulo: "Proveedor", claves: ["proveedor", "duracion", "costoProveedor", "margen"] },
];
const SIN_OPCIONES: OpcionesConsulta = { usuarios: [], origenes: [], motivos: [], proveedores: [] };
const PANEL = "flex flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4";

/** Cuántos de los filtros de «Más filtros» tienen algo elegido (solo los que el rol ve). */
function cuentaAvanzados(f: FiltrosPantalla, superAdmin = true, verDinero = true): number {
  return (verDinero ? f.usuarios.length : 0) + f.origenes.length + f.motivos.length + (superAdmin ? f.proveedores.length : 0);
}

function celda(campo: Campo, fila: FilaPersonalizada) {
  if (campo === "fecha") return fila.fecha ? formatearFechaHora(fila.fecha) : "—";
  if (campo === "resultado") return fila.resultado ? <StatusBadge label={fila.resultado} tone={TONO[fila.resultado]} /> : "—";
  if (campo === "servicio") return <span className="font-semibold">{fila.servicio ?? "—"}</span>;
  if (campo === "duracion") return fila.duracion == null ? "—" : formatearDuracion(fila.duracion);
  if (CAMPOS_EN_PESOS.includes(campo)) {
    const valor = fila[campo] as number | null | undefined;
    return valor == null ? "—" : <span className="block text-right">{formatearPesos(valor)}</span>;
  }
  const v = fila[campo];
  return v === null || v === undefined || v === "" ? "—" : v;
}

function textoBusqueda(fila: FilaPersonalizada, campos: readonly Campo[]): string {
  return campos.map((c) => (c === "fecha" && fila.fecha ? formatearFechaHora(fila.fecha) : c === "duracion" && fila.duracion != null ? formatearDuracion(fila.duracion) : (fila[c] ?? ""))).join(" ").toLocaleLowerCase("es");
}

/**
 * Mensaje del servidor para un filtro mal escrito (ValidationProblem); si no hay, el genérico. Las placas mal escritas
 * van aparte: se corrigen en su campo, reintentar no sirve.
 */
function leerError(error: unknown): { error: string; errorPlacas: string } {
  if (error instanceof ApiError && error.status === 400) {
    const placas = error.errores?.placas?.[0];
    if (placas) return { error: "", errorPlacas: placas };
    const primero = Object.values(error.errores ?? {})[0]?.[0];
    if (primero) return { error: primero, errorPlacas: "" };
  }
  return { error: "No se pudo ejecutar la consulta.", errorPlacas: "" };
}

export interface ConsultaPersonalizadaProps {
  superAdmin?: boolean;
  /** Precios y dinero: solo el administrador de la compañía y el Super Admin. Por defecto, igual que `superAdmin`. */
  verDinero?: boolean;
  repo?: ConsultaPersonalizadaRepositorio;
  catalogo?: Pick<ConsultaRepositorio, "servicios">;
  empresas?: Pick<HabilitacionesRepositorio, "clientes">;
  guardadas?: MisConsultasRepositorio;
  /** Opciones de «Quién consultó», «Origen», «Motivo del fallo» y «Proveedor». */
  opciones?: OpcionesConsultaRepositorio;
  envios?: ProgramacionRepositorio;
}

/**
 * Pestaña «Consultas» de Reportes (antes «Reporte detallado» y «Consulta personalizada», HU #15166): filtros
 * combinables (empresa, periodo, servicio, estado, placas), búsqueda, elección de columnas, Excel y envío programado.
 */
export function ConsultaPersonalizada(props: ConsultaPersonalizadaProps) {
  return (
    <ToastProvider>
      <Pantalla {...props} />
    </ToastProvider>
  );
}

function Pantalla({
  superAdmin = false,
  verDinero: verDineroProp,
  repo = consultaPersonalizadaPorDefecto,
  catalogo = consultaPorDefecto,
  empresas = habilitacionesPorDefecto,
  guardadas = misConsultasPorDefecto,
  opciones = opcionesPorDefecto,
  envios,
}: ConsultaPersonalizadaProps) {
  const base = useId();
  const [borrador, setBorrador] = useState<FiltrosPantalla>(FILTROS_INICIALES);
  const [aplicados, setAplicados] = useState<FiltrosPantalla>(FILTROS_INICIALES);
  // Los datos elegidos se recuerdan por usuario en este navegador (HU #15190).
  const verDinero = verDineroProp ?? superAdmin;
  const disponibles = useMemo(() => camposDisponibles(superAdmin, verDinero), [superAdmin, verDinero]);
  // Los datos que llegaron después no cambian lo que cada persona ya veía: se suman desde «Datos a incluir».
  const porDefecto = useMemo(() => disponibles.filter((c) => !CAMPOS_OPCIONALES.includes(c)), [disponibles]);
  const atajos = useMemo(() => [{ texto: "Básica", claves: BASICA }, { texto: "Completa", claves: disponibles }], [disponibles]);
  const columnasElegidas = useColumnasVisibles("consulta-personalizada", disponibles, porDefecto);
  const campos = columnasElegidas.visibles as Campo[];
  const setCampos = columnasElegidas.setVisibles;
  const [busqueda, setBusqueda] = useState("");
  const [consultaId, setConsultaId] = useState("");
  const [exportando, setExportando] = useState(false);
  const avisar = useToast().show;
  const [servicios, setServicios] = useState<{ value: string; label: string }[]>([]);
  const [companias, setCompanias] = useState<{ value: string; label: string }[]>([]);
  const [datos, setDatos] = useState<{ clave: string; respuesta: RespuestaPersonalizada | null; error: string; errorPlacas: string } | null>(null);
  const [opcionesFiltro, setOpcionesFiltro] = useState<OpcionesConsulta>(SIN_OPCIONES);
  const [masFiltros, setMasFiltros] = useState(false);
  const [intento, setIntento] = useState(0);
  const pg = usePaginacion("iruc.consulta-personalizada");
  const { page, pageSize } = pg;
  const clave = `${JSON.stringify(aplicados)}|${page}|${pageSize}|${intento}`;

  useEffect(() => {
    let vigente = true;
    catalogo
      .servicios()
      .then((s) => vigente && setServicios(s.map((x) => ({ value: x.id, label: x.nombre }))))
      .catch(() => undefined);
    return () => {
      vigente = false;
    };
  }, [catalogo]);

  useEffect(() => {
    if (!superAdmin) return;
    let vigente = true;
    empresas
      .clientes()
      .then((c) => vigente && setCompanias(c.map((x) => ({ value: x.id, label: x.nombre }))))
      .catch(() => undefined);
    return () => {
      vigente = false;
    };
  }, [empresas, superAdmin]);

  // Las opciones dependen de la compañía que el Super Admin está eligiendo; si fallan, los filtros quedan «Sin opciones».
  const tenantOpciones = superAdmin ? borrador.tenantId : "";
  useEffect(() => {
    let vigente = true;
    opciones
      .opciones(tenantOpciones || undefined)
      .then((o) => vigente && setOpcionesFiltro({ ...SIN_OPCIONES, ...o }))
      .catch(() => vigente && setOpcionesFiltro(SIN_OPCIONES));
    return () => {
      vigente = false;
    };
  }, [opciones, tenantOpciones]);

  useEffect(() => {
    let vigente = true;
    // Se piden todos los campos para que marcar o desmarcar redibuje la tabla al instante, sin otra consulta.
    repo
      .ejecutar({ filtros: filtrosParaApi(aplicados, superAdmin, verDinero), campos: disponibles, pagina: page, tamano: pageSize })
      .then((respuesta) => vigente && setDatos({ clave, respuesta, error: "", errorPlacas: "" }))
      .catch((e: unknown) => vigente && setDatos({ clave, respuesta: null, ...leerError(e) }));
    return () => {
      vigente = false;
    };
  }, [repo, superAdmin, verDinero, disponibles, aplicados, page, pageSize, clave]);

  const actual = datos?.clave === clave ? datos : null;
  const respuesta = actual?.respuesta ?? null;
  const total = respuesta?.total ?? 0;
  const errorPlacas = actual?.errorPlacas ?? "";
  // Junto al campo deja de verse al corregir lo escrito.
  const placasInvalidas = errorPlacas !== "" && borrador.placas === aplicados.placas;
  const texto = busqueda.trim().toLocaleLowerCase("es");
  const filas = (respuesta?.filas ?? []).filter((f) => !texto || textoBusqueda(f, campos).includes(texto));
  const rangoInvalido = borrador.periodo === "propio" && borrador.desde !== "" && borrador.hasta !== "" && borrador.desde > borrador.hasta;

  const reintentar = useCallback(() => setIntento((n) => n + 1), []);
  const cambiar = (parcial: Partial<FiltrosPantalla>) => setBorrador((b) => ({ ...b, ...parcial }));

  const aplicar = (filtros: FiltrosPantalla) => {
    pg.setPage(1);
    setBusqueda("");
    setAplicados(filtros);
    setIntento((n) => n + 1);
  };
  const buscar = () => {
    if (!rangoInvalido) aplicar({ ...borrador });
  };
  const abrirGuardada = (consulta: ConsultaGuardada) => {
    const filtros = filtrosDesdeApi(consulta.filtros);
    setBorrador(filtros);
    setMasFiltros((m) => m || cuentaAvanzados(filtros, superAdmin, verDinero) > 0);
    // Una consulta guardada puede traer campos que aquí no se ofrecen; si no queda ninguno, se ven todos.
    const marcados = disponibles.filter((c) => consulta.campos.includes(c));
    setCampos(marcados.length ? marcados : disponibles);
    aplicar(filtros);
  };
  const limpiar = () => {
    setConsultaId("");
    setBorrador(FILTROS_INICIALES);
    aplicar(FILTROS_INICIALES);
  };
  const elegirPeriodo = (periodo: Periodo) => cambiar(periodo === "propio" ? { periodo } : { periodo, ...rangoDePeriodoRapido(periodo) });

  const descargarExcel = async () => {
    setExportando(true);
    try {
      const todas = await todasLasFilas(repo, filtrosParaApi(aplicados, superAdmin, verDinero), campos);
      if (todas.length === 0) avisar("No hay filas para exportar.", "error");
      else descargarArchivo(`consulta-personalizada-${sufijoFecha()}.xlsx`, excelDeConsulta(todas, campos), XLSX_MIME);
    } catch {
      avisar("No se pudo armar el Excel. Intenta de nuevo.", "error");
    } finally {
      setExportando(false);
    }
  };

  // Filtros sin control propio (vienen de una consulta guardada): se muestran para que se vean y se puedan quitar.
  const chips = [
    // Un solo resultado ya se ve (y se quita) en el selector «Estado»; el chip solo queda si vienen varios.
    ...(borrador.resultados.length > 1 ? borrador.resultados : []).map((r) => ({ clave: `resultado-${r}`, texto: `Resultado: ${r}`, quitar: { resultados: borrador.resultados.filter((x) => x !== r) } })),
    ...(borrador.servicios.length > 1
      ? [{ clave: "servicios", texto: `${borrador.servicios.length} servicios`, quitar: { servicios: [] as string[] } }]
      : []),
    ...(borrador.orden && borrador.orden !== "fecha" ? [{ clave: "orden", texto: TEXTO_ORDEN[borrador.orden], quitar: { orden: null } }] : []),
  ];

  const columnas: DataTableColumn<FilaPersonalizada>[] = campos.map((campo) => ({
    key: campo,
    header: TEXTO_CAMPO[campo],
    render: (fila) => celda(campo, fila),
  }));

  const sinResultados = respuesta !== null && total === 0;
  // Si el servidor no manda el total (no ve dinero), no se inventa uno con la página.
  const totalCobrado = verDinero && respuesta && typeof respuesta.totalCobrado === "number" ? respuesta.totalCobrado : null;
  const totalCosto = superAdmin && respuesta && typeof respuesta.totalCosto === "number" ? respuesta.totalCosto : null;
  const totalMargen = superAdmin && respuesta && typeof respuesta.totalMargen === "number" ? respuesta.totalMargen : null;
  const opcionesUsuarios = opcionesFiltro.usuarios.map((u) => ({ value: u.id, label: u.nombre }));
  const aTexto = (l: { codigo: string; texto: string }[]) => l.map((o) => ({ value: o.codigo, label: o.texto }));
  const avanzados = cuentaAvanzados(borrador, superAdmin, verDinero);

  return (
    <section aria-label="Consultas" className="flex flex-col gap-4">
      <MisConsultas
        repo={guardadas}
        actual={{ filtros: filtrosParaApi(borrador, superAdmin, verDinero), campos }}
        elegidaId={consultaId}
        onElegir={setConsultaId}
        onAbrir={abrirGuardada}
        puedeGuardar={!rangoInvalido}
        superAdmin={superAdmin}
        envios={envios}
        resumen={
          <>
            {sinResultados || errorPlacas ? null : <BuscadorTabla etiqueta="Buscar en esta página" valor={busqueda} onCambio={setBusqueda} />}
            <p role="status" className="text-sm text-[color:var(--di-text-secondary)]">
              {respuesta ? `${formatearNumero(total)} ${total === 1 ? "consulta" : "consultas"}` : ""}
            </p>
          </>
        }
        nota={texto && !sinResultados ? { id: `${base}-excel`, texto: "El Excel trae todas las consultas del filtro." } : undefined}
        herramientas={
          <>
            <SelectorColumnas
              etiqueta="Datos a incluir"
              contador
              columnas={disponibles.map((c) => ({ clave: c, texto: TEXTO_CAMPO[c] }))}
              visibles={campos}
              onCambio={setCampos}
              grupos={GRUPOS_CAMPOS}
              atajos={atajos}
              nota="Lo que marques es lo que verás en la tabla y en el Excel."
            />
            {/* Sin filas sigue visible: al pulsarlo avisa «No hay filas para exportar.» (HU #15169). */}
            <Button
              variant="secondary"
              onClick={() => void descargarExcel()}
              disabled={!respuesta || exportando}
              aria-describedby={texto && !sinResultados ? `${base}-excel` : undefined}
            >
              Descargar Excel
            </Button>
          </>
        }
      >
          <form
            className={PANEL}
            aria-label="Filtros de la consulta"
            onSubmit={(e) => {
              e.preventDefault();
              buscar();
            }}
          >
            <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
              {superAdmin ? (
                <div className="flex flex-col gap-1">
                  <span className={WIZARD_LABEL}>Empresa</span>
                  <SearchableSelect
                    label="Empresa"
                    hideLabel
                    options={companias}
                    value={borrador.tenantId}
                    defaultLabel="Todas las empresas"
                    onChange={(v) => cambiar({ tenantId: v, usuarios: [] })}
                  />
                </div>
              ) : null}
              <div className="flex flex-col gap-1">
                <span className={WIZARD_LABEL}>Periodo</span>
                <SearchableSelect label="Periodo" hideLabel options={OPCIONES_PERIODO} value={borrador.periodo} onChange={(v) => elegirPeriodo(v as Periodo)} />
              </div>
              <div className="flex flex-col gap-1">
                <label htmlFor={`${base}-desde`} className={WIZARD_LABEL}>
                  Desde
                </label>
                <input
                  id={`${base}-desde`}
                  type="date"
                  className={WIZARD_INPUT}
                  value={borrador.desde}
                  max={borrador.hasta || undefined}
                  onChange={(e) => cambiar({ periodo: "propio", desde: e.target.value })}
                />
              </div>
              <div className="flex flex-col gap-1">
                <label htmlFor={`${base}-hasta`} className={WIZARD_LABEL}>
                  Hasta
                </label>
                <input
                  id={`${base}-hasta`}
                  type="date"
                  className={WIZARD_INPUT}
                  value={borrador.hasta}
                  min={borrador.desde || undefined}
                  onChange={(e) => cambiar({ periodo: "propio", hasta: e.target.value })}
                />
              </div>
              <div className="flex flex-col gap-1">
                <span className={WIZARD_LABEL}>Servicio</span>
                <SearchableSelect
                  label="Servicio"
                  hideLabel
                  options={servicios}
                  value={borrador.servicios.length === 1 ? borrador.servicios[0] : ""}
                  defaultLabel="Todos los servicios"
                  onChange={(v) => cambiar({ servicios: v ? [v] : [] })}
                />
              </div>
              <div className="flex flex-col gap-1">
                <span className={WIZARD_LABEL}>Estado</span>
                <SearchableSelect
                  label="Estado"
                  hideLabel
                  options={OPCIONES_ESTADO}
                  value={borrador.resultados.length === 1 ? borrador.resultados[0] : ""}
                  defaultLabel="Todos los estados"
                  onChange={(v) => cambiar({ resultados: v ? [v as Resultado] : [] })}
                />
              </div>
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor={`${base}-placas`} className={WIZARD_LABEL}>
                Placas
              </label>
              <input
                id={`${base}-placas`}
                className={WIZARD_INPUT}
                value={borrador.placas}
                maxLength={10000}
                placeholder="Una o varias, separadas por coma o espacio"
                aria-invalid={placasInvalidas || undefined}
                aria-describedby={placasInvalidas ? `${base}-placas-error` : undefined}
                onChange={(e) => cambiar({ placas: e.target.value })}
              />
              {placasInvalidas ? (
                <p id={`${base}-placas-error`} role="alert" className="text-sm font-semibold text-[color:var(--kit-rojo)]">
                  {errorPlacas}
                </p>
              ) : null}
            </div>
            {masFiltros ? (
              <div id={`${base}-mas`} role="group" aria-label="Más filtros" className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
                {verDinero ? <FiltroMultiple etiqueta="Quién consultó" todos="Todas las personas" opciones={opcionesUsuarios} valores={borrador.usuarios} onCambio={(usuarios) => cambiar({ usuarios })} /> : null}
                <FiltroMultiple etiqueta="Origen" todos="Todos los orígenes" opciones={aTexto(opcionesFiltro.origenes)} valores={borrador.origenes} onCambio={(origenes) => cambiar({ origenes })} />
                <FiltroMultiple etiqueta="Motivo del fallo" todos="Todos los motivos" opciones={aTexto(opcionesFiltro.motivos)} valores={borrador.motivos} onCambio={(motivos) => cambiar({ motivos })} />
                {superAdmin ? <FiltroMultiple etiqueta="Proveedor" todos="Todos los proveedores" opciones={aTexto(opcionesFiltro.proveedores)} valores={borrador.proveedores} onCambio={(proveedores) => cambiar({ proveedores })} /> : null}
              </div>
            ) : null}
            {chips.length ? (
              <div role="group" aria-label="Filtros de la consulta guardada" className="flex flex-wrap gap-2">
                {chips.map((c) => (
                  <ChipFiltro key={c.clave} etiqueta={c.texto} activo aria-label={`Quitar filtro ${c.texto}`} onClick={() => cambiar(c.quitar)} />
                ))}
              </div>
            ) : null}
            {rangoInvalido ? <InlineAlert tone="error">La fecha inicial no puede ser posterior a la final.</InlineAlert> : null}
            <div className="flex flex-wrap items-center justify-between gap-2">
              <Button variant="secondary" aria-expanded={masFiltros} aria-controls={`${base}-mas`} onClick={() => setMasFiltros((m) => !m)}>
                {masFiltros ? "Menos filtros" : "Más filtros"}
                {avanzados ? ` (${avanzados})` : ""}
              </Button>
              <div className="flex flex-wrap justify-end gap-2">
                <Button variant="secondary" onClick={limpiar}>
                  Limpiar
                </Button>
                <Button type="submit" disabled={rangoInvalido}>
                  Buscar
                </Button>
              </div>
            </div>
          </form>
      </MisConsultas>

      {exportando ? <VehicleLoader label="Armando el Excel…" /> : null}

      {!actual ? (
        <VehicleLoader label="Consultando…" />
      ) : errorPlacas ? (
        <EstadoVacio titulo="No hay consultas para mostrar" mensaje="Corrige las placas y pulsa «Buscar»." />
      ) : (
        <UiStateBoundary status={respuesta ? "ready" : "error"} errorMessage={actual.error} onRetry={reintentar}>
          {total === 0 ? (
            <EstadoVacio titulo="No hay consultas para mostrar" mensaje="Ninguna consulta coincide con los filtros elegidos." />
          ) : (
            <>
            {totalCobrado !== null || totalCosto !== null || totalMargen !== null ? (
              <div className={METRICAS_GRID_CLS}>
                {totalCobrado !== null ? <TarjetaMetrica etiqueta="Total cobrado" cifra={formatearPesos(totalCobrado)} pie="De todas las consultas del filtro" icono="pago" data-testid="total-cobrado" /> : null}
                {totalCosto !== null ? <TarjetaMetrica etiqueta="Costo del proveedor" cifra={formatearPesos(totalCosto)} pie="De todas las consultas del filtro" icono="pago" data-testid="total-costo" /> : null}
                {totalMargen !== null ? <TarjetaMetrica etiqueta="Margen" cifra={formatearPesos(totalMargen)} pie="De todas las consultas del filtro" icono="pago" data-testid="total-margen" /> : null}
              </div>
            ) : null}
            <DataTable
              ariaLabel="Resultado de la consulta personalizada"
              columns={columnas}
              rows={filas}
              getRowKey={(f) => f.id}
              emptyContent={<p className="text-sm">Ninguna fila de esta página coincide con la búsqueda.</p>}
              pagination={{ page, pageSize, totalCount: total, onPageChange: pg.setPage, onPageSizeChange: pg.setPageSize }}
            />
            </>
          )}
        </UiStateBoundary>
      )}
    </section>
  );
}
