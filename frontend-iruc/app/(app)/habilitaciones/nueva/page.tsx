import { FormularioHabilitacion } from "@/components/habilitaciones/FormularioHabilitacion";
import { SinAccesoAdmin } from "@/components/SinAccesoAdmin";
import { esSuperAdmin } from "@/lib/acceso.server";

/** /habilitaciones/nueva : habilitar un servicio a un cliente (solo Super Admin). */
export default async function PaginaNuevaHabilitacion() {
  if (!(await esSuperAdmin())) return <SinAccesoAdmin />;
  return <FormularioHabilitacion />;
}
