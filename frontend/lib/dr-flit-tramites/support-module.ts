// Épica #12718 — módulo afectado del caso de soporte en Trámites (picklist de soporte). Se movió del núcleo
// de DR. FLIT (Épica #14791): cada producto sabe qué módulos tiene.
/**
 * Módulo afectado a partir del módulo activo del Shell (`routeScope = "{pathname}|{módulo}"`). Mejor
 * esfuerzo con los valores del picklist de soporte; sin coincidencia va `null` y el backend aplica su
 * default configurado.
 */
const MODULE_BY_SCOPE: Record<string, string> = {
  validaciones: "Validación de Identidad",
  reportes: "Reportes",
  usuarios: "Usuarios",
  "log-qx": "Qx",
  "admin-quipux": "Qx",
};

export function resolveAffectedModule(routeScope: string | null | undefined): string | null {
  if (!routeScope) return null;
  const [pathname = "", active = ""] = routeScope.split("|");
  const byModule = MODULE_BY_SCOPE[active];
  if (byModule) return byModule;
  if (active.startsWith("admin-") || pathname.startsWith("/admin") || pathname.startsWith("/superadmin"))
    return "Administradores";
  return null;
}

