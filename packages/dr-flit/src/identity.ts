/**
 * Épica #14791 — identidad de DR. FLIT a partir del `user` que baja de los layouts de la suite. Solo para la
 * interfaz (saludo, menú, prellenado): el backend decide con el token. El paquete no lee tokens.
 */
import type { DrFlitIdentity, DrFlitProductCode, DrFlitRole } from "./contracts";

export interface DrFlitSuiteUser {
  email?: string | null;
  tenantId?: string | null;
  tenantName?: string | null;
  displayName?: string | null;
  /** `TRANSIT_OFFICE` en un organismo de tránsito. */
  entityType?: string | null;
  roles?: readonly string[] | null;
  isSuperAdmin?: boolean | null;
}

/** Misma precedencia que Trámites: superadmin > ot_admin > admin_company > gestor. */
export function roleFromSuiteUser(user: DrFlitSuiteUser): DrFlitRole {
  if (user.isSuperAdmin) return "superadmin";
  const roles = (user.roles ?? []).map((r) => r.toLowerCase().replace(/[\s_-]/g, ""));
  if (roles.includes("otadmin") || user.entityType?.toUpperCase() === "TRANSIT_OFFICE") return "ot_admin";
  if (roles.includes("admincompany")) return "admin_company";
  return "gestor";
}

/** SuperAdmin sin compañía activa: el backend usa la de FLIT del token (contrato §1.3). */
export function identityFromSuiteUser(product: DrFlitProductCode, user: DrFlitSuiteUser): DrFlitIdentity {
  const superadmin = Boolean(user.isSuperAdmin);
  return {
    product,
    role: roleFromSuiteUser(user),
    tenantId: superadmin ? null : (user.tenantId ?? null),
    tenantName: superadmin ? null : (user.tenantName ?? null),
    displayName: user.displayName?.trim() || null,
    email: user.email?.trim() || null,
  };
}
