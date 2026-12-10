import { ListadoCatalogo } from "@/components/catalogo/ListadoCatalogo";
import { SinAccesoAdmin } from "@/components/SinAccesoAdmin";
import { esSuperAdmin } from "@/lib/acceso.server";

/** /catalogo : listado y filtros del catálogo de servicios (HU #14840). Solo Super Admin. */
export default async function PaginaCatalogo() {
  if (!(await esSuperAdmin())) return <SinAccesoAdmin />;
  return <ListadoCatalogo />;
}
