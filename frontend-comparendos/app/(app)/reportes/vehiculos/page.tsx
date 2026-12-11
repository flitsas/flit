"use client";

import { Suspense } from "react";
import { Cargador } from "@flit/ui/Loader";
import { RequiereReportes } from "@/components/reportes/RequiereReportes";
import { VehiculosReporte } from "@/components/reportes/vehiculos/VehiculosReporte";
import { P } from "@/lib/nav";

/** Reportes › Vehículos (Epic #14971, HU #14982): placas por valor, ficha de la placa y conductores reincidentes. */
export default function Page() {
  return (
    <RequiereReportes permiso={P.reportesVer}>
      <Suspense fallback={<Cargador />}>
        <VehiculosReporte />
      </Suspense>
    </RequiereReportes>
  );
}
