import { ConciliacionVista } from "@/components/activos/ConciliacionVista";
import { puedeGestionarActivos } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

/** /activos/conciliacion : conciliación masiva del inventario de activos. */
export default async function PaginaConciliacion() {
  return <ConciliacionVista puedeGestionar={await puedeGestionarActivos()} />;
}
