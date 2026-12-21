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

/**
 * Quién ve precios, recargas y consumo por usuario en Reportes: el Super Admin y el administrador de la compañía
 * (rol `admin_iruc`). El usuario común no. Decisión de la épica de «gasto, cupo y recargas».
 */
export async function accesoReportes(): Promise<{ superAdmin: boolean; verDinero: boolean }> {
  const usuario = await getSession(IRUC_PRODUCT);
  const superAdmin = Boolean(usuario?.isSuperAdmin);
  const adminCompania = Boolean(usuario?.roles.some((r) => r.code === "admin_iruc"));
  return { superAdmin, verDinero: superAdmin || adminCompania };
}
