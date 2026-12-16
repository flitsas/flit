import "server-only";
import { getSession } from "@flit/auth/server";
import { FLOTAS_PRODUCT } from "@/lib/auth.server";

/** ¿Puede la sesión escribir en Flota? (la API vuelve a exigirlo). */
export async function puedeGestionarFlota(): Promise<boolean> {
  return puede("flotas.flota.gestionar");
}

/** ¿Puede la sesión escribir en Activos y hoja de vida? (la API vuelve a exigirlo). */
export async function puedeGestionarActivos(): Promise<boolean> {
  return puede("flotas.activos.gestionar");
}

async function puede(permiso: string): Promise<boolean> {
  const user = await getSession(FLOTAS_PRODUCT);
  return !!user && (user.isSuperAdmin || user.permissions.some((p) => p.toLowerCase() === permiso));
}
