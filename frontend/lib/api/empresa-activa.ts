import { decodeJwtPayload } from '@/lib/auth/jwt';
import { getToken } from './client';

/**
 * Tenant "activo" para llamadas per-instance (#1). El backend deriva el tenant del JWT para
 * usuarios de compañía; un SuperAdmin que abre el trámite de OTRA compañía fija aquí el tenant de
 * esa fila para que las llamadas per-instance lo lleven en X-Tenant-Id. Lo setea la página del
 * wizard desde el query param `?t=` (ver app/tramites/[instanceId]).
 */
let activeTramitesTenant: string | undefined;

/** Fija (o limpia) el tenant activo para las llamadas per-instance de trámites. */
export function setActiveTramitesTenant(tenantId: string | undefined): void {
  activeTramitesTenant = tenantId;
}

/** tenant_id del JWT en cookie (company-user). `undefined` si no hay token o claim. */
export function jwtTenantId(): string | undefined {
  return decodeJwtPayload(getToken())?.tenant_id ?? undefined;
}

/** Empresa que viaja en X-Tenant-Id: la explícita, la activa o la de la sesión. */
export const empresaDeLaPeticion = (tenantId?: string): string | undefined =>
  tenantId ?? activeTramitesTenant ?? jwtTenantId();
