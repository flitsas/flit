import { ContratosVista } from "@/components/contratos/ContratosVistas";
import { puedeGestionarContratos } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

export default async function PaginaContratos() {
  return <ContratosVista puedeGestionar={await puedeGestionarContratos()} />;
}
