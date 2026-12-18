import { AlertasVista } from "@/components/alertas/AlertasVista";
import { puedeGestionarFlota } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

/** /configuracion/alertas : reglas y canales de alertas por frente. */
export default async function PaginaConfiguracionAlertas() {
  return <AlertasVista puedeGestionar={await puedeGestionarFlota()} />;
}
