"use client";

import { useCallback, useEffect, useId, useMemo, useState } from "react";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import { SelectorColumnas } from "@flit/ui/SelectorColumnas";
import { sufijoFecha, type ColumnaCsv } from "@/lib/exportar/csv";
import { descargarArchivo } from "@/lib/exportar/descarga";
import { buildXlsx, XLSX_MIME } from "@/lib/exportar/xlsx";
import { formatearNumero, formatearPesos } from "@/lib/formato";
import { useColumnasVisibles } from "@/lib/tablas/useColumnasVisibles";
import { sumarTotales, porcentaje } from "@/lib/reportes/calculos";
import { reportes as reportesPorDefecto } from "@/lib/reportes/api";
import type { ReportesRepositorio } from "@/lib/reportes/repositorio";
import type { AlcanceReporte, FilaCompania, FilaServicio, ResumenReporte, TotalesFila } from "@/lib/reportes/tipos";
import { habilitaciones as habilitacionesPorDefecto, type HabilitacionesRepositorio } from "@/lib/habilitaciones/repositorio";
import type { MiCupoRepositorio } from "@/lib/habilitaciones/mi-cupo";
import { ApiError } from "@/lib/api";
import { OPCIONES_PERIODO_RESUMEN, errorDeRango, rangoDePeriodoResumen, textoDeRango, type PeriodoResumen } from "@/lib/reportes/periodo";
import { visibilidadDe } from "@/lib/reportes/visibilidad";
import type { RangoReporte } from "@/lib/reportes/tipos";
import { WIZARD_INPUT, WIZARD_LABEL } from "../catalogo/wizard-field-styles";
import { BarList } from "./BarList";
import { MiCupo } from "./MiCupo";
import { PorUsuario } from "./PorUsuario";
import { ConsultaPersonalizada } from "./ConsultaPersonalizada";
import { PanelEnVivo } from "./PanelEnVivo";
import { ReporteDetallado } from "./ReporteDetallado";
import { ReportesTabBar } from "./ReportesTabBar";

const PESTANAS = [
  { id: "resumen", label: "Resumen" },
  { id: "companias", label: "Por compañía" },
  { id: "vivo", label: "En vivo" },
  { id: "detallado", label: "Reporte detallado" },
  { id: "personalizada", label: "Consulta personalizada" },
];
const PESTANA_MI_CUPO = { id: "cupo", label: "Mi cupo" };

/** Selección del periodo tal como se edita; solo se aplica al pulsar «Buscar». */
interface PeriodoElegido {
  periodo: PeriodoResumen;
  desde: string;
  hasta: string;
  tenantId: string;
}
const PERIODO_INICIAL: PeriodoElegido = { periodo: "30dias", ...rangoDePeriodoResumen("30dias"), tenantId: "" };
/** El servidor entrega los últimos 30 días cuando no se le piden fechas: ese es el periodo «de fábrica». */
const esPeriodoDeFabrica = (p: PeriodoElegido) => p.periodo === "30dias";

const SLUG_PERIODO: Record<PeriodoResumen, string> = {
  "7dias": "ultimos-7-dias",
  "30dias": "ultimos-30-dias",
  "90dias": "ultimos-90-dias",
  esteMes: "este-mes",
  mesPasado: "mes-pasado",
  propio: "periodo-propio",
};
const slugDe = (p: PeriodoElegido) => (p.periodo === "propio" && p.desde && p.hasta ? `${p.desde}-a-${p.hasta}` : SLUG_PERIODO[p.periodo]);

/** Rótulo del periodo aplicado: el de siempre, o el elegido con sus fechas. */
function rotuloPeriodo(p: PeriodoElegido): string {
  if (esPeriodoDeFabrica(p)) return PERIODO_REPORTE;
  const nombre = OPCIONES_PERIODO_RESUMEN.find((o) => o.value === p.periodo)?.label ?? "";
  const rango = textoDeRango(p.desde, p.hasta);
  return p.periodo === "propio" ? rango || "Periodo personalizado" : `${nombre} · ${rango}`;
}

/** Mensaje del servidor para un filtro mal escrito (p. ej. rango de más de 366 días); si no hay, el genérico. */
function mensajeDeError(e: unknown): string {
  if (e instanceof ApiError && e.status === 400) {
    const campo = Object.values(e.errores ?? {})[0]?.[0];
    return campo ?? e.detalle ?? (e.message && !/^Error \d+$/.test(e.message) ? e.message : "No se pudo cargar el reporte.");
  }
  return "No se pudo cargar el reporte.";
}

