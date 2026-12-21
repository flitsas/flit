import { ConfiguracionNitsVista } from "@/components/configuracion/ConfiguracionNitsVista";
import { puedeGestionarFlota } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

export default async function PaginaConfiguracionNits() {
  const puedeGestionar = await puedeGestionarFlota();
  return <ConfiguracionNitsVista puedeGestionar={puedeGestionar} />;
}
