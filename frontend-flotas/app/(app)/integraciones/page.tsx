import { IntegracionesVista } from "@/components/integraciones/IntegracionesVista";
import { puedeGestionarFlota } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

/** /integraciones : consulta externa de comparendos y webhook de avisos. */
export default async function PaginaIntegraciones() {
  return <IntegracionesVista puedeGestionar={await puedeGestionarFlota()} />;
}
