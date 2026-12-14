import { PlantillaAvisos } from "@/components/avisos/PlantillaAvisos";
import { SinAccesoAdmin } from "@/components/SinAccesoAdmin";
import { esSuperAdmin } from "@/lib/acceso.server";

/** /avisos : plantilla de avisos de cupo con variables y vista previa (HU #14852). Solo Super Admin. */
export default async function PaginaAvisos() {
  if (!(await esSuperAdmin())) return <SinAccesoAdmin />;
  return <PlantillaAvisos />;
}
