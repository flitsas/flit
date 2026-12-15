// Decodificación de JWT en el borde (Edge) y en cliente — SIN verificar la firma.
// El gate de UI (middleware) solo necesita leer claims; la API valida la firma
// criptográficamente (HU #10194, AC6). No confiar en esto para autorización real.

/** Item del claim `roles` (HU #10506): un objeto `{id, code}` por cada rol activo del usuario. */
export interface JwtRoleClaim {
  id?: string;
  code?: string;
}

export interface JwtPayload {
  sub?: string;
  role?: string;
  role_code?: string;
  /** Catálogo global multi-rol (HU #10506) — array de objetos, no de strings. */
  roles?: JwtRoleClaim[];
  permissions?: string[];
  tenant_id?: string;
  tenant_name?: string;
  /** HU #12345 — cabeza de grupo (CONCESION | MARCA_BLANCA). JWT JSON boolean o string. */
  is_group_parent?: boolean | string;
  /** HU #12351 — tenant padre cuando el usuario opera un cliente hijo. */
  parent_tenant_id?: string;
  tenant_type?: string;
  /** HU #10616 — tipo de entidad del tenant: "COMPANY" | "TRANSIT_OFFICE". */
  entity_type?: string;
  role_id?: string;
  exp?: number;
  [key: string]: unknown;
}

/** Nombre de la cookie que transporta el JWT al borde (legible por middleware). */
export const TOKEN_COOKIE = "flit_token";

/** Clave de localStorage de respaldo para el JWT en cliente. */
export const TOKEN_STORAGE_KEY = "flit:jwt";

/** Rol requerido para la consola de administración global. */
export const SUPER_ADMIN_ROLE = "SuperAdmin";

/** Rol requerido para administración de empresa. */
export const ADMIN_COMPANY_ROLE = "AdminCompany";

/** Rol requerido para la consola OT (HU #10218). */
export const OT_ADMIN_ROLE = "ot_admin";

/** Rol de la persona de caja del organismo: solo cobra en el módulo Caja. */
export const OT_CAJA_ROLE = "ot_caja";

/** Valor de `entity_type` que identifica a un tenant organismo de tránsito. */
export const TRANSIT_OFFICE_ENTITY_TYPE = "TRANSIT_OFFICE";

/**
 * Decodifica el payload (segunda parte) de un JWT base64url. Devuelve `null` si
 * el token es vacío, malformado o no es JSON válido. Tolerante a entornos sin
 * `atob` (Node) usando `Buffer` como respaldo.
 */
export function decodeJwtPayload(token: string | null | undefined): JwtPayload | null {
  if (!token) {
    return null;
  }

  const segments = token.split(".");
  if (segments.length < 2) {
    return null;
  }

  try {
    const json = base64UrlDecode(segments[1]);
    const payload = JSON.parse(json) as JwtPayload;
    return typeof payload === "object" && payload !== null ? payload : null;
  } catch {
    return null;
  }
}

/**
 * Indica si el payload contiene el rol SuperAdmin (comparación case-insensitive
 * sobre `role` o el arreglo `roles`).
 */
export function isSuperAdmin(payload: JwtPayload | null): boolean {
  if (!payload) {
    return false;
  }

  const target = SUPER_ADMIN_ROLE.toLowerCase();
  if (typeof payload.role_code === "string" && payload.role_code.toLowerCase() === target) {
    return true;
  }
  if (typeof payload.role === "string" && payload.role.toLowerCase() === target) {
    return true;
  }
  return (
    Array.isArray(payload.roles) &&
    payload.roles.some((r) => typeof r?.code === "string" && r.code.toLowerCase() === target)
  );
}

/**
 * Indica si el payload contiene el rol AdminCompany (comparación case-insensitive
 * sobre `role`/`role_code` o el arreglo `roles`, para usuarios multi-rol — HU #10506).
 */
