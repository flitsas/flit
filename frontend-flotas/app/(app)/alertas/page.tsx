import { AlertasVista } from "@/components/alertas/AlertasVista";
import { puedeGestionarFlota } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

/** /alertas : correos que reciben el resumen diario de SOAT y revisiones vencidas o por vencer. */
export default async function PaginaAlertas() {
  return <AlertasVista puedeGestionar={await puedeGestionarFlota()} />;
}
