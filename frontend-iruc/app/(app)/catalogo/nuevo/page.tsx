import { WizardServicio } from "@/components/catalogo/WizardServicio";
import { SinAccesoAdmin } from "@/components/SinAccesoAdmin";
import { esSuperAdmin } from "@/lib/acceso.server";

/** /catalogo/nuevo : wizard de alta de un servicio (HU #14841). Solo Super Admin. */
export default async function PaginaNuevoServicio() {
  if (!(await esSuperAdmin())) return <SinAccesoAdmin />;
  return <WizardServicio />;
}
