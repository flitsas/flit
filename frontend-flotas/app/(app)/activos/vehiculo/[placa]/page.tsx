import { Suspense } from "react";
import { FichaVista } from "@/components/activos/FichaVista";
import { puedeGestionarActivos } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

/** /activos/vehiculo/ABC123 : ficha 360° del vehículo con soporte contextual (?tab=&desde=). */
export default async function PaginaFicha({ params }: { params: Promise<{ placa: string }> }) {
  const { placa } = await params;
  const puedeGestionar = await puedeGestionarActivos();
  return (
    <Suspense fallback={<p className="text-sm" aria-busy="true">Cargando ficha 360°…</p>}>
      <FichaVista placa={decodeURIComponent(placa).toUpperCase()} puedeGestionar={puedeGestionar} />
    </Suspense>
  );
}
