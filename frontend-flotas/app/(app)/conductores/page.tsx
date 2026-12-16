import { ConductoresVista } from "@/components/conductores/ConductoresVista";
import { puedeGestionarConductores } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

export default async function PaginaConductores() {
  return <ConductoresVista puedeGestionar={await puedeGestionarConductores()} />;
}
