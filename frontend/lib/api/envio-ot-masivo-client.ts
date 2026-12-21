import { ALL_TENANTS, TramitesApiError, apiUrl, tenantHeader } from './tramites-client';

/**
 * HU #14910 — cliente del «Cambio masivo a entregado» (asignado → entregado con la lógica de «Enviar al OT»).
 * Contrato: `/api/v1/tramites/envio-ot-masivo/**`. El POST de lotes distingue 202 (nuevo) de 200 (la clave ya
 * existía), por eso no usa el `request` genérico: ese descarta el status.
 *
 * Sin `X-Tenant-Id` (modo {@link ALL_TENANTS}): el SuperAdmin puede pegar lotes multi-compañía de FLITO
 * (AC9). Si se mandara el tenant activo o el del JWT, el middleware lo acotaría y los ítems ajenos
 * saldrían `no_encontrado`. Al no-SuperAdmin el middleware le impone la compañía del JWT igual.
 */
export type VeredictoItem =
  | 'listo'
  | 'ya_entregado'
  | 'no_asignado'
  | 'firma_pendiente'
  | 'no_encontrado'
  | 'radicado_no_coincide';

export interface ResumenVistaPrevia {
  listo: number;
  yaEntregado: number;
  noAsignado: number;
  firmaPendiente: number;
  noEncontrado: number;
  radicadoNoCoincide: number;
}

export interface ItemVistaPrevia {
  linea: number;
  procedureInstanceId: string;
  radicado: string;
  estadoActual: string | null;
  veredicto: VeredictoItem;
  detalle: string | null;
  /** Solo para SuperAdmin: compañía del trámite. */
  tenantId?: string | null;
  compania?: string | null;
}

export interface VistaPreviaLote {
  lote: { clave: string; destino: string; declarados: number; lineas: number };
  resumen: ResumenVistaPrevia;
  items: ItemVistaPrevia[];
}

export type EstadoLote = 'en_cola' | 'en_proceso' | 'terminado';

export interface LoteCreado {
  batchId: string;
  clave: string;
  total: number;
  listos: number;
  omitidos: number;
  estado: EstadoLote;
}

export interface LoteEstado {
  batchId: string;
  clave: string;
  estado: EstadoLote;
  total: number;
  pendientes: number;
  entregados: number;
  entregadosConAdvertencia: number;
  fallidos: number;
  omitidos: number;
  creadoPor: string | null;
  creadoEn: string | null;
  terminadoEn: string | null;
}

export type ResultadoItem = 'pendiente' | 'entregado' | 'entregado_advertencia' | 'fallido' | 'omitido';

export interface ItemLote {
  linea: number;
  procedureInstanceId: string;
  radicado: string;
  resultado: ResultadoItem;
  codigo: string | null;
  detalle: string | null;
  procesadoEn: string | null;
  tenantId?: string | null;
  compania?: string | null;
}

export interface ItemsLotePagina {
  items: ItemLote[];
  totalCount: number;
  page: number;
  pageSize: number;
}

/** Códigos de error 400 de la vista previa / creación. */
export type ErrorLoteApi = 'cabecera_invalida' | 'destino_invalido' | 'conteo_no_coincide' | 'linea_invalida';

const BASE = '/api/v1/tramites/envio-ot-masivo';

async function llamar<T>(path: string, init?: RequestInit): Promise<{ status: number; data: T }> {
  const res = await fetch(apiUrl(`${BASE}${path}`), {
    ...init,
    headers: {
      'Content-Type': 'application/json',
      ...tenantHeader(ALL_TENANTS),
    },
  });
  const cuerpo = await res.text().catch(() => '');
  let json: unknown = null;
  if (cuerpo.trim()) {
    try {
      json = JSON.parse(cuerpo);
    } catch {
      json = null;
    }
  }
  if (!res.ok) {
    const problem = json && typeof json === 'object' ? (json as Record<string, unknown>) : null;
    const detalle = typeof problem?.detail === 'string' ? problem.detail : '';
    const mensaje =
      detalle ||
      (res.status === 403
        ? 'No tienes permiso para el cambio masivo a entregado.'
        : res.status === 404
          ? 'No se encontró el lote.'
          : 'No se pudo completar la operación. Inténtalo de nuevo.');
    throw new TramitesApiError(res.status, mensaje, problem);
  }
  return { status: res.status, data: json as T };
}

/** Código estable del error 400 (`cabecera_invalida`, …) y la línea, si el servidor la informa. */
export function errorDeLote(err: unknown): { codigo: string | null; linea: number | null } | null {
  if (!(err instanceof TramitesApiError) || err.status !== 400) return null;
  const codigo = typeof err.problem?.error === 'string' ? err.problem.error : null;
  const linea = typeof err.problem?.linea === 'number' ? err.problem.linea : null;
  return { codigo, linea };
}

export const envioOtMasivoClient = {
  vistaPrevia: async (texto: string): Promise<VistaPreviaLote> =>
    (await llamar<VistaPreviaLote>('/vista-previa', { method: 'POST', body: JSON.stringify({ texto }) })).data,

  /** `yaExistia` es true cuando el servidor respondió 200 (la clave ya se había aplicado). */
  crearLote: async (texto: string): Promise<LoteCreado & { yaExistia: boolean }> => {
    const { status, data } = await llamar<LoteCreado>('/lotes', { method: 'POST', body: JSON.stringify({ texto }) });
    return { ...data, yaExistia: status === 200 };
  },

  obtenerLote: async (batchId: string): Promise<LoteEstado> =>
    (await llamar<LoteEstado>(`/lotes/${encodeURIComponent(batchId)}`)).data,

  listarItems: async (
    batchId: string,
    params: { page: number; pageSize: number; resultado?: ResultadoItem | '' },
  ): Promise<ItemsLotePagina> => {
    const q = new URLSearchParams({ page: String(params.page), pageSize: String(params.pageSize) });
    if (params.resultado) q.set('resultado', params.resultado);
    return (await llamar<ItemsLotePagina>(`/lotes/${encodeURIComponent(batchId)}/items?${q}`)).data;
  },

  reintentarFallidos: async (batchId: string): Promise<void> => {
    await llamar<unknown>(`/lotes/${encodeURIComponent(batchId)}/reintentar`, { method: 'POST' });
  },
};

/** 409 `clave_en_uso`: la clave ya la usó un lote fuera del alcance de quien llama. */
export function esClaveEnUso(err: unknown): boolean {
  return err instanceof TramitesApiError && err.status === 409 && err.problem?.error === 'clave_en_uso';
}
export const MENSAJE_CLAVE_EN_USO = 'Esta clave de lote ya se usó. Pide a FLITO un lote nuevo.';
