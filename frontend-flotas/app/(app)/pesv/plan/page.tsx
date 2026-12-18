import { Suspense } from "react";
import { PlanVista } from "@/components/pesv/PlanVista";
import { puedeGestionarPesv } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

export default async function PaginaPlanPesv() {
  const puedeGestionar = await puedeGestionarPesv();
  return (
    <Suspense fallback={<p role="status">Cargando plan PESV…</p>}>
      <PlanVista puedeGestionar={puedeGestionar} />
    </Suspense>
  );
}
