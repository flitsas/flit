"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { Button } from "@flit/ui/Button";
import { csvDesde, descargarCsv, sufijoFecha, type ColumnaCsv } from "@/lib/exportar/csv";
import { formatearNumero, formatearPesos } from "@/lib/formato";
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

/** Columnas de los CSV de las gráficas: cifras sin formato de moneda para que Excel las sume. */
const COLUMNAS_TOTALES = <T extends TotalesFila>(): ColumnaCsv<T>[] => [
  { titulo: "Consultas", valor: (f) => f.consultas },
  { titulo: "Exitosas", valor: (f) => f.exitosas },
  { titulo: "Fallidas", valor: (f) => f.fallidas },
  { titulo: "Ingreso", valor: (f) => f.ingreso },
];
const COLUMNAS_SERVICIO: ColumnaCsv<FilaServicio>[] = [{ titulo: "Servicio", valor: (s) => s.nombre }, ...COLUMNAS_TOTALES<FilaServicio>()];
function columnasCompania(conMargen: boolean): ColumnaCsv<FilaCompania>[] {
  return [
    { titulo: "Compañía", valor: (c) => c.nombre },
    ...COLUMNAS_TOTALES<FilaCompania>(),
    ...(conMargen ? [{ titulo: "Margen", valor: (c: FilaCompania) => c.margen }] : []),
  ];
}

/** Línea de detalle de una fila: éxitos, fallos e ingreso en palabras, sin códigos. */
function detalle(f: TotalesFila): string {
  return `${formatearNumero(f.exitosas)} ${f.exitosas === 1 ? "exitosa" : "exitosas"} · ${formatearNumero(f.fallidas)} ${f.fallidas === 1 ? "fallida" : "fallidas"} · ingreso ${formatearPesos(f.ingreso)}`;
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
  const actual = datos?.clave === clave ? datos : null;
  const resumen = actual?.resumen ?? null;
  const status: UiStatus = !actual ? "loading" : resumen === null ? "error" : "ready";
  const vacio = resumen !== null && resumen.companias.length === 0 && resumen.servicios.length === 0;

  const total = useMemo(() => sumarTotales(resumen?.companias ?? []), [resumen]);
  const conMargen = resumen?.companias.length ? resumen.companias.every((c: FilaCompania) => c.margen !== null) : false;
  const margen = resumen?.companias.reduce((n, c) => n + (c.margen ?? 0), 0) ?? 0;

  const contenido = () => {
    if (pestana === "detallado") return <ReporteDetallado superAdmin={alcance === "todas"} />;
    if (pestana === "personalizada") return <ConsultaPersonalizada superAdmin={alcance === "todas"} />;
    if (pestana === "vivo") return <PanelEnVivo repo={repo} alcance={alcance} intervaloMs={intervaloVivoMs} />;
    return (
      <UiStateBoundary status={status} errorMessage="No se pudo cargar el reporte." onRetry={reintentar}>
        {vacio || resumen === null ? (
          <EstadoVacio titulo="Todavía no hay consultas en el reporte" mensaje="Cuando las compañías hagan consultas, aquí verás cuántas se hicieron, cuánto se cobró y qué servicios se usan." />
        ) : pestana === "resumen" ? (
          <div className="flex flex-col gap-4">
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
              <BarList
                items={resumen.servicios.map((s: FilaServicio) => ({
                  key: s.id,
                  label: s.nombre,
                  value: s.consultas,
                  valueLabel: cantidad(s, total.consultas),
                  hint: detalle(s),
                }))}
                testId="barras-servicio"
              />
              <div className="flex justify-end">
                <Button variant="secondary" onClick={() => descargarCsv(`reporte-servicios-${sufijoFecha()}.csv`, csvDesde(COLUMNAS_SERVICIO, resumen.servicios))}>
                  Exportar CSV
                </Button>
              </div>
            </section>
          </div>
        ) : (
          <section aria-labelledby="titulo-por-compania" className={PANEL}>
            <h2 id="titulo-por-compania" className={TITULO}>
              ¿Cuánto consume cada compañía?
            </h2>
            <p className={AYUDA}>
              Cada barra es una compañía. El número muestra sus consultas y el porcentaje del total. Para ver el cupo que le queda, revisa Clientes habilitados.
            </p>
            <BarList
              items={resumen.companias.map((c: FilaCompania) => ({
                key: c.id,
                label: c.nombre,
                value: c.consultas,
                valueLabel: cantidad(c, total.consultas),
                hint: c.margen === null ? detalle(c) : `${detalle(c)} · margen ${formatearPesos(c.margen)}`,
              }))}
              testId="barras-compania"
            />
            <div className="flex justify-end">
              <Button
                variant="secondary"
                onClick={() => descargarCsv(`reporte-companias-${sufijoFecha()}.csv`, csvDesde(columnasCompania(conMargen), resumen.companias))}
              >
                Exportar CSV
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

      <ReportesTabBar tabs={PESTANAS} activeId={pestana} onChange={setPestana} ariaLabel="Secciones del reporte" />

      {contenido()}
    </section>
  );
}
