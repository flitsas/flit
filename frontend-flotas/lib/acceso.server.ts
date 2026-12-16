import "server-only";
import { getSession } from "@flit/auth/server";
import { FLOTAS_PRODUCT } from "@/lib/auth.server";

/** ¿Puede la sesión escribir en Flota? (la API vuelve a exigirlo). */
export const puedeGestionarFlota = () => puede("flotas.flota.gestionar");

/** ¿Puede la sesión escribir en Activos y hoja de vida? (la API vuelve a exigirlo). */
export const puedeGestionarActivos = () => puede("flotas.activos.gestionar");

/** ¿Puede la sesión cargar contratos y cambiar el recobro? (la API vuelve a exigirlo). */
export const puedeGestionarContratos = () => puede("flotas.contratos.gestionar");

/** ¿Puede la sesión cargar conductores y asignaciones? (la API vuelve a exigirlo). */
export const puedeGestionarConductores = () => puede("flotas.conductores.gestionar");

/** ¿Puede la sesión registrar el PESV? (la API vuelve a exigirlo). */
export const puedeGestionarPesv = () => puede("flotas.pesv.gestionar");

async function puede(permiso: string): Promise<boolean> {
  const user = await getSession(FLOTAS_PRODUCT);
  return !!user && (user.isSuperAdmin || user.permissions.some((p) => p.toLowerCase() === permiso));
}
