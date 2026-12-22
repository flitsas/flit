"use client";

import { useState } from "react";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { reportes as reportesPorDefecto } from "@/lib/reportes/api";
import type { ReportesRepositorio } from "@/lib/reportes/repositorio";
import type { AlcanceReporte } from "@/lib/reportes/tipos";
import type { MiCupoRepositorio } from "@/lib/habilitaciones/mi-cupo";
import type { HabilitacionesRepositorio } from "@/lib/habilitaciones/repositorio";
import { visibilidadDe } from "@/lib/reportes/visibilidad";
import { ConsultaPersonalizada, type ConsultaPersonalizadaProps } from "./ConsultaPersonalizada";
import { MiCupo } from "./MiCupo";
import { PanelEnVivo } from "./PanelEnVivo";
import { PorCompania } from "./PorCompania";
import { ReportesTabBar } from "./ReportesTabBar";

const PESTANA_CONSULTAS = { id: "consultas", label: "Consultas" };
const PESTANA_VIVO = { id: "vivo", label: "En vivo" };
/** El detalle por compañía es solo del Super Admin: el resumen y los gráficos viven en el Inicio. */
const PESTANA_COMPANIAS = { id: "companias", label: "Por compañía" };
const PESTANA_MI_CUPO = { id: "cupo", label: "Mi cupo" };

/**
 * Reportes de consumo, ingreso y margen. El alcance lo decide el servidor según el rol: el Super Admin ve todas las
 * compañías y el cliente solo la suya (HUs #14860 y #14861). Abre en «Consultas»; el resumen por periodo está en el Inicio.
 */
export function ReportesIruc({
  repo = reportesPorDefecto,
  intervaloVivoMs,
  alcance = "todas",
  verDinero: verDineroProp,
  cupoRepo,
  empresas,
  consultas,
}: {
  repo?: ReportesRepositorio;
  intervaloVivoMs?: number;
  alcance?: AlcanceReporte;
  /** Precios, recargas y consumo por usuario: Super Admin y administrador de la compañía. Por defecto, el Super Admin. */
  verDinero?: boolean;
  cupoRepo?: MiCupoRepositorio;
  empresas?: Pick<HabilitacionesRepositorio, "clientes">;
  /** Repositorios de la pestaña «Consultas» (por defecto, los reales). */
  consultas?: Omit<ConsultaPersonalizadaProps, "superAdmin" | "verDinero" | "empresas">;
}) {
  const { superAdmin, verDinero, verMiCupo } = visibilidadDe(alcance, verDineroProp);
  const pestanas = [PESTANA_CONSULTAS, PESTANA_VIVO, ...(superAdmin ? [PESTANA_COMPANIAS] : []), ...(verMiCupo ? [PESTANA_MI_CUPO] : [])];
  // Abre en la primera pestaña que el rol ve: «Consultas».
  const [pestana, setPestana] = useState(pestanas[0].id);

  const contenido = () => {
    if (pestana === "vivo") return <PanelEnVivo repo={repo} alcance={alcance} intervaloMs={intervaloVivoMs} />;
    if (pestana === "companias" && superAdmin) return <PorCompania repo={repo} />;
    if (pestana === "cupo" && verMiCupo) return <MiCupo repo={cupoRepo} />;
    return <ConsultaPersonalizada superAdmin={superAdmin} verDinero={verDinero} empresas={empresas} {...consultas} />;
  };

  return (
    <section aria-labelledby="titulo-reportes" className="flex flex-col gap-4 pb-28">
      <CabeceraModulo
        as="section"
        tituloId="titulo-reportes"
        aria-labelledby="titulo-reportes"
        titulo="Reportes"
        descripcion="Consulta, filtra y exporta lo que se consultó, lo que se cobró y cómo les fue"
        icono="reportes"
      />

      <ReportesTabBar tabs={pestanas} activeId={pestana} onChange={setPestana} ariaLabel="Secciones del reporte" />

      {contenido()}
    </section>
  );
}