export function isAdminCompany(payload: JwtPayload | null): boolean {
  if (!payload) {
    return false;
  }

  const target = ADMIN_COMPANY_ROLE.toLowerCase();
  if (typeof payload.role_code === "string" && payload.role_code.toLowerCase() === target) {
    return true;
  }
  if (typeof payload.role === "string" && payload.role.toLowerCase() === target) {
    return true;
  }
  return (
    Array.isArray(payload.roles) &&
    payload.roles.some((r) => typeof r?.code === "string" && r.code.toLowerCase() === target)
  );
}

/**
 * Indica si el payload tiene el rol `code` (comparación case-insensitive sobre `role`, `role_code` o el
 * arreglo `roles`). Base de los requisitos de rol de la tabla de acceso (`lib/nav/module-access.ts`, ADR-0074).
 */
export function hasRoleCode(payload: JwtPayload | null, code: string): boolean {
  if (!payload) {
    return false;
  }

  const target = code.toLowerCase();
  if (typeof payload.role_code === "string" && payload.role_code.toLowerCase() === target) {
    return true;
  }
  if (typeof payload.role === "string" && payload.role.toLowerCase() === target) {
    return true;
  }
  return (
    Array.isArray(payload.roles) &&
    payload.roles.some((r) => typeof r?.code === "string" && r.code.toLowerCase() === target)
  );
}

/** Slug del permiso que gobierna el módulo LOG QX (HU #10794/#10795). */
export const LOG_QX_READ_PERMISSION = "logqx.read";

/**
 * Indica si el payload contiene un slug de permiso en el claim `permissions`
 * (array de strings; comparación case-insensitive). El JWT es la fuente de verdad
 * de permisos en runtime — no confiar para autorización real (la API valida).
 */
export function hasPermission(payload: JwtPayload | null, slug: string): boolean {
  if (!payload || !Array.isArray(payload.permissions)) {
    return false;
  }
  const target = slug.toLowerCase();
  return payload.permissions.some(
    (p) => typeof p === "string" && p.toLowerCase() === target,
  );
}

/**
 * HU #12711 — puede leer el listado de validaciones de identidad del Dashboard: misma regla que la API
 * (`RequireIdentityModuleOrDashboard`): SuperAdmin, o `validaciones.read` / `validaciones.manage` /
 * `dashboard.read` en un usuario que NO sea de un organismo de tránsito (la API los rechaza aunque
 * tengan el permiso). Solo decide qué se muestra; la autorización real la hace la API.
 */
export function canReadIdentityDashboard(payload: JwtPayload | null): boolean {
  if (isSuperAdmin(payload)) return true;
  if (!payload || payload.entity_type === "TRANSIT_OFFICE") return false;
  return ["validaciones.read", "validaciones.manage", "dashboard.read"].some((slug) =>
    hasPermission(payload, slug),
  );
}

/**
 * Puede leer el LOG QX (HU #10795): tiene el permiso `logqx.read` o es SuperAdmin
 * (bypass total, igual que el gate del backend en `PermissionAuthorizationHandler`).
 */
export function canReadLogQx(payload: JwtPayload | null): boolean {
  return isSuperAdmin(payload) || hasPermission(payload, LOG_QX_READ_PERMISSION);
}

/**
 * Permiso histórico del submódulo de observabilidad ICT (HU10893). Desde el Bug #13445 ya NO abre Log ICT en la
 * interfaz (es solo del SuperAdmin); se conserva porque el backend lo sigue emitiendo.
 */
export const ICT_LOGS_READ_PERMISSION = "ict.logs.read";

/** Permiso de lectura de Trazabilidad ICT (Bug #13445, D10): lo tiene el Admin Company. */
export const ICT_TRAZABILIDAD_READ_PERMISSION = "ict.trazabilidad.read";

/** Permiso de lectura de Reportes ICT (Bug #13445, D10/D12): lo tiene el Admin Company. */
export const ICT_REPORTES_READ_PERMISSION = "ict.reportes.read";

