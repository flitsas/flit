import { PlanVista } from "@/components/pesv/PlanVista";
import { puedeGestionarPesv } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

export default async function PaginaPlanPesv() {
  return <PlanVista puedeGestionar={await puedeGestionarPesv()} />;
}
