import type { ArchivosPorTramite } from './archivos';
import type { FuenteCargaDocumentos } from './fuente';
import { ErrorCargaDocumentos } from './zip';

/**
 * Épica #14676 · HU 5.4 — envío del lote «Por trámite»: crea el lote, sube cada archivo a su trámite y
 * lo pasa a la cola con `iniciar`. Si algo falla a medias, el lote se cancela (mejor esfuerzo) para no dejar
 * archivos huérfanos ni un «lote activo» que bloquee el siguiente intento: la persona conserva sus archivos en
 * la ventana y reintenta desde cero. Nada se adjunta a un trámite en esta operación.
 */

/** Subidas simultáneas: suficiente para 100 trámites sin saturar el servidor ni la red de la oficina. */
export const SUBIDAS_SIMULTANEAS = 3;

export const TEXTO_ENVIO_RED = 'No se pudo subir los documentos. Revisa tu conexión e inténtalo de nuevo.';
export const TEXTO_ENVIO_GENERAL = 'No se pudo subir los documentos. No se adjuntó nada. Inténtalo de nuevo.';
export const TEXTO_ENVIO_DEMASIADOS = 'Subiste demasiados documentos para una sola carga. Quita algunos o usa el zip.';
export const TEXTO_INICIAR_FALLA = 'No se pudo iniciar el análisis. Inténtalo de nuevo.';
export const textoArchivoPesa = (nombre: string) => `${nombre} pesa más de lo permitido. Redúcelo y vuelve a subirlo.`;

export interface ParametrosEnvio {
  fuente: FuenteCargaDocumentos;
  instanceIds: readonly string[];
  archivos: ArchivosPorTramite;
  tenantId?: string;
  claveIdempotencia: string;
  signal?: AbortSignal;
  /** Archivos ya subidos / total. */
  onProgreso?: (hechos: number, total: number) => void;
}

/** Error de envío listo para mostrar; conserva `loteActivoId` del 409 `lote_activo`. */
export class ErrorEnvioLote extends Error {
  constructor(
    message: string,
    public readonly codigo: string | null,
    public readonly loteActivoId?: string,
  ) {
    super(message);
    this.name = 'ErrorEnvioLote';
  }
}

function textoDe(e: unknown, nombreArchivo?: string): ErrorEnvioLote {
  if (!(e instanceof ErrorCargaDocumentos)) return new ErrorEnvioLote(TEXTO_ENVIO_RED, null);
  switch (e.codigo) {
    case 'lote_activo':
      return new ErrorEnvioLote(
        'Ya tienes una carga de documentos en curso. Espera a que termine o revísala desde la tarjeta.',
        e.codigo,
        e.loteActivoId,
      );
    case 'excede_tope_archivos':
    case 'excede_tope_total':
      return new ErrorEnvioLote(TEXTO_ENVIO_DEMASIADOS, e.codigo);
    case 'archivo_muy_grande':
      return new ErrorEnvioLote(nombreArchivo ? textoArchivoPesa(nombreArchivo) : TEXTO_ENVIO_GENERAL, e.codigo);
    case 'sin_tramites_elegibles':
      return new ErrorEnvioLote('Ninguno de estos trámites admite cargar documentos ahora. Revisa su estado.', e.codigo);
  }
  if (e.status === 0 || e.status >= 500) return new ErrorEnvioLote(TEXTO_ENVIO_RED, e.codigo);
  return new ErrorEnvioLote(TEXTO_ENVIO_GENERAL, e.codigo);
}

/** `iniciar` con su texto propio; también lo usa «Analizar documentos» del zip. */
export async function iniciarConTexto(fuente: FuenteCargaDocumentos, loteId: string, tenantId?: string): Promise<void> {
  try {
    await fuente.iniciarLote(loteId, tenantId);
  } catch (e) {
    const err = e instanceof ErrorCargaDocumentos ? e : null;
    if (err?.codigo === 'lote_sin_archivos') {
      throw new ErrorEnvioLote('Agrega al menos un documento para analizar.', err.codigo);
    }
    if (err && err.status > 0 && err.status < 500) throw new ErrorEnvioLote(TEXTO_INICIAR_FALLA, err.codigo);
    throw new ErrorEnvioLote(TEXTO_ENVIO_RED, err?.codigo ?? null);
  }
}

/** Crea el lote, sube los archivos e inicia el análisis. Devuelve el id del lote ya en cola. */
export async function enviarLotePorTramite(p: ParametrosEnvio): Promise<string> {
  const { fuente, tenantId, signal } = p;
  const pendientes = Object.entries(p.archivos).flatMap(([instanceId, fs]) => fs.map((file) => ({ instanceId, file })));
  const total = pendientes.length;

  let loteId: string;
  try {
    loteId = (await fuente.crearLotePorTramite(p.instanceIds, p.claveIdempotencia, tenantId)).id;
  } catch (e) {
    throw textoDe(e);
  }

  const cancelarSilencioso = () => void fuente.cancelarLote(loteId, tenantId).catch(() => undefined);

  let hechos = 0;
  let fallo: ErrorEnvioLote | null = null;
  const cola = [...pendientes];
  const trabajador = async () => {
    for (;;) {
      if (fallo || signal?.aborted) return;
      const siguiente = cola.shift();
      if (!siguiente) return;
      try {
        await fuente.subirArchivoTramite(loteId, siguiente.instanceId, siguiente.file, signal, tenantId);
        hechos += 1;
        p.onProgreso?.(hechos, total);
      } catch (e) {
        fallo ??= textoDe(e, siguiente.file.name);
        return;
      }
    }
  };
  p.onProgreso?.(0, total);
  await Promise.all(Array.from({ length: Math.min(SUBIDAS_SIMULTANEAS, Math.max(1, total)) }, trabajador));

  if (signal?.aborted) {
    cancelarSilencioso();
    throw new DOMException('Cancelado', 'AbortError');
  }
  if (fallo) {
    cancelarSilencioso();
    throw fallo;
  }

  try {
    await iniciarConTexto(fuente, loteId, tenantId);
  } catch (e) {
    cancelarSilencioso();
    throw e;
  }
  return loteId;
}
