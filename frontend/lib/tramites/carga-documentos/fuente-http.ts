import { request, tenantHeader } from '@/lib/api/tramites-client';
import type { FuenteCargaDocumentos } from './fuente';
import {
  CONFIG_CARGA_DOCUMENTOS_POR_DEFECTO,
  type ItemFaltantes,
  type NoDisponible,
  type RespuestaFaltantes,
} from './tipos';

/**
 * Épica #14676 · HU 5.2 — fuente HTTP real de la ventana de carga de documentos. Usa el mismo cliente
 * (`request`) y la misma resolución de tenant (`tenantHeader`) que el resto de Trámites: Bearer del JWT y,
 * para el Super Admin, `X-Tenant-Id` de la compañía de la carga (el servidor lo exige: 400
 * `compania_requerida`); para el resto lo impone el JWT.
 *
 * Contrato: `POST /api/v1/tramites/carga-documentos/faltantes` (HU #14993).
 */
const RUTA_FALTANTES = '/api/v1/tramites/carga-documentos/faltantes';

/** Tope del contrato por llamada; la ventana ya recorta a 100. */
const MAX_POR_LLAMADA = 100;

function normalizarItem(raw: Partial<ItemFaltantes>): ItemFaltantes {
  return {
    instanceId: String(raw.instanceId ?? ''),
    procedureId: String(raw.procedureId ?? ''),
    id: String(raw.id ?? ''),
    placa: raw.placa ?? null,
    vin: raw.vin ?? null,
    estado: String(raw.estado ?? ''),
    faltantes: (raw.faltantes ?? []).map((f) => ({
      ...f,
      motivoNoCargable: f.motivoNoCargable ?? null,
    })),
    yaCargados: raw.yaCargados ?? [],
  };
}

export const fuenteHttpCargaDocumentos: FuenteCargaDocumentos = {
  /**
   * El backend aún no expone `GET /config`: los topes vigentes (`maxAdjuntoMb`, `maxZipMb`, `maxArchivos`)
   * llegan con el lote (HU #14997). Hasta entonces rigen los valores por defecto del contrato.
   */
  async obtenerConfig() {
    return CONFIG_CARGA_DOCUMENTOS_POR_DEFECTO;
  },

  async obtenerFaltantes(instanceIds, signal, tenantId): Promise<RespuestaFaltantes> {
    if (instanceIds.length === 0) return { items: [], noDisponibles: [] };
    const raw = await request<{ items?: Partial<ItemFaltantes>[]; noDisponibles?: NoDisponible[] }>(
      RUTA_FALTANTES,
      {
        method: 'POST',
        headers: tenantHeader(tenantId),
        body: JSON.stringify({ instanceIds: instanceIds.slice(0, MAX_POR_LLAMADA) }),
        signal,
      },
    );
    return {
      items: (raw?.items ?? []).map(normalizarItem),
      noDisponibles: raw?.noDisponibles ?? [],
    };
  },
};
