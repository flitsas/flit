import { IndicadoresVista } from "@/components/pesv/IndicadoresVista";
import { puedeGestionarPesv } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

export default async function PaginaIndicadoresPesv() {
  return <IndicadoresVista puedeGestionar={await puedeGestionarPesv()} />;
}