/**
 * Puede ver Log ICT (logs técnicos/alertas de Integración con Terceros): **solo SuperAdmin FLIT** (Bug #13445, D10).
 * Tener `ict.logs.read` ya no basta.
 */
export function canReadIctLogs(payload: JwtPayload | null): boolean {
  return isSuperAdmin(payload);
}

/** Puede ver Trazabilidad ICT: permiso `ict.trazabilidad.read` o SuperAdmin (Bug #13445). */
export function canReadIctTrazabilidad(payload: JwtPayload | null): boolean {
  return isSuperAdmin(payload) || hasPermission(payload, ICT_TRAZABILIDAD_READ_PERMISSION);
}

/** Puede ver Reportes ICT: permiso `ict.reportes.read` o SuperAdmin (Bug #13445). */
export function canReadIctReportes(payload: JwtPayload | null): boolean {
  return isSuperAdmin(payload) || hasPermission(payload, ICT_REPORTES_READ_PERMISSION);
}

/** Permiso para administrar (CRUD) los clientes de integración ICT (ronda 2, Feature #10888). */
export const ICT_CLIENTS_MANAGE_PERMISSION = "ict.clients.manage";

/** Puede administrar los clientes ICT (submódulo de Usuarios y Roles): permiso `ict.clients.manage` o SuperAdmin. */
export function canManageIctClients(payload: JwtPayload | null): boolean {
  return isSuperAdmin(payload) || hasPermission(payload, ICT_CLIENTS_MANAGE_PERMISSION);
}

/** Permiso de lectura del módulo "Generación documental" (Feature #12201). */
export const GENERACION_DOCUMENTAL_READ_PERMISSION = "generacion-documental.read";

/**
 * Puede entrar al módulo de generación documental: permiso `generacion-documental.read` o
 * SuperAdmin (bypass total, igual que el gate del backend). Se usa en el borde
 * (middleware) para no redirigir a /403 a un AdminCompany que sí tiene el módulo; la
 * visibilidad del dock y el gate de la página se resuelven por módulos accesibles.
 */
export function canReadGeneracionDocumental(payload: JwtPayload | null): boolean {
  return isSuperAdmin(payload) || hasPermission(payload, GENERACION_DOCUMENTAL_READ_PERMISSION);
}

/** Permiso de la descarga masiva de consolidados (épica #13216, HU #13380). */
export const CONSOLIDADO_MASIVO_DOWNLOAD_PERMISSION = "consolidado-masivo.download";

/**
 * Puede seleccionar trámites para la descarga masiva de consolidados: permiso
 * `consolidado-masivo.download` o SuperAdmin. Sin él no se pintan casillas ni barra de selección
 * (HU #13380, AC6). Solo decide qué se muestra; la autorización real la hace la API.
 */
export function canDescargarConsolidadosMasivo(payload: JwtPayload | null): boolean {
  return isSuperAdmin(payload) || hasPermission(payload, CONSOLIDADO_MASIVO_DOWNLOAD_PERMISSION);
}

/** Permiso para administrar la configuración global de Confirmación RUNT (Feature #12276, HU #12313). */
export const RUNT_CONFIRMATION_SETTINGS_MANAGE_PERMISSION = "runt_confirmation.settings.manage";

/** Permiso para leer el historial interno de Confirmación RUNT (Feature #12276, HU #12313). */
export const RUNT_CONFIRMATION_HISTORY_READ_PERMISSION = "runt_confirmation.history.read";

/**
 * Puede administrar la configuración de Confirmación RUNT (pestaña Configuración): permiso
 * `runt_confirmation.settings.manage` o SuperAdmin (bypass total, igual que el backend).
 */
export function canManageRuntConfirmation(payload: JwtPayload | null): boolean {
  return isSuperAdmin(payload) || hasPermission(payload, RUNT_CONFIRMATION_SETTINGS_MANAGE_PERMISSION);
}

