import { ListadoHabilitaciones } from "@/components/habilitaciones/ListadoHabilitaciones";
import { SinAccesoAdmin } from "@/components/SinAccesoAdmin";
import { esSuperAdmin } from "@/lib/acceso.server";

/** /habilitaciones : clientes habilitados, cupo, estado y recargas (solo Super Admin). */
export default async function PaginaHabilitaciones() {
  if (!(await esSuperAdmin())) return <SinAccesoAdmin />;
  return <ListadoHabilitaciones />;
}
