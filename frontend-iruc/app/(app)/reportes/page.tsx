import { ReportesIruc } from "@/components/reportes/ReportesIruc";
import { accesoReportes } from "@/lib/acceso.server";

/** /reportes : consumo, ingreso y margen, y actividad en vivo (HUs #14860-#14862). El alcance y el dinero los fija el rol. */
export default async function PaginaReportes() {
  const { superAdmin, verDinero } = await accesoReportes();
  return <ReportesIruc alcance={superAdmin ? "todas" : "mi-compania"} verDinero={verDinero} />;
}
