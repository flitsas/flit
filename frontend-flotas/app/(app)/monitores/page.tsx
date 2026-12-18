import { Suspense } from "react";
import { MonitoresVista } from "@/components/monitores/MonitoresVista";
import { puedeGestionarFlota } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

/** /monitores : consola integral de 6 lentes (Gerencial, Flota 360°, Seguros, RTM, Impuestos, Multas). */
export default async function PaginaMonitores() {
  const puedeGestionar = await puedeGestionarFlota();
  return (
    <Suspense fallback={<p role="status">Cargando monitores…</p>}>
      <MonitoresVista puedeGestionar={puedeGestionar} />
    </Suspense>
  );
}
