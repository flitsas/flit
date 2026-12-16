import { getSession } from "@flit/auth/server";
import { FlotaVista } from "@/components/flota/FlotaVista";
import { FLOTAS_PRODUCT } from "@/lib/auth.server";

export const dynamic = "force-dynamic";

/** /flota : vehículos de la compañía y sus vencimientos de SOAT y revisión técnico-mecánica. */
export default async function PaginaFlota() {
  const user = await getSession(FLOTAS_PRODUCT);
  const puedeGestionar = !!user && (user.isSuperAdmin || user.permissions.some((p) => p.toLowerCase() === "flotas.flota.gestionar"));
  return <FlotaVista puedeGestionar={puedeGestionar} />;
}