/**
 * Puede ver el historial de Confirmación RUNT (pestaña Historial): permiso
 * `runt_confirmation.history.read` o SuperAdmin.
 */
export function canReadRuntConfirmationHistory(payload: JwtPayload | null): boolean {
  return isSuperAdmin(payload) || hasPermission(payload, RUNT_CONFIRMATION_HISTORY_READ_PERMISSION);
}

/**
 * Puede entrar al submódulo Plataforma → Confirmación RUNT: basta UNO de los dos permisos. Los dos
 * slugs son independientes a propósito (un rol puede recibir el historial sin la configuración), así
 * que la entrada de menú y el gate de borde se abren con cualquiera y cada pestaña se gatea aparte.
 */
export function canAccessRuntConfirmation(payload: JwtPayload | null): boolean {
  return canManageRuntConfirmation(payload) || canReadRuntConfirmationHistory(payload);
}

/**
 * Puede administrar (listar/crear/editar/eliminar) banners promocionales: SOLO el Super Admin FLIT
 * (HU #13438/#13439, Épica #12750). Ningún otro rol puede tenerlo, ni siquiera con el permiso
 * `banners.manage` en el token: el backend exige el rol (`SuperAdminPolicy`), no el permiso.
 */
export function canManageBanners(payload: JwtPayload | null): boolean {
  return isSuperAdmin(payload);
}

/** Permiso de reset administrativo de contraseña en el propio tenant (HU #10170). */
export const RESET_PASSWORD_PERMISSION = "security.users.reset_password";

/**
 * Puede restablecer contraseñas de usuarios del tenant: SuperAdmin (global), AdminCompany
 * (mismo tenant en API) o el permiso `security.users.reset_password`.
 */
export function canAdminResetPassword(payload: JwtPayload | null): boolean {
  return (
    isSuperAdmin(payload) ||
    isAdminCompany(payload) ||
    hasPermission(payload, RESET_PASSWORD_PERMISSION)
  );
}

/**
 * HU #12356 — cabeza de grupo en el JWT. Fallback: inferir desde tenant_type acoplado en BD.
 */
/** HU #12351 — el JWT indica cliente hijo vinculado a una cabeza de grupo. */
export function hasParentTenant(payload: JwtPayload | null): boolean {
  return typeof payload?.parent_tenant_id === "string" && payload.parent_tenant_id.length > 0;
}

export function getParentTenantId(payload: JwtPayload | null): string | null {
  const id = payload?.parent_tenant_id;
  return typeof id === "string" && id.length > 0 ? id : null;
}

export function isGroupParent(payload: JwtPayload | null): boolean {
  if (!payload) {
    return false;
  }
  if (payload.is_group_parent === true || payload.is_group_parent === "true") {
    return true;
  }
  const tenantType = payload.tenant_type;
  return tenantType === "CONCESION" || tenantType === "MARCA_BLANCA";
}

/**
 * Indica si el payload contiene el rol ot_admin (comparación case-insensitive).
 */
export function isOtAdmin(payload: JwtPayload | null): boolean {
  if (!payload) {
    return false;
  }

  const target = OT_ADMIN_ROLE.toLowerCase();
  if (typeof payload.role === "string" && payload.role.toLowerCase() === target) {
    return true;
  }

  return (
    Array.isArray(payload.roles) &&
    payload.roles.some((r) => typeof r?.code === "string" && r.code.toLowerCase() === target)
  );
}

/**
 * Indica si el tenant del payload es un organismo de tránsito (`entity_type = TRANSIT_OFFICE`).
 */
export function isTransitOfficeTenant(payload: JwtPayload | null): boolean {
  return (
    typeof payload?.entity_type === "string" &&
    payload.entity_type.toUpperCase() === TRANSIT_OFFICE_ENTITY_TYPE
  );
}

