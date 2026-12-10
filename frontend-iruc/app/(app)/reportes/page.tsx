import { ReportesIruc } from "@/components/reportes/ReportesIruc";
import { esSuperAdmin } from "@/lib/acceso.server";

/** /reportes : consumo, ingreso y margen, y actividad en vivo (HUs #14860-#14862). El alcance lo fija el rol. */
export default async function PaginaReportes() {
  const superAdmin = await esSuperAdmin();
  return <ReportesIruc alcance={superAdmin ? "todas" : "mi-compania"} />;
}
