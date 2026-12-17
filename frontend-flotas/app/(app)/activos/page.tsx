import { ActivosVista } from "@/components/activos/ActivosVista";
import { puedeGestionarActivos } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

/** /activos : riesgo de cada vehículo de la flota. */
export default async function PaginaActivos() {
  return <ActivosVista puedeGestionar={await puedeGestionarActivos()} />;
}
