import { IntegracionIruc } from "@/components/integracion/IntegracionIruc";
import { SinAccesoAdmin } from "@/components/SinAccesoAdmin";
import { accesoIntegracion } from "@/lib/acceso.server";

/** /integracion : clientes de API de IRUC. Super Admin (todas las compañías) o admin de IRUC (solo la suya, lectura). Épica #14780. */
export default async function PaginaIntegracion() {
  const acceso = await accesoIntegracion();
  if (!acceso) return <SinAccesoAdmin />;
  return (
    <IntegracionIruc
      superAdmin={acceso.superAdmin}
      companiaFija={acceso.superAdmin ? null : { id: acceso.companiaId, nombre: acceso.companiaNombre }}
    />
  );
}
