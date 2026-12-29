"use client";

import { Suspense } from "react";
import { Cargador } from "@flit/ui/Loader";
import { Requiere } from "@/components/Pantalla";
import { SeguimientoDiario } from "@/components/reportes/seguimiento/SeguimientoDiario";

/** Reportes › Seguimiento diario (épica #15278): solo SuperAdmin. La API exige además `PoliticaSuperAdmin`. */
export default function Page() {
  return (
    <Requiere superAdmin>
      <Suspense fallback={<Cargador />}>
        <SeguimientoDiario />
      </Suspense>
    </Requiere>
  );
}
