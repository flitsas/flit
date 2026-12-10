import { ConsultaRapida } from "@/components/consulta/ConsultaRapida";
import { esSuperAdmin } from "@/lib/acceso.server";

/** /consulta : HU #14858. La compañía consulta sus servicios; el Super Admin prueba los servicios de su catálogo (modo prueba). */
export default async function PaginaConsultaRapida() {
  const superAdmin = await esSuperAdmin();
  return <ConsultaRapida modoPrueba={superAdmin} />;
}