const PANEL = "flex flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4";
const TITULO = "text-base font-bold text-[color:var(--di-text-primary)]";
const AYUDA = "text-sm text-[color:var(--di-text-secondary)]";
const PERIODO = "text-sm font-semibold text-[color:var(--di-text-primary)]";

/**
 * Columnas de cada gráfica que la persona puede mostrar u ocultar. El nombre (servicio o compañía) es la fila misma y
 * va siempre. «Margen» solo existe para quien ve todas las compañías: el cliente nunca lo ve ni se le ofrece.
 */
const OPCIONES_TOTALES = [
  { clave: "consultas", texto: "Consultas" },
  { clave: "exitosas", texto: "Exitosas" },
  { clave: "fallidas", texto: "Fallidas" },
  { clave: "ingreso", texto: "Ingreso" },
];
const OPCION_MARGEN = { clave: "margen", texto: "Margen" };

/** Resumen y Por compañía piden /reportes sin fechas: el servidor entrega los últimos 30 días y hay que decirlo. */
const PERIODO_REPORTE = "Últimos 30 días";

/** Mismo Excel del reporte detallado, con las columnas visibles de la gráfica. */
function descargarExcel<T>(archivo: string, hoja: string, columnas: readonly ColumnaCsv<T>[], filas: readonly T[]) {
  const libro = buildXlsx({
    name: hoja,
    columns: columnas.map((c) => ({ header: c.titulo, width: 24 })),
    rows: filas.map((f) => columnas.map((c) => c.valor(f) ?? null)),
  });
  descargarArchivo(`${archivo}-${sufijoFecha()}.xlsx`, libro, XLSX_MIME);
}

/** Columnas de los Excel de las gráficas: cifras sin formato de moneda para que Excel las sume. */
const CSV_TOTALES: Record<string, ColumnaCsv<TotalesFila>> = {
  consultas: { titulo: "Consultas", valor: (f) => f.consultas },
  exitosas: { titulo: "Exitosas", valor: (f) => f.exitosas },
  fallidas: { titulo: "Fallidas", valor: (f) => f.fallidas },
  ingreso: { titulo: "Ingreso", valor: (f) => f.ingreso },
};
function columnasServicio(visibles: readonly string[]): ColumnaCsv<FilaServicio>[] {
  return [{ titulo: "Servicio", valor: (s) => s.nombre }, ...visibles.flatMap((k) => (CSV_TOTALES[k] ? [CSV_TOTALES[k]] : []))];
}
function columnasCompania(visibles: readonly string[]): ColumnaCsv<FilaCompania>[] {
  return [
    { titulo: "Compañía", valor: (c) => c.nombre },
    ...visibles.flatMap((k): ColumnaCsv<FilaCompania>[] =>
      k === "margen" ? [{ titulo: "Margen", valor: (c) => c.margen }] : CSV_TOTALES[k] ? [CSV_TOTALES[k]] : [],
    ),
  ];
}

/** Línea de detalle de una fila con las columnas visibles: éxitos, fallos e ingreso (y margen) en palabras, sin códigos. */
function detalle(f: TotalesFila, visibles: readonly string[], margen?: number | null): string {
  const partes: string[] = [];
  if (visibles.includes("exitosas")) partes.push(`${formatearNumero(f.exitosas)} ${f.exitosas === 1 ? "exitosa" : "exitosas"}`);
  if (visibles.includes("fallidas")) partes.push(`${formatearNumero(f.fallidas)} ${f.fallidas === 1 ? "fallida" : "fallidas"}`);
  if (visibles.includes("ingreso")) partes.push(`ingreso ${formatearPesos(f.ingreso)}`);
  if (visibles.includes("margen") && margen !== null && margen !== undefined) partes.push(`margen ${formatearPesos(margen)}`);
  return partes.join(" · ");
}

/** Etiqueta de barra: consultas y su porcentaje del total, para que se lea sin calcular. */
function cantidad(f: TotalesFila, total: number): string {
  return `${formatearNumero(f.consultas)} · ${porcentaje(f.consultas, total)} %`;
}