/**
 * Indica si el usuario opera la superficie OT (tablero, hub, bandeja de trámites).
 * Antes esto era `isOtAdmin` a secas y cualquier otro rol de un organismo (p. ej. "Gestor OT")
 * caía en la experiencia del gestor de empresa, con dashboard y radicación incluidos. La señal
 * que decide es el tipo de tenant: los roles con TargetEntityType TRANSIT_OFFICE solo pueden
 * asignarse en tenants OT, así que todo usuario de un organismo entra aquí. `ot_admin` se
 * conserva por compatibilidad con tokens que no traigan `entity_type`.
 */
export function isOtUser(payload: JwtPayload | null): boolean {
  return isOtAdmin(payload) || isTransitOfficeTenant(payload);
}

/** Códigos de rol del token en minúscula: el claim `roles` y, si no vino, `role_code`/`role` (string o arreglo). */
export function roleCodesOf(payload: JwtPayload | null): string[] {
  if (!payload) return [];
  const fromRoles = Array.isArray(payload.roles)
    ? payload.roles.map((r) => r?.code).filter((c): c is string => typeof c === "string")
    : [];
  if (fromRoles.length > 0) return fromRoles.map((c) => c.toLowerCase());
  return [payload.role_code, payload.role]
    .flatMap((v) => (Array.isArray(v) ? v : [v]))
    .filter((c): c is string => typeof c === "string" && c !== "")
    .map((c) => c.toLowerCase());
}

/** El usuario es persona de caja del organismo (`ot_caja`). */
export function isOtCaja(payload: JwtPayload | null): boolean {
  return roleCodesOf(payload).includes(OT_CAJA_ROLE);
}

/** Puede entrar al módulo Caja: persona de caja o Admin OT. El SuperAdmin no lo usa (anula desde el organismo). */
export function canUseCaja(payload: JwtPayload | null): boolean {
  return isOtCaja(payload) || isOtAdmin(payload);
}

/** Su único rol es `ot_caja`: solo ve Caja y el inicio lo lleva allí. */
export function isSoloCaja(payload: JwtPayload | null): boolean {
  const roles = roleCodesOf(payload);
  return roles.length > 0 && roles.every((r) => r === OT_CAJA_ROLE);
}

function base64UrlDecode(value: string): string {
  const normalized = value.replace(/-/g, "+").replace(/_/g, "/");
  const padded = normalized.padEnd(normalized.length + ((4 - (normalized.length % 4)) % 4), "=");

  if (typeof atob === "function") {
    const binary = atob(padded);
    const bytes = Uint8Array.from(binary, (c) => c.charCodeAt(0));
    return new TextDecoder().decode(bytes);
  }

  return Buffer.from(padded, "base64").toString("utf8");
}

/** Permiso para gestionar la contingencia de proveedor RUNT (Épica #14644, HU #14649). Sembrado solo para el Super Admin FLIT. */
export const RUNT_CONTINGENCY_MANAGE_PERMISSION = "runt_contingency.manage";

/** Puede ver y editar Plataforma → Contingencia de proveedor RUNT: permiso `runt_contingency.manage` o SuperAdmin. */
export function canManageRuntContingency(payload: JwtPayload | null): boolean {
  return isSuperAdmin(payload) || hasPermission(payload, RUNT_CONTINGENCY_MANAGE_PERMISSION);
}

/** Permiso para gestionar el OCR y el límite de zip de la carga masiva (Épica #14676, HU #15010). Solo Super Admin FLIT. */
export const CARGA_DOCUMENTOS_OCR_MANAGE_PERMISSION = "carga_documentos_ocr.manage";

/** Puede ver y editar Plataforma → Carga masiva (OCR): permiso `carga_documentos_ocr.manage` o SuperAdmin. */
export function canManageCargaDocumentosOcr(payload: JwtPayload | null): boolean {
  return isSuperAdmin(payload) || hasPermission(payload, CARGA_DOCUMENTOS_OCR_MANAGE_PERMISSION);
}
