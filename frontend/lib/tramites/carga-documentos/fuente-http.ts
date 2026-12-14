import { apiUrl, request, tenantHeader, TramitesApiError } from '@/lib/api/tramites-client';
import type { FuenteCargaDocumentos } from './fuente';
import {
  CONFIG_CARGA_DOCUMENTOS_POR_DEFECTO,
  type ItemFaltantes,
  type NoDisponible,
  type RespuestaFaltantes,
} from './tipos';
import { ErrorCargaDocumentos, type LoteCreado, type ResultadoSubidaZip } from './zip';
import { normalizarLote } from './lote';
import { normalizarResultado } from './resultado';
import { normalizarActualizados, normalizarRevision, tipoVisible, TEXTO_VER_NO_VISIBLE } from './revision';

/**
 * Épica #14676 · HU 5.2 — fuente HTTP real de la ventana de carga de documentos. Usa el mismo cliente
 * (`request`) y la misma resolución de tenant (`tenantHeader`) que el resto de Trámites: Bearer del JWT y,
 * para el Super Admin, `X-Tenant-Id` de la compañía de la carga (el servidor lo exige: 400
 * `compania_requerida`); para el resto lo impone el JWT.
 *
 * Contrato: `POST /api/v1/tramites/carga-documentos/faltantes` (HU #14993).
 */
const RUTA_FALTANTES = '/api/v1/tramites/carga-documentos/faltantes';
const RUTA_PLANTILLA = '/api/v1/tramites/carga-documentos/plantilla';
const RUTA_LOTES = '/api/v1/tramites/carga-documentos/lotes';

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

const metodosFaltantes: Pick<FuenteCargaDocumentos, 'obtenerConfig' | 'obtenerFaltantes'> = {
  /**
   * El backend aún no expone `GET /config`: los topes vigentes (`maxAdjuntoMb`, `maxZipMb`, `maxArchivos`)
   * llegan con el lote (HU #14997). Hasta entonces rigen los valores por defecto del contrato.
   */
  async obtenerConfig() {
    return CONFIG_CARGA_DOCUMENTOS_POR_DEFECTO;
  },

  async obtenerFaltantes(instanceIds, signal, tenantId): Promise<RespuestaFaltantes> {
    if (instanceIds.length === 0) return { items: [], noDisponibles: [] };
    const raw = await request<{ items?: Partial<ItemFaltantes>[]; noDisponibles?: NoDisponible[] }>(RUTA_FALTANTES, {
      method: 'POST',
      headers: tenantHeader(tenantId),
      body: JSON.stringify({ instanceIds: instanceIds.slice(0, MAX_POR_LLAMADA) }),
      signal,
    });
    return {
      items: (raw?.items ?? []).map(normalizarItem),
      noDisponibles: raw?.noDisponibles ?? [],
    };
  },
};

/** Convierte el ProblemDetails (`error` en la raíz) en el error tipado de la carga. */
export function aErrorCarga(status: number, cuerpo: string): ErrorCargaDocumentos {
  let problem: Record<string, unknown> | null = null;
  try {
    const p = JSON.parse(cuerpo) as unknown;
    if (p && typeof p === 'object') problem = p as Record<string, unknown>;
  } catch {
    /* cuerpo sin JSON (HTML de gateway) */
  }
  const str = (v: unknown) => (typeof v === 'string' && v ? v : undefined);
  return new ErrorCargaDocumentos(
    status,
    str(problem?.error) ?? null,
    str(problem?.detail) ?? str(problem?.title) ?? `Error ${status}`,
    str(problem?.loteActivoId),
  );
}

function nombreDeContentDisposition(h: string | null): string | null {
  if (!h) return null;
  const utf8 = /filename\*=UTF-8''([^;]+)/i.exec(h);
  if (utf8?.[1]) return decodeURIComponent(utf8[1]);
  return /filename="?([^";]+)"?/i.exec(h)?.[1] ?? null;
}

const descargarPlantilla: FuenteCargaDocumentos['descargarPlantilla'] = async (instanceIds, signal, tenantId) => {
  const res = await fetch(apiUrl(RUTA_PLANTILLA), {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', ...tenantHeader(tenantId) },
    body: JSON.stringify({ instanceIds: instanceIds.slice(0, MAX_POR_LLAMADA) }),
    signal,
  });
  if (!res.ok) throw aErrorCarga(res.status, await res.text().catch(() => ''));
  const blob = await res.blob();
  return {
    blob,
    filename: nombreDeContentDisposition(res.headers.get('content-disposition')) ?? 'plantilla-carga.zip',
  };
};

