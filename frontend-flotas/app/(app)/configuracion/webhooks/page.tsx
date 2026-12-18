import { IntegracionesVista } from "@/components/integraciones/IntegracionesVista";
import { puedeGestionarFlota } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

/** /configuracion/webhooks : webhooks HMAC-SHA256 e historial de entregas. */
export default async function PaginaConfiguracionWebhooks() {
  return <IntegracionesVista puedeGestionar={await puedeGestionarFlota()} seccion="webhooks" />;
}
