import { TableroVista } from "@/components/pesv/TableroVista";
import { puedeGestionarPesv } from "@/lib/acceso.server";

export const dynamic = "force-dynamic";

export default async function PaginaPesv() {
  return <TableroVista puedeGestionar={await puedeGestionarPesv()} />;
}
