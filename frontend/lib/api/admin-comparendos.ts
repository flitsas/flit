// HU #14768 (Feature #14766, Épica #12553) — cliente de la configuración de Comparendos de una compañía, desde la ficha
// de Trámites. Solo SuperAdmin. core-api reenvía a core-comparendos con los mismos cuerpos y errores `{ code, error }`:
//   GET/POST          /api/v1/admin/companies/{tenantId}/comparendos/nits
//   PATCH/DELETE      /api/v1/admin/companies/{tenantId}/comparendos/nits/{id}
//   GET               /api/v1/admin/companies/{tenantId}/comparendos/consultas
//   PUT               /api/v1/admin/companies/{tenantId}/comparendos/consultas/canales/{canal}
//   POST              /api/v1/admin/companies/{tenantId}/comparendos/consultas/{activar|pausar}
import { apiFetch } from "./client";
import {
  ApiError,
  type ComparendosCanalCuerpo,
  type ComparendosConsultasVista,
  type ComparendosNit,
  type ComparendosNitCambio,
  type ComparendosNitNuevo,
  type ComparendosNitsFiltro,
} from "./types";

const base = (tenantId: string) => `/api/v1/admin/companies/${encodeURIComponent(tenantId)}/comparendos`;

export function listComparendosNits(
  tenantId: string,
  filtro: ComparendosNitsFiltro = {},
  signal?: AbortSignal,
): Promise<ComparendosNit[]> {
  return apiFetch<ComparendosNit[]>(`${base(tenantId)}/nits`, {
    query: { buscar: filtro.buscar || undefined, activo: filtro.activo },
    signal,
  });
}

export function createComparendosNit(tenantId: string, body: ComparendosNitNuevo): Promise<ComparendosNit> {
  return apiFetch<ComparendosNit>(`${base(tenantId)}/nits`, { method: "POST", body });
}

export function updateComparendosNit(tenantId: string, id: string, body: ComparendosNitCambio): Promise<ComparendosNit> {
  return apiFetch<ComparendosNit>(`${base(tenantId)}/nits/${encodeURIComponent(id)}`, { method: "PATCH", body });
}

export function deleteComparendosNit(tenantId: string, id: string): Promise<void> {
  return apiFetch<void>(`${base(tenantId)}/nits/${encodeURIComponent(id)}`, { method: "DELETE" });
}

export function getComparendosConsultas(tenantId: string, signal?: AbortSignal): Promise<ComparendosConsultasVista> {
  return apiFetch<ComparendosConsultasVista>(`${base(tenantId)}/consultas`, { signal });
}

export function saveComparendosCanal(
  tenantId: string,
  canal: string,
  body: ComparendosCanalCuerpo,
): Promise<unknown> {
  return apiFetch<unknown>(`${base(tenantId)}/consultas/canales/${encodeURIComponent(canal)}`, { method: "PUT", body });
}

export function changeComparendosConsultas(tenantId: string, accion: "activar" | "pausar"): Promise<unknown> {
  return apiFetch<unknown>(`${base(tenantId)}/consultas/${accion}`, { method: "POST" });
}

export const TIPOS_DOCUMENTO_NIT = ["NIT", "CC", "CE", "TI", "PA", "CD"];

/** Nombre de cada tipo (el valor enviado sigue siendo la sigla). NIT queda como sigla; CV y RC no se ofrecen (si ya hay guardados, la tabla muestra la sigla). */
export const NOMBRE_TIPO_DOCUMENTO: Record<string, string> = {
  CC: "Cédula de ciudadanía",
  CE: "Cédula de extranjería",
  TI: "Tarjeta de identidad",
  PA: "Pasaporte",
  CD: "Carné diplomático",
};

export function etiquetaTipoDocumento(t: string): string {
  return NOMBRE_TIPO_DOCUMENTO[t] ? `${t} — ${NOMBRE_TIPO_DOCUMENTO[t]}` : t;
}

/** Tipos cuyo número admite letras (el backend acepta alfanuméricos hasta 15); en los demás, solo dígitos. */
export const TIPOS_ALFANUMERICOS = ["PA", "CD"];

const MENSAJES: Record<string, string> = {
  YA_MONITOREADO: "Ese NIT ya está monitoreado en esta compañía.",
  DV_INVALIDO: "El dígito de verificación no es válido.",
  NIT_INVALIDO: "El NIT no es válido. Usa el formato 900.123.456-8.",
  TIPO_DOCUMENTO_INVALIDO: "El tipo de documento no es válido.",
  DOCUMENTO_INVALIDO: "El número de documento no es válido.",
  PRODUCTO_NO_HABILITADO: "La compañía no tiene Comparendos habilitado.",
  comparendos_unavailable: "Comparendos no responde en este momento. Inténtalo de nuevo en unos minutos.",
};

/** Mensaje corto según el `code` de la API; sin código conocido, el mensaje del servidor. */
export function comparendosErrorMessage(e: unknown, porDefecto: string): string {
  if (e instanceof ApiError) {
    const code = (e.body as { code?: string } | undefined)?.code;
    if (code && MENSAJES[code]) return MENSAJES[code];
    if (e.status === 503) return MENSAJES.comparendos_unavailable;
  }
  return e instanceof Error && e.message ? e.message : porDefecto;
}