/** Convierte lo que lance `request`/`fetch` en el error tipado de la carga (red caída = status 0). */
export function aErrorDeLlamada(e: unknown): unknown {
  if (e instanceof TramitesApiError) {
    const p = e.problem;
    return new ErrorCargaDocumentos(
      e.status,
      typeof p?.error === 'string' ? p.error : null,
      e.message,
      typeof p?.loteActivoId === 'string' ? p.loteActivoId : undefined,
    );
  }
  if (e instanceof DOMException && e.name === 'AbortError') return e;
  if (e instanceof ErrorCargaDocumentos) return e;
  return new ErrorCargaDocumentos(0, null, 'Sin conexión');
}

async function crearLote(
  origen: 'zip' | 'porTramite',
  instanceIds: readonly string[],
  claveIdempotencia: string,
  tenantId?: string,
): Promise<LoteCreado> {
  try {
    const r = await request<{ lote?: { id?: string; limites?: { maxZipMb?: number } } }>(RUTA_LOTES, {
      method: 'POST',
      headers: { ...tenantHeader(tenantId), 'Idempotency-Key': claveIdempotencia.slice(0, 100) },
      body: JSON.stringify({ instanceIds: instanceIds.slice(0, MAX_POR_LLAMADA), origen }),
    });
    const id = r?.lote?.id;
    if (!id) throw new ErrorCargaDocumentos(500, null, 'Respuesta sin lote');
    return { id, maxZipMb: r?.lote?.limites?.maxZipMb ?? null };
  } catch (e) {
    throw aErrorDeLlamada(e);
  }
}

const crearLoteZip: FuenteCargaDocumentos['crearLoteZip'] = (ids, clave, tenantId) =>
  crearLote('zip', ids, clave, tenantId);

const crearLotePorTramite: FuenteCargaDocumentos['crearLotePorTramite'] = (ids, clave, tenantId) =>
  crearLote('porTramite', ids, clave, tenantId);

const rutaLote = (id: string, sufijo = '') => `${RUTA_LOTES}/${encodeURIComponent(id)}${sufijo}`;

/** Un archivo por llamada: `instanceId` va ANTES de `file` (el servidor lo lee en streaming). */
const subirArchivoTramite: FuenteCargaDocumentos['subirArchivoTramite'] = async (
  loteId,
  instanceId,
  file,
  signal,
  tenantId,
) => {
  const form = new FormData();
  form.append('instanceId', instanceId);
  form.append('file', file);
  try {
    const res = await fetch(apiUrl(rutaLote(loteId, '/archivos')), {
      method: 'POST',
      headers: tenantHeader(tenantId),
      body: form,
      signal,
    });
    if (!res.ok) throw aErrorCarga(res.status, await res.text().catch(() => ''));
  } catch (e) {
    throw aErrorDeLlamada(e);
  }
};

const iniciarLote: FuenteCargaDocumentos['iniciarLote'] = async (loteId, tenantId) => {
  try {
    await request<void>(rutaLote(loteId, '/iniciar'), { method: 'POST', headers: tenantHeader(tenantId) });
  } catch (e) {
    throw aErrorDeLlamada(e);
  }
};

const obtenerLote: FuenteCargaDocumentos['obtenerLote'] = async (loteId, signal, tenantId) => {
  try {
    const raw = await request<unknown>(rutaLote(loteId), { headers: tenantHeader(tenantId), signal });
    const lote = normalizarLote(raw);
    if (!lote) throw new ErrorCargaDocumentos(500, null, 'Respuesta sin lote');
    return lote;
  } catch (e) {
    throw aErrorDeLlamada(e);
  }
};

const obtenerLoteActivo: FuenteCargaDocumentos['obtenerLoteActivo'] = async (signal, tenantId) => {
  try {
    const raw = await request<unknown>(`${RUTA_LOTES}/activo`, { headers: tenantHeader(tenantId), signal });
    return normalizarLote(raw);
  } catch (e) {
    throw aErrorDeLlamada(e);
  }
};

const cancelarLote: FuenteCargaDocumentos['cancelarLote'] = async (loteId, tenantId) => {
  try {
    await request<void>(rutaLote(loteId, '/cancelar'), { method: 'POST', headers: tenantHeader(tenantId) });
  } catch (e) {
    throw aErrorDeLlamada(e);
  }
};

const obtenerRevision: FuenteCargaDocumentos['obtenerRevision'] = async (loteId, signal, tenantId) => {
  try {
    const raw = await request<unknown>(rutaLote(loteId, '/revision'), { headers: tenantHeader(tenantId), signal });
    const rev = normalizarRevision(raw);
    if (!rev) throw new ErrorCargaDocumentos(500, null, 'Respuesta sin revisión');
    return rev;
  } catch (e) {
    throw aErrorDeLlamada(e);
  }
};

