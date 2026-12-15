import { apiUrl, request } from '@/lib/api/tramites-client';
import { getToken } from '@/lib/api/client';
import type { FuenteCargaDocumentos } from './fuente';
import { CONFIG_CARGA_DOCUMENTOS_POR_DEFECTO } from './tipos';
import { aErrorCarga, aErrorDeLlamada } from './fuente-http';
import { normalizarLote, type LoteCarga } from './lote';
import {
  normalizarActualizadosLicencias,
  normalizarResultadoLicencias,
  normalizarRevisionLicencias,
} from './licencias';
import { TEXTO_VER_NO_VISIBLE, tipoVisible } from './revision';
import { ErrorCargaDocumentos, type LoteCreado } from './zip';

/**
 * Épica #14676 · HU #15067 — fuente HTTP del lote de LICENCIAS DE TRÁNSITO del OT: `/api/v1/admin/ot/licencias/lotes`
 * (HU #15066). Implementa la misma interfaz que la de la compañía para que el seguimiento, la revisión y el resultado
 * funcionen sin cambios; solo cambian las rutas y los modelos.
 *
 * Alcance: el parámetro `tenantId` de cada método es aquí el **organismo de tránsito** (`?transitOfficeId=`), que solo manda el
 * Super Admin (como en el resto de rutas `/admin/ot`). El OT lo toma del token. Nunca se manda `X-Tenant-Id`.
 */

const BASE = '/api/v1/admin/ot/licencias/lotes';

/** Ruta del lote con el alcance del Super Admin. */
export function rutaLicencias(sufijo = '', organismoId?: string): string {
  const q = organismoId ? `?transitOfficeId=${encodeURIComponent(organismoId)}` : '';
  return `${BASE}${sufijo}${q}`;
}
const rutaLote = (id: string, sufijo = '', organismoId?: string) => rutaLicencias(`/${encodeURIComponent(id)}${sufijo}`, organismoId);

function cabeceraAuth(): Record<string, string> {
  const token = getToken();
  return token ? { Authorization: `Bearer ${token}` } : {};
}

async function envolver<T>(f: () => Promise<T>): Promise<T> {
  try {
    return await f();
  } catch (e) {
    throw aErrorDeLlamada(e);
  }
}

const sinPlantilla = (): never => {
  throw new ErrorCargaDocumentos(0, null, 'No aplica a las licencias');
};

/** Lo que devuelve crear el lote: el lote y lo que no entró. */
export interface LoteLicenciasCreado extends LoteCreado {
  lote: LoteCarga;
  noDisponibles: { instanceId: string | null; referencia: string | null; codigo: string; motivo: string }[];
  /** `true` si el servidor devolvió el mismo lote por la clave de idempotencia (200). */
  repetido: boolean;
}

/** La fuente de licencias: la interfaz común más lo propio de este lote (crear y subir sin trámite por archivo). */
export interface FuenteLicenciasOt extends FuenteCargaDocumentos {
  crearLote(instanceIds: readonly string[], claveIdempotencia: string, organismoId?: string): Promise<LoteLicenciasCreado>;
  subirArchivo(loteId: string, file: File, signal?: AbortSignal, organismoId?: string): Promise<void>;
}

