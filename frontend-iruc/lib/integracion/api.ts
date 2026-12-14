// Clientes de API de IRUC (Épica #14780). Viven en el producto IRUC y los administra solo el Super Admin.
// El navegador llama a core-iruc (/api/v1/iruc/integraciones/...) por el proxy de IRUC; core-iruc reenvía a core-api
// con su token de servicio. No se llama a /api/v1/admin/...: el token de IRUC no lo acepta core-api fuera de las rutas comunes.
import { apiFetch } from "../api";

const BASE_COMPANIAS = "/api/v1/iruc/integraciones/companias";

/** Tipo de integración que usa la consulta por API de IRUC. */
export const TIPO_IRUC = "iruc";

/** Cliente de prueba de FLIT por API: sin cupo, sin cobro y sin historial. Solo para compañías de tipo FLIT. */
export const TIPO_IRUC_PRUEBA = "iruc_prueba";

/** Vista de un cliente de integración (ExternalClientView de core-api). Nunca lleva el secreto. */
export interface ClienteIntegracion {
  id: string;
  clientId: string;
  displayName: string;
  purpose: string;
  scopes: string[];
  isActive: boolean;
  mustRotate: boolean;
  lockedUntil: string | null;
  lastTokenAt: string | null;
  createdAt: string;
  tipo: string;
  companyId: string | null;
}

/** Respuesta de alta y de rotación: el secreto llega una sola vez. */
export interface SecretoIntegracion {
  client: ClienteIntegracion;
  clientSecret: string;
}

export interface NuevaIntegracion {
  displayName: string;
  purpose: string;
  /** Cliente de prueba de FLIT (solo compañías FLIT): consulta sin cupo ni cobro. */
  prueba?: boolean;
}

export async function listarIntegracionesIruc(companyId: string): Promise<ClienteIntegracion[]> {
  const todas = await apiFetch<ClienteIntegracion[]>(`/${encodeURIComponent(companyId)}/external-integrations`, { base: BASE_COMPANIAS });
  return todas.filter((c) => c.tipo === TIPO_IRUC || c.tipo === TIPO_IRUC_PRUEBA);
}

export function crearIntegracionIruc(companyId: string, nueva: NuevaIntegracion): Promise<SecretoIntegracion> {
  return apiFetch<SecretoIntegracion>(`/${encodeURIComponent(companyId)}/external-integrations`, {
    method: "POST",
    base: BASE_COMPANIAS,
    body: {
      tipo: nueva.prueba ? TIPO_IRUC_PRUEBA : TIPO_IRUC,
      displayName: nueva.displayName.trim(),
      purpose: nueva.purpose.trim(),
    },
  });
}

export function rotarSecretoIruc(companyId: string, id: string): Promise<SecretoIntegracion> {
  return apiFetch<SecretoIntegracion>(`/${encodeURIComponent(companyId)}/external-integrations/${encodeURIComponent(id)}/rotate-secret`, {
    method: "POST",
    base: BASE_COMPANIAS,
    body: { revocarAnterior: true },
  });
}

export function bloquearIntegracionIruc(companyId: string, id: string): Promise<ClienteIntegracion> {
  return apiFetch<ClienteIntegracion>(`/${encodeURIComponent(companyId)}/external-integrations/${encodeURIComponent(id)}/block`, {
    method: "POST",
    base: BASE_COMPANIAS,
  });
}

/** Desactiva el cliente: deja de poder consultar y libera la única integración activa de la compañía. No se puede deshacer. */
export function desactivarIntegracionIruc(companyId: string, id: string): Promise<ClienteIntegracion> {
  return apiFetch<ClienteIntegracion>(`/${encodeURIComponent(companyId)}/external-integrations/${encodeURIComponent(id)}/deactivate`, {
    method: "POST",
    base: BASE_COMPANIAS,
  });
}

export function desbloquearIntegracionIruc(companyId: string, id: string): Promise<ClienteIntegracion> {
  return apiFetch<ClienteIntegracion>(`/${encodeURIComponent(companyId)}/external-integrations/${encodeURIComponent(id)}/unblock`, {
    method: "POST",
    base: BASE_COMPANIAS,
  });
}
