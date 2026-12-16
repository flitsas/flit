import { MantenimientosVista } from "@/components/activos/HojaVidaListas";
import { puedeGestionarActivos } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

export default async function PaginaMantenimientos() {
  return <MantenimientosVista puedeGestionar={await puedeGestionarActivos()} />;
}
