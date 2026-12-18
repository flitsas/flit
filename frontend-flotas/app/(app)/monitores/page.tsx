import { MonitoresVista } from "@/components/monitores/MonitoresVista";

export const dynamic = "force-dynamic";

/** /monitores : resumen, SOAT, revisión, comparendos e impuesto de toda la flota. */
export default function PaginaMonitores() {
  return <MonitoresVista />;
}
