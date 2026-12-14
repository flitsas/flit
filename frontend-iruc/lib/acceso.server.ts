import "server-only";
import { getSession } from "@flit/auth/server";
import { IRUC_PRODUCT } from "@/lib/auth.server";

/** Solo el Super Admin de FLIT administra el catálogo, las habilitaciones, los avisos y las recargas. */
export async function esSuperAdmin(): Promise<boolean> {
  const usuario = await getSession(IRUC_PRODUCT);
  return Boolean(usuario?.isSuperAdmin);
}

/** Quién puede ver «Integración API»: el Super Admin (todas las compañías) o el admin de IRUC (solo la suya, lectura). Épica #14780. */
export interface AccesoIntegracion {
  superAdmin: boolean;
  companiaId: string;
  companiaNombre: string;
}

export async function accesoIntegracion(): Promise<AccesoIntegracion | null> {
  const usuario = await getSession(IRUC_PRODUCT);
  if (!usuario) return null;
  if (usuario.isSuperAdmin) return { superAdmin: true, companiaId: "", companiaNombre: "" };
  const esAdminIruc = usuario.roles.some((r) => r.code === "admin_iruc");
  if (!esAdminIruc || !usuario.tenant.id) return null;
  return { superAdmin: false, companiaId: usuario.tenant.id, companiaNombre: usuario.tenant.name };
}