/**
 * Reportes de consumo, ingreso y margen. El alcance lo decide el servidor según el rol: el Super Admin ve todas las
 * compañías y el cliente solo la suya (HUs #14860 y #14861). La pantalla no ofrece ningún selector.
 */
export function ReportesIruc({
  repo = reportesPorDefecto,
  intervaloVivoMs,
  alcance = "todas",
  verDinero: verDineroProp,
  cupoRepo,
  empresas = habilitacionesPorDefecto,
}: {
  repo?: ReportesRepositorio;
  intervaloVivoMs?: number;
  alcance?: AlcanceReporte;
  /** Precios, recargas y consumo por usuario: Super Admin y administrador de la compañía. Por defecto, el Super Admin. */
  verDinero?: boolean;
  cupoRepo?: MiCupoRepositorio;
  empresas?: Pick<HabilitacionesRepositorio, "clientes">;
}) {
  const { superAdmin, verDinero, verMiCupo } = visibilidadDe(alcance, verDineroProp);
  const [pestana, setPestana] = useState("resumen");
  const [datos, setDatos] = useState<{ clave: string; resumen: ResumenReporte | null; error: string } | null>(null);
  const [intento, setIntento] = useState(0);
  const [borrador, setBorrador] = useState<PeriodoElegido>(PERIODO_INICIAL);
  const [aplicado, setAplicado] = useState<PeriodoElegido>(PERIODO_INICIAL);
  const [companias, setCompanias] = useState<{ value: string; label: string }[]>([]);
  const idPeriodo = useId();
  const clave = `${alcance}|${JSON.stringify(aplicado)}|${intento}`;
  // Sin fechas el servidor entrega los últimos 30 días; con otro periodo se piden las elegidas.
  const rango = useMemo<RangoReporte>(
    () => ({
      ...(esPeriodoDeFabrica(aplicado) ? {} : { desde: aplicado.desde || undefined, hasta: aplicado.hasta || undefined }),
      ...(superAdmin && aplicado.tenantId ? { tenantId: aplicado.tenantId } : {}),
    }),
    [aplicado, superAdmin],
  );
  const errorBorrador = borrador.periodo === "propio" ? errorDeRango(borrador.desde, borrador.hasta) : "";

  useEffect(() => {
    let vigente = true;
    repo
      .resumen(alcance, rango)
      .then((r) => vigente && setDatos({ clave, resumen: r, error: "" }))
      .catch((e: unknown) => vigente && setDatos({ clave, resumen: null, error: mensajeDeError(e) }));
    return () => {
      vigente = false;
    };
  }, [repo, alcance, rango, clave]);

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

  const elegirPeriodo = (periodo: PeriodoResumen) =>
    setBorrador((b) => (periodo === "propio" ? { ...b, periodo } : { ...b, periodo, ...rangoDePeriodoResumen(periodo) }));
  const buscar = () => {
    if (!errorBorrador) {
      setAplicado({ ...borrador });
      setIntento((n) => n + 1);
    }
  };
  const limpiar = () => {
    setBorrador(PERIODO_INICIAL);
    setAplicado(PERIODO_INICIAL);
    setIntento((n) => n + 1);
  };

  const reintentar = useCallback(() => setIntento((n) => n + 1), []);
  // Al entrar a Resumen o Por compañía se piden los datos otra vez: pudo haber consultas desde la última lectura.
  const cambiarPestana = (id: string) => {
    if (id !== pestana && (id === "resumen" || id === "companias")) reintentar();
    setPestana(id);
  };
  const actual = datos?.clave === clave ? datos : null;
  const resumen = actual?.resumen ?? null;
  const rotulo = rotuloPeriodo(aplicado);
  const status: UiStatus = !actual ? "loading" : resumen === null ? "error" : "ready";
  const vacio = resumen !== null && resumen.companias.length === 0 && resumen.servicios.length === 0;

  const total = useMemo(() => sumarTotales(resumen?.companias ?? []), [resumen]);
  const conMargen = resumen?.companias.length ? resumen.companias.every((c: FilaCompania) => c.margen !== null) : false;
  const margen = resumen?.companias.reduce((n, c) => n + (c.margen ?? 0), 0) ?? 0;

  // Margen solo para quien ve todas las compañías; el cliente (alcance mi-compañía) no lo recibe ni se le ofrece.
  const ofreceMargen = alcance === "todas" && conMargen;
  const opcionesCompanias = useMemo(() => (ofreceMargen ? [...OPCIONES_TOTALES, OPCION_MARGEN] : OPCIONES_TOTALES), [ofreceMargen]);
  const clavesServicios = useMemo(() => OPCIONES_TOTALES.map((o) => o.clave), []);
  const clavesCompanias = useMemo(() => opcionesCompanias.map((o) => o.clave), [opcionesCompanias]);
  const colServicios = useColumnasVisibles("reportes-servicios", clavesServicios);
  const colCompanias = useColumnasVisibles("reportes-companias", clavesCompanias);

  const contenido = () => {
    if (pestana === "detallado") return <ReporteDetallado superAdmin={superAdmin} verDinero={verDinero} />;
    if (pestana === "personalizada") return <ConsultaPersonalizada superAdmin={superAdmin} verDinero={verDinero} />;
    if (pestana === "cupo" && verMiCupo) return <MiCupo repo={cupoRepo} />;
    if (pestana === "vivo") return <PanelEnVivo repo={repo} alcance={alcance} intervaloMs={intervaloVivoMs} />;
    const cuerpo = (
      <UiStateBoundary status={status} errorMessage={actual?.error || "No se pudo cargar el reporte."} onRetry={reintentar}>
        {vacio || resumen === null ? (
          <EstadoVacio titulo={esPeriodoDeFabrica(aplicado) ? "No hay consultas en los últimos 30 días" : "No hay consultas en el periodo elegido"} mensaje="Cuando las compañías hagan consultas, aquí verás cuántas se hicieron, cuánto se cobró y qué servicios se usan." />
        ) : pestana === "resumen" ? (
          <div className="flex flex-col gap-4">
            <p className={PERIODO}>{rotulo}</p>
            <p className={AYUDA}>
              Cada consulta cuenta una vez, sea exitosa o fallida. El ingreso es lo que pagan las compañías
              {conMargen ? " y el margen es ese ingreso menos lo que cobra el proveedor." : "."}
            </p>
            <div className={METRICAS_GRID_CLS}>
              <TarjetaMetrica etiqueta="Consultas" cifra={formatearNumero(total.consultas)} pie="Exitosas y fallidas juntas" icono="rapido" />
              <TarjetaMetrica
                etiqueta="Tasa de éxito"
                cifra={`${porcentaje(total.exitosas, total.consultas)} %`}
                pie={`${formatearNumero(total.exitosas)} exitosas · ${formatearNumero(total.fallidas)} fallidas`}
                icono="finalizados"
                pendiente={total.fallidas > 0 && porcentaje(total.fallidas, total.consultas) >= 10}
              />
              <TarjetaMetrica etiqueta="Ingreso" cifra={formatearPesos(total.ingreso)} pie="Lo que pagan las compañías" icono="pago" />
              {conMargen ? <TarjetaMetrica etiqueta="Margen" cifra={formatearPesos(margen)} pie="Ingreso menos costo del proveedor" icono="productos" /> : null}
            </div>
            <section aria-labelledby="titulo-por-servicio" className={PANEL}>
              <h2 id="titulo-por-servicio" className={TITULO}>
                ¿Qué servicios se consultan más?
              </h2>
              <p className={AYUDA}>Cada barra es un servicio. El número muestra sus consultas y el porcentaje del total.</p>
              <div className="flex justify-end">
                <SelectorColumnas columnas={OPCIONES_TOTALES} visibles={colServicios.visibles} onCambio={colServicios.setVisibles} contador />
              </div>
              <BarList
                items={resumen.servicios.map((s: FilaServicio) => ({
                  key: s.id,
                  label: s.nombre,
                  value: s.consultas,
                  valueLabel: colServicios.esVisible("consultas") ? cantidad(s, total.consultas) : "",
                  hint: detalle(s, colServicios.visibles) || undefined,
                }))}
                testId="barras-servicio"
              />
              <div className="flex justify-end">
                <Button variant="secondary" onClick={() => descargarExcel(`reporte-servicios-${slugDe(aplicado)}`, "Por servicio", columnasServicio(colServicios.visibles), resumen.servicios)}>
                  Descargar Excel
                </Button>
              </div>
            </section>
            {verDinero && (!superAdmin || aplicado.tenantId) ? <PorUsuario repo={repo} rango={rango} /> : null}
          </div>
        ) : (
          <section aria-labelledby="titulo-por-compania" className={PANEL}>
            <h2 id="titulo-por-compania" className={TITULO}>
              ¿Cuánto consume cada compañía?
            </h2>
            <p className={PERIODO}>{rotulo}</p>
            <p className={AYUDA}>
              Cada barra es una compañía. El número muestra sus consultas y el porcentaje del total. Para ver el cupo que le queda, revisa Clientes habilitados.
            </p>
            <div className="flex justify-end">
              <SelectorColumnas columnas={opcionesCompanias} visibles={colCompanias.visibles} onCambio={colCompanias.setVisibles} contador />
            </div>
            <BarList
              items={resumen.companias.map((c: FilaCompania) => ({
                key: c.id,
                label: c.nombre,
                value: c.consultas,
                valueLabel: colCompanias.esVisible("consultas") ? cantidad(c, total.consultas) : "",
                hint: detalle(c, colCompanias.visibles, ofreceMargen ? c.margen : null) || undefined,
              }))}
              testId="barras-compania"
            />
            <div className="flex justify-end">
              <Button
                variant="secondary"
                onClick={() => descargarExcel(`reporte-companias-${slugDe(aplicado)}`, "Por compañía", columnasCompania(colCompanias.visibles), resumen.companias)}
              >
                Descargar Excel
              </Button>
            </div>
          </section>
        )}
      </UiStateBoundary>
    );
    if (pestana !== "resumen") return cuerpo;
    return (
      <div className="flex flex-col gap-4">
        <form
          aria-label="Periodo del resumen"
          className="flex flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4"
          onSubmit={(e) => {
            e.preventDefault();
            buscar();
          }}
        >
          <div className={`grid gap-3 sm:grid-cols-2 ${superAdmin ? "lg:grid-cols-4" : "lg:grid-cols-3"}`}>
            {superAdmin ? (
              <div className="flex flex-col gap-1">
                <span className={WIZARD_LABEL}>Empresa</span>
                <SearchableSelect label="Empresa" hideLabel options={companias} value={borrador.tenantId} defaultLabel="Todas las empresas" onChange={(v) => setBorrador((b) => ({ ...b, tenantId: v }))} />
              </div>
            ) : null}
            <div className="flex flex-col gap-1">
              <span className={WIZARD_LABEL}>Periodo</span>
              <SearchableSelect label="Periodo" hideLabel options={OPCIONES_PERIODO_RESUMEN} value={borrador.periodo} onChange={(v) => elegirPeriodo(v as PeriodoResumen)} />
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor={`${idPeriodo}-desde`} className={WIZARD_LABEL}>
                Desde
              </label>
              <input id={`${idPeriodo}-desde`} type="date" className={WIZARD_INPUT} value={borrador.desde} max={borrador.hasta || undefined} onChange={(e) => setBorrador((b) => ({ ...b, periodo: "propio", desde: e.target.value }))} />
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor={`${idPeriodo}-hasta`} className={WIZARD_LABEL}>
                Hasta
              </label>
              <input id={`${idPeriodo}-hasta`} type="date" className={WIZARD_INPUT} value={borrador.hasta} min={borrador.desde || undefined} onChange={(e) => setBorrador((b) => ({ ...b, periodo: "propio", hasta: e.target.value }))} />
            </div>
          </div>
          {errorBorrador ? <InlineAlert tone="error">{errorBorrador}</InlineAlert> : null}
          <div className="flex flex-wrap justify-end gap-2">
            <Button variant="secondary" onClick={limpiar}>
              Limpiar
            </Button>
            <Button type="submit" disabled={Boolean(errorBorrador)}>
              Buscar
            </Button>
          </div>
        </form>
        {cuerpo}
      </div>
    );
  };

  return (
    <section aria-labelledby="titulo-reportes" className="flex flex-col gap-4 pb-28">
      <CabeceraModulo
        as="section"
        tituloId="titulo-reportes"
        aria-labelledby="titulo-reportes"
        titulo="Reportes"
        descripcion="Cuántas consultas se hicieron, cuánto se cobró y cómo les fue a las consultas"
        icono="reportes"
      />

      <ReportesTabBar tabs={verMiCupo ? [...PESTANAS, PESTANA_MI_CUPO] : PESTANAS} activeId={pestana} onChange={cambiarPestana} ariaLabel="Secciones del reporte" />

      {contenido()}
    </section>
  );
}
