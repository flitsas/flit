import { SiniestrosVista } from "@/components/activos/HojaVidaListas";
import { puedeGestionarActivos } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

export default async function PaginaSiniestros() {
  return <SiniestrosVista puedeGestionar={await puedeGestionarActivos()} />;
}
