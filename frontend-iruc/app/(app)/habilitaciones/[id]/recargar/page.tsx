import { RecargaHabilitacion } from "@/components/habilitaciones/RecargaHabilitacion";
import { SinAccesoAdmin } from "@/components/SinAccesoAdmin";
import { esSuperAdmin } from "@/lib/acceso.server";

/** /habilitaciones/[id]/recargar : recarga del cupo por valor pagado (solo Super Admin). */
export default async function PaginaRecargaHabilitacion({ params }: { params: Promise<{ id: string }> }) {
  if (!(await esSuperAdmin())) return <SinAccesoAdmin />;
  const { id } = await params;
  return <RecargaHabilitacion habilitacionId={id} />;
}
