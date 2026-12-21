import { Suspense } from "react";
import { IndicadoresVista } from "@/components/pesv/IndicadoresVista";
import { puedeGestionarPesv } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

export default async function PaginaIndicadoresPesv() {
  const puedeGestionar = await puedeGestionarPesv();
  return (
    <Suspense fallback={<p role="status">Cargando indicadores PESV…</p>}>
      <IndicadoresVista puedeGestionar={puedeGestionar} />
    </Suspense>
  );
}
