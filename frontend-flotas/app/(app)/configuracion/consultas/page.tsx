import { IntegracionesVista } from "@/components/integraciones/IntegracionesVista";
import { puedeGestionarFlota } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

/** /configuracion/consultas : consultas externas en modo Solo Flotas (comparendos e impuesto). */
export default async function PaginaConfiguracionConsultas() {
  return <IntegracionesVista puedeGestionar={await puedeGestionarFlota()} seccion="consultas" />;
}
