import { EditarServicio } from "@/components/catalogo/EditarServicio";
import { SinAccesoAdmin } from "@/components/SinAccesoAdmin";
import { esSuperAdmin } from "@/lib/acceso.server";

/** /catalogo/[codigo]/editar : edita todos los datos del servicio con los mismos pasos del alta. Solo Super Admin. */
export default async function PaginaEditarServicio({ params }: { params: Promise<{ codigo: string }> }) {
  if (!(await esSuperAdmin())) return <SinAccesoAdmin />;
  const { codigo } = await params;
  return <EditarServicio codigo={codigo} />;
}
