"use client";

import { useCallback, useEffect, useState } from "react";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { SelectorSegmentado } from "@flit/ui/SelectorSegmentado";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { formatearNumero, formatearPesos } from "@/lib/formato";
import { reportes as reportesPorDefecto } from "@/lib/reportes/muestra";
import type { ReportesRepositorio } from "@/lib/reportes/repositorio";
import type { AlcanceReporte, ResumenReporte } from "@/lib/reportes/tipos";
import { BarList } from "./BarList";
import { PanelEnVivo } from "./PanelEnVivo";
import { ReportesTabBar } from "./ReportesTabBar";

const PESTANAS = [
  { id: "resumen", label: "Resumen" },
  { id: "companias", label: "Por compañía" },
  { id: "vivo", label: "En vivo" },
];

const ALCANCES = [
  { valor: "todas" as const, label: "Super Admin: todas" },
  { valor: "mi-compania" as const, label: "Cliente: mi compañía" },
];

/**
 * Reportes de consumo, ingreso y margen. El selector de alcance es SOLO para pruebas de las dos vistas: la restricción
 * real (Super Admin ve todas, el cliente solo la suya) la aplica el backend según el rol (HUs #14860 y #14861).
 */
export function ReportesIruc({ repo = reportesPorDefecto, intervaloVivoMs }: { repo?: ReportesRepositorio; intervaloVivoMs?: number }) {
  const [alcance, setAlcance] = useState<AlcanceReporte>("todas");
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

  const consultas = resumen?.companias.reduce((n, c) => n + c.consultas, 0) ?? 0;
  const ingreso = resumen?.companias.reduce((n, c) => n + c.ingreso, 0) ?? 0;
  const conMargen = resumen?.companias.every((c) => c.margen !== null) ?? false;
  const margen = resumen?.companias.reduce((n, c) => n + (c.margen ?? 0), 0) ?? 0;

  return (
    <section aria-labelledby="titulo-reportes" className="flex flex-col gap-4">
      <CabeceraModulo
        as="section"
        tituloId="titulo-reportes"
        aria-labelledby="titulo-reportes"
        titulo="Reportes"
        descripcion="Consumo, ingreso y margen de los servicios de consulta"
        icono="reportes"
        acciones={<SelectorSegmentado etiqueta="Alcance del reporte (solo pruebas)" opciones={ALCANCES} valor={alcance} onCambio={setAlcance} />}
      />

      <ReportesTabBar tabs={PESTANAS} activeId={pestana} onChange={setPestana} ariaLabel="Secciones del reporte" />

      {pestana === "vivo" ? (
        <PanelEnVivo repo={repo} alcance={alcance} intervaloMs={intervaloVivoMs} />
      ) : (
        <UiStateBoundary status={status} errorMessage="No se pudo cargar el reporte." onRetry={reintentar}>
          {vacio || resumen === null ? (
            <EstadoVacio titulo="Sin datos para el reporte" mensaje="Todavía no hay consultas registradas en el periodo." />
          ) : pestana === "resumen" ? (
            <div className="flex flex-col gap-4">
              <div className={METRICAS_GRID_CLS}>
                <TarjetaMetrica etiqueta="Consultas" cifra={formatearNumero(consultas)} icono="rapido" />
                <TarjetaMetrica etiqueta="Ingreso" cifra={formatearPesos(ingreso)} icono="pago" />
                {conMargen ? <TarjetaMetrica etiqueta="Margen" cifra={formatearPesos(margen)} icono="productos" /> : null}
              </div>
              <section aria-labelledby="titulo-por-servicio" className="flex flex-col gap-2">
                <h2 id="titulo-por-servicio" className="text-base font-semibold text-[color:var(--di-text-primary)]">
                  Consultas por servicio
                </h2>
                <BarList items={resumen.servicios.map((s) => ({ key: s.id, label: s.nombre, value: s.consultas }))} testId="barras-servicio" />
              </section>
            </div>
          ) : (
            <section aria-labelledby="titulo-por-compania" className="flex flex-col gap-2">
              <h2 id="titulo-por-compania" className="text-base font-semibold text-[color:var(--di-text-primary)]">
                Consultas por compañía
              </h2>
              <BarList
                items={resumen.companias.map((c) => ({
                  key: c.id,
                  label: c.nombre,
                  value: c.consultas,
                  hint: c.margen === null ? `Ingreso ${formatearPesos(c.ingreso)}` : `Ingreso ${formatearPesos(c.ingreso)} · Margen ${formatearPesos(c.margen)}`,
                }))}
                testId="barras-compania"
              />
            </section>
          )}
        </UiStateBoundary>
      )}
    </section>
  );
}