const guardarDecisiones: FuenteCargaDocumentos['guardarDecisiones'] = async (loteId, decisiones, tenantId) => {
  try {
    const raw = await request<unknown>(rutaLote(loteId, '/revision'), {
      method: 'PATCH',
      headers: tenantHeader(tenantId),
      body: JSON.stringify({ decisiones }),
    });
    return normalizarActualizados(raw);
  } catch (e) {
    throw aErrorDeLlamada(e);
  }
};

const obtenerContenidoArchivo: FuenteCargaDocumentos['obtenerContenidoArchivo'] = async (loteId, archivoId, signal, tenantId) => {
  try {
    const res = await fetch(apiUrl(rutaLote(loteId, `/archivos/${encodeURIComponent(archivoId)}/contenido`)), {
      headers: tenantHeader(tenantId),
      signal,
    });
    if (!res.ok) throw aErrorCarga(res.status, await res.text().catch(() => ''));
    const tipo = tipoVisible(res.headers.get('content-type'));
    if (!tipo) throw new ErrorCargaDocumentos(415, 'archivo_tipo_no_visible', TEXTO_VER_NO_VISIBLE);
    // El Blob toma el tipo ya validado de la lista, nunca el que traiga el cuerpo.
    return new Blob([await res.blob()], { type: tipo });
  } catch (e) {
    throw aErrorDeLlamada(e);
  }
};

const confirmarLote: FuenteCargaDocumentos['confirmarLote'] = async (loteId, tenantId) => {
  try {
    await request<void>(rutaLote(loteId, '/confirmar'), { method: 'POST', headers: tenantHeader(tenantId) });
  } catch (e) {
    throw aErrorDeLlamada(e);
  }
};

const obtenerResultado: FuenteCargaDocumentos['obtenerResultado'] = async (loteId, signal, tenantId) => {
  try {
    const raw = await request<unknown>(rutaLote(loteId, '/resultado'), { headers: tenantHeader(tenantId), signal });
    const res = normalizarResultado(raw);
    if (!res) throw new ErrorCargaDocumentos(500, null, 'Respuesta sin resultado');
    return res;
  } catch (e) {
    throw aErrorDeLlamada(e);
  }
};

const reintentarLote: FuenteCargaDocumentos['reintentarLote'] = async (loteId, tenantId) => {
  try {
    await request<void>(rutaLote(loteId, '/reintentar'), { method: 'POST', headers: tenantHeader(tenantId) });
  } catch (e) {
    throw aErrorDeLlamada(e);
  }
};

/** Subida con progreso: `fetch` no lo expone, así que va por XMLHttpRequest (mismo JWT y misma URL). */
const subirZip: FuenteCargaDocumentos['subirZip'] = (loteId, file, onProgreso, signal, tenantId) =>
  new Promise<ResultadoSubidaZip>((resolve, reject) => {
    const xhr = new XMLHttpRequest();
    xhr.open('POST', apiUrl(`${RUTA_LOTES}/${encodeURIComponent(loteId)}/archivos`));
    // Mismas cabeceras que el resto de la fuente (Bearer + X-Tenant-Id): el lote se creó con ellas y sin
    // X-Tenant-Id el Super Admin recibe 404 lote_no_encontrado.
    for (const [nombre, valor] of Object.entries(tenantHeader(tenantId) as Record<string, string>)) {
      xhr.setRequestHeader(nombre, valor);
    }
    xhr.upload.onprogress = (ev) => {
      if (ev.lengthComputable && ev.total > 0) onProgreso(ev.loaded / ev.total);
    };
    xhr.onerror = () => reject(new ErrorCargaDocumentos(0, null, 'Sin conexión'));
    xhr.onabort = () => reject(new DOMException('Cancelado', 'AbortError'));
    xhr.onload = () => {
      if (xhr.status >= 200 && xhr.status < 300) {
        try {
          const r = JSON.parse(xhr.responseText) as Partial<ResultadoSubidaZip>;
          resolve({
            archivos: r.archivos ?? [],
            rechazados: r.rechazados ?? [],
            totalArchivos: r.totalArchivos ?? (r.archivos ?? []).length,
          });
        } catch {
          reject(new ErrorCargaDocumentos(xhr.status, null, 'Respuesta ilegible'));
        }
      } else {
        reject(aErrorCarga(xhr.status, xhr.responseText));
      }
    };
    signal?.addEventListener('abort', () => xhr.abort(), { once: true });
    const form = new FormData();
    form.append('file', file);
    xhr.send(form);
  });

export const fuenteHttpCargaDocumentos: FuenteCargaDocumentos = {
  ...metodosFaltantes,
  descargarPlantilla,
  crearLoteZip,
  subirZip,
  crearLotePorTramite,
  subirArchivoTramite,
  iniciarLote,
  obtenerLote,
  obtenerLoteActivo,
  cancelarLote,
  obtenerRevision,
  guardarDecisiones,
  obtenerContenidoArchivo,
  confirmarLote,
  obtenerResultado,
  reintentarLote,
};
