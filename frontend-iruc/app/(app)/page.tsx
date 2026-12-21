import { InicioIruc } from "@/components/InicioIruc";
import { esSuperAdmin, puedeDescargarEcontrato } from "@/lib/acceso.server";

/** / : página de inicio de IRUC; el botón de inicio del shell lleva aquí. */
export default async function PaginaInicio() {
  return <InicioIruc superAdmin={await esSuperAdmin()} puedeDescargarEcontrato={await puedeDescargarEcontrato()} />;
}
