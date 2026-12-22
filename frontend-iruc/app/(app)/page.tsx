import { InicioIruc } from "@/components/InicioIruc";
import { accesoReportes } from "@/lib/acceso.server";

/** / : página de inicio de IRUC; el botón de inicio del shell lleva aquí. `?vista=` elige la pestaña. */
export default async function PaginaInicio({ searchParams }: { searchParams: Promise<{ vista?: string }> }) {
  const [{ superAdmin, verDinero }, { vista }] = await Promise.all([accesoReportes(), searchParams]);
  return <InicioIruc superAdmin={superAdmin} verDinero={verDinero} vistaInicial={vista} />;
}
