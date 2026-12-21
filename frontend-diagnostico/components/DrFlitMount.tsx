"use client";

import { signOut } from "@flit/auth/client";
import type { DrFlitHttpClientOptions, DrFlitIdentity, DrFlitRole } from "@flit/dr-flit/contracts";

/**
 * Épica #14791 (HU #14926) — único punto de montaje de DR. FLIT en esta app: va en el `overlay` del Shell. Sin manual ni
 * capacidades: aquí DR. FLIT orienta y registra casos. Hoy no pinta nada; cuando `@flit/dr-flit` publique
 * `./assistant` y `./visibility`, este componente consulta la visibilidad del producto y monta el asistente.
 */
export const DR_FLIT_PRODUCTO = "diagnostico" as const;

/** Las llamadas van al proxy `/api/v1` de esta app (la cookie de sesión pone el token del producto). */
export const DR_FLIT_HTTP: DrFlitHttpClientOptions = { baseUrl: "/api/v1" };

/** Lo que el layout ya sabe del usuario (`getSession` de @flit/auth). */
export interface UsuarioDrFlit {
  email: string;
  tenantId?: string | null;
  tenantName?: string | null;
  displayName?: string | null;
  /** `TRANSIT_OFFICE` en un organismo de tránsito. */
  entityType?: string | null;
  roles: string[];
  isSuperAdmin: boolean;
}

/** Misma precedencia que Trámites: superadmin > ot_admin > admin_company > gestor. */
export function rolDrFlit(user: UsuarioDrFlit): DrFlitRole {
  if (user.isSuperAdmin) return "superadmin";
  const roles = user.roles.map((r) => r.toLowerCase());
  if (roles.includes("ot_admin") || user.entityType?.toUpperCase() === "TRANSIT_OFFICE") return "ot_admin";
  if (roles.includes("admincompany")) return "admin_company";
  return "gestor";
}

/** Identidad solo para la interfaz: el backend decide con el token. El SuperAdmin va sin compañía (usa la del token). */
export function identidadDrFlit(user: UsuarioDrFlit): DrFlitIdentity {
  const superadmin = user.isSuperAdmin;
  return {
    product: DR_FLIT_PRODUCTO,
    role: rolDrFlit(user),
    tenantId: superadmin ? null : (user.tenantId ?? null),
    tenantName: superadmin ? null : (user.tenantName ?? null),
    displayName: user.displayName ?? null,
    email: user.email || null,
  };
}

/** Borra la conversación guardada de DR. FLIT. Se conecta al `clearSession` del paquete cuando S2 lo publique. */
export function borrarConversacionDrFlit(): void {}

/** Cerrar sesión desde el menú de cuenta: primero la conversación de DR. FLIT, luego `/auth/logout` (@flit/auth). */
export function cerrarSesionConDrFlit(): void {
  borrarConversacionDrFlit();
  signOut();
}

export function DrFlitMount({ user }: { user: UsuarioDrFlit }) {
  void user;
  return null;
}