export const fuenteHttpLicenciasOt: FuenteLicenciasOt = {
  async obtenerConfig() {
    return { ...CONFIG_CARGA_DOCUMENTOS_POR_DEFECTO, maxTramites: 100, maxAdjuntoMb: 20 };
  },
  async obtenerFaltantes() {
    return { items: [], noDisponibles: [] };
  },
  descargarPlantilla: async () => sinPlantilla(),
  crearLoteZip: async () => sinPlantilla(),
  subirZip: async () => sinPlantilla(),
  // En licencias no hay trámite por archivo: «por trámite» equivale a crear el lote con los marcados.
  async crearLotePorTramite(instanceIds, clave, organismoId) {
    const r = await fuenteHttpLicenciasOt.crearLote(instanceIds, clave, organismoId);
    return { id: r.id, maxZipMb: null };
  },
  async subirArchivoTramite(loteId, _instanceId, file, signal, organismoId) {
    await fuenteHttpLicenciasOt.subirArchivo(loteId, file, signal, organismoId);
  },

  async crearLote(instanceIds, claveIdempotencia, organismoId) {
    return envolver(async () => {
      const raw = await request<unknown>(rutaLicencias('', organismoId), {
        method: 'POST',
        headers: { 'Idempotency-Key': claveIdempotencia.slice(0, 100) },
        body: JSON.stringify({ instanceIds: instanceIds.slice(0, 100) }),
      });
      const lote = normalizarLote(raw);
      if (!lote) throw new ErrorCargaDocumentos(500, null, 'Respuesta sin lote');
      const r = (raw && typeof raw === 'object' ? raw : {}) as { noDisponibles?: LoteLicenciasCreado['noDisponibles'] };
      return { id: lote.id, maxZipMb: null, lote, noDisponibles: r.noDisponibles ?? [], repetido: false };
    });
  },

  async subirArchivo(loteId, file, signal, organismoId) {
    const form = new FormData();
    form.append('file', file);
    await envolver(async () => {
      const res = await fetch(apiUrl(rutaLote(loteId, '/archivos', organismoId)), {
        method: 'POST',
        headers: cabeceraAuth(),
        body: form,
        signal,
      });
      if (!res.ok) throw aErrorCarga(res.status, await res.text().catch(() => ''));
    });
  },

  iniciarLote: (loteId, organismoId) =>
    envolver(async () => {
      await request<void>(rutaLote(loteId, '/iniciar', organismoId), { method: 'POST' });
    }),

  obtenerLote: (loteId, signal, organismoId) =>
    envolver(async () => {
      const lote = normalizarLote(await request<unknown>(rutaLote(loteId, '', organismoId), { signal }));
      if (!lote) throw new ErrorCargaDocumentos(500, null, 'Respuesta sin lote');
      return lote;
    }),

  obtenerLoteActivo: (signal, organismoId) =>
    envolver(async () => normalizarLote(await request<unknown>(rutaLicencias('/activo', organismoId), { signal }))),

  cancelarLote: (loteId, organismoId) =>
    envolver(async () => {
      await request<void>(rutaLote(loteId, '/cancelar', organismoId), { method: 'POST' });
    }),

  obtenerRevision: (loteId, signal, organismoId) =>
    envolver(async () => {
      const rev = normalizarRevisionLicencias(await request<unknown>(rutaLote(loteId, '/revision', organismoId), { signal }));
      if (!rev) throw new ErrorCargaDocumentos(500, null, 'Respuesta sin revisión');
      return rev;
    }),

  guardarDecisiones: (loteId, decisiones, organismoId) =>
    envolver(async () =>
      normalizarActualizadosLicencias(
        await request<unknown>(rutaLote(loteId, '/revision', organismoId), {
          method: 'PATCH',
          // Las licencias no tienen tipo: solo viajan archivo, incluir, trámite y reemplazar.
          body: JSON.stringify({
            decisiones: decisiones.map(({ archivoId, incluir, instanceId, reemplazar }) => ({ archivoId, incluir, instanceId, reemplazar })),
          }),
        }),
      ),
    ),

  obtenerContenidoArchivo: (loteId, archivoId, signal, organismoId) =>
    envolver(async () => {
      const res = await fetch(apiUrl(rutaLote(loteId, `/archivos/${encodeURIComponent(archivoId)}/contenido`, organismoId)), {
        headers: cabeceraAuth(),
        signal,
      });
      if (!res.ok) throw aErrorCarga(res.status, await res.text().catch(() => ''));
      const tipo = tipoVisible(res.headers.get('content-type'));
      if (!tipo) throw new ErrorCargaDocumentos(415, 'archivo_tipo_no_visible', TEXTO_VER_NO_VISIBLE);
      return new Blob([await res.blob()], { type: tipo });
    }),

  confirmarLote: (loteId, organismoId) =>
    envolver(async () => {
      await request<void>(rutaLote(loteId, '/confirmar', organismoId), { method: 'POST' });
    }),

  obtenerResultado: (loteId, signal, organismoId) =>
    envolver(async () => {
      const res = normalizarResultadoLicencias(await request<unknown>(rutaLote(loteId, '/resultado', organismoId), { signal }));
      if (!res) throw new ErrorCargaDocumentos(500, null, 'Respuesta sin resultado');
      return res;
    }),

  reintentarLote: (loteId, organismoId) =>
    envolver(async () => {
      await request<void>(rutaLote(loteId, '/reintentar', organismoId), { method: 'POST' });
    }),
};
