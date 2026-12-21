"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { Button } from "@flit/ui/Button";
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
import { BarList } from "./BarList";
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
}: {
  repo?: ReportesRepositorio;
  intervaloVivoMs?: number;
  alcance?: AlcanceReporte;
}) {
  const [pestana, setPestana] = useState("resumen");
  const [datos, setDatos] = useState<{ clave: string; resumen: ResumenReporte | null } | null>(null);
  const [intento, setIntento] = useState(0);
  const clave = `${alcance}|${intento}`;

  useEffect(() => {
    let vigente = true;
    repo
      .resumen(alcance)
      .then((r) => vigente && setDatos({ clave, resumen: r }))
      .catch(() => vigente && setDatos({ clave, resumen: null }));
    return () => {
      vigente = false;
    };
  }, [repo, alcance, clave]);

  const reintentar = useCallback(() => setIntento((n) => n + 1), []);
  // Al entrar a Resumen o Por compañía se piden los datos otra vez: pudo haber consultas desde la última lectura.
  const cambiarPestana = (id: string) => {
    if (id !== pestana && (id === "resumen" || id === "companias")) reintentar();
    setPestana(id);
  };
  const actual = datos?.clave === clave ? datos : null;
  const resumen = actual?.resumen ?? null;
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
    if (pestana === "detallado") return <ReporteDetallado superAdmin={alcance === "todas"} />;
    if (pestana === "personalizada") return <ConsultaPersonalizada superAdmin={alcance === "todas"} />;
    if (pestana === "vivo") return <PanelEnVivo repo={repo} alcance={alcance} intervaloMs={intervaloVivoMs} />;
    return (
      <UiStateBoundary status={status} errorMessage="No se pudo cargar el reporte." onRetry={reintentar}>
        {vacio || resumen === null ? (
          <EstadoVacio titulo="No hay consultas en los últimos 30 días" mensaje="Cuando las compañías hagan consultas, aquí verás cuántas se hicieron, cuánto se cobró y qué servicios se usan." />
        ) : pestana === "resumen" ? (
          <div className="flex flex-col gap-4">
            <p className={PERIODO}>{PERIODO_REPORTE}</p>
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
                <Button variant="secondary" onClick={() => descargarExcel("reporte-servicios-ultimos-30-dias", "Por servicio", columnasServicio(colServicios.visibles), resumen.servicios)}>
                  Descargar Excel
                </Button>
              </div>
            </section>
          </div>
        ) : (
          <section aria-labelledby="titulo-por-compania" className={PANEL}>
            <h2 id="titulo-por-compania" className={TITULO}>
              ¿Cuánto consume cada compañía?
            </h2>
            <p className={PERIODO}>{PERIODO_REPORTE}</p>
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
                onClick={() => descargarExcel("reporte-companias-ultimos-30-dias", "Por compañía", columnasCompania(colCompanias.visibles), resumen.companias)}
              >
                Descargar Excel
              </Button>
            </div>
          </section>
        )}
      </UiStateBoundary>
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

      <ReportesTabBar tabs={PESTANAS} activeId={pestana} onChange={cambiarPestana} ariaLabel="Secciones del reporte" />

      {contenido()}
    </section>
  );
}
