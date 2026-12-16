import { FlotaVista } from "@/components/flota/FlotaVista";
import { puedeGestionarFlota } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

/** /flota : vehículos de la compañía y sus vencimientos de SOAT y revisión técnico-mecánica. */
export default async function PaginaFlota() {
  return <FlotaVista puedeGestionar={await puedeGestionarFlota()} />;
}
