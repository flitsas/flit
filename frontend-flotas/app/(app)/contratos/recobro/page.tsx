import { RecobroVista } from "@/components/contratos/ContratosVistas";
import { puedeGestionarContratos } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

export default async function PaginaRecobro() {
  return <RecobroVista puedeGestionar={await puedeGestionarContratos()} />;
}
