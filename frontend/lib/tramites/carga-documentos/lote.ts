/**
 * Épica #14676 · HU 5.4 — el lote de carga de documentos tal como lo ve la tarjeta flotante: estados,
 * avance, textos y la decisión de cuándo seguir consultando. Contrato: `GET /lotes/{id}` y `GET /lotes/activo`
 * (HU #15003). La revisión (`/revision`) es de la HU 5.5.
 */

export type EstadoLoteCarga =
  | 'subiendo'
  | 'en_cola'
  | 'analizando'
  | 'listo_revision'
  | 'confirmando'
  | 'completado'
  | 'completado_parcial'
  | 'fallido'
  | 'cancelado'
  | 'expirado';

export interface AvanceLoteCarga {
  archivosTotal: number;
  archivosAnalizados: number;
  archivosConError: number;
  tramitesTotal: number;
  /** Analizados + con error: el numerador del avance («40 de 100»). */
  archivosProcesados: number;
  /** HU 5.7: avance de la confirmación (solo los trae el servidor tras confirmar). */
  archivosAdjuntados?: number;
  archivosNoCargados?: number;
  archivosPorConfirmar?: number;
}

/** Tipo de lote: documentos entre trámites (compañía) o licencias de tránsito del OT (HU #15067). */
export type TipoLote = 'documentos' | 'licencias_ot';
export const TIPO_LOTE_LICENCIAS: TipoLote = 'licencias_ot';

export interface LoteCarga {
  id: string;
  /** Ausente = `documentos` (servidores anteriores a la HU #15066). */
  tipo?: TipoLote;
  estado: EstadoLoteCarga;
  origen: 'porTramite' | 'zip' | string;
  totalTramites: number;
  avance: AvanceLoteCarga;
  /** Vence sin actividad (7 días); null en estados terminales. */
  venceSinActividadEn: string | null;
}

const ESTADOS: ReadonlySet<string> = new Set<EstadoLoteCarga>([
  'subiendo',
  'en_cola',
  'analizando',
  'listo_revision',
  'confirmando',
  'completado',
  'completado_parcial',
  'fallido',
  'cancelado',
  'expirado',
]);

const num = (v: unknown): number => (typeof v === 'number' && Number.isFinite(v) && v > 0 ? Math.floor(v) : 0);

/** Normaliza la respuesta del servidor; un estado desconocido se trata como `analizando` (sigue consultando). */
export function normalizarLote(raw: unknown): LoteCarga | null {
  if (!raw || typeof raw !== 'object') return null;
  const r = raw as Record<string, unknown>;
  // `POST /lotes` envuelve el lote en `{ lote }`; los GET lo devuelven directo.
  if (r.lote && typeof r.lote === 'object') return normalizarLote(r.lote);
  if (typeof r.id !== 'string' || !r.id) return null;
  const a = (r.avance && typeof r.avance === 'object' ? r.avance : {}) as Record<string, unknown>;
  const analizados = num(a.archivosAnalizados);
  const conError = num(a.archivosConError);
  const total = num(a.archivosTotal);
  const procesados =
    a.archivosProcesados === undefined ? analizados + conError : num(a.archivosProcesados);
  return {
    id: r.id,
    ...(r.tipo === TIPO_LOTE_LICENCIAS ? { tipo: TIPO_LOTE_LICENCIAS } : {}),
    estado: typeof r.estado === 'string' && ESTADOS.has(r.estado) ? (r.estado as EstadoLoteCarga) : 'analizando',
    origen: typeof r.origen === 'string' ? r.origen : 'porTramite',
    totalTramites: num(r.totalTramites) || num(a.tramitesTotal),
    avance: {
      archivosTotal: total,
      archivosAnalizados: analizados,
      archivosConError: conError,
      tramitesTotal: num(a.tramitesTotal),
      archivosProcesados: Math.min(procesados, total || procesados),
      ...(a.archivosAdjuntados !== undefined || a.archivosPorConfirmar !== undefined
        ? {
            archivosAdjuntados: num(a.archivosAdjuntados),
            archivosNoCargados: num(a.archivosNoCargados),
            archivosPorConfirmar: num(a.archivosPorConfirmar),
          }
        : {}),
    },
    venceSinActividadEn: typeof r.venceSinActividadEn === 'string' ? r.venceSinActividadEn : null,
  };
}

/** El análisis está corriendo («procesando» del AC). */
export const estaProcesando = (e: EstadoLoteCarga) => e === 'en_cola' || e === 'analizando';

/** Estados en los que ya no hay nada que consultar hasta que la persona actúe. */
export function detieneConsulta(e: EstadoLoteCarga): boolean {
  return !(estaProcesando(e) || e === 'confirmando');
}

/** Avance entero (truncado: no marca 100 % antes de terminar); null si no hay total. */
export function porcentajeAvance(l: LoteCarga): number | null {
  const { archivosTotal: t, archivosProcesados: p } = l.avance;
  if (t <= 0) return null;
  return Math.floor(Math.min(100, (p / t) * 100));
}

/** Siguiente espera de la consulta (ms): base 3 s, crece si el avance no cambia y se duplica ante errores. */
export const ESPERA_BASE_MS = 3_000;
export const ESPERA_MAX_SIN_CAMBIO_MS = 10_000;
export const ESPERA_MAX_ERROR_MS = 30_000;

export function siguienteEspera(actual: number, hubo: 'cambio' | 'sin-cambio' | 'error'): number {
  if (hubo === 'cambio') return ESPERA_BASE_MS;
  if (hubo === 'sin-cambio') return Math.min(ESPERA_MAX_SIN_CAMBIO_MS, Math.round(actual * 1.5));
  return Math.min(ESPERA_MAX_ERROR_MS, actual * 2);
}

export const TITULO_TARJETA_CARGA = 'Carga de documentos';
export const TITULO_TARJETA_LICENCIAS = 'Carga de licencias';
/** Título de la tarjeta flotante: el del lote de licencias del OT lleva «Carga de licencias». */
export const tituloBaseTarjeta = (tipo?: TipoLote) => (tipo === TIPO_LOTE_LICENCIAS ? TITULO_TARJETA_LICENCIAS : TITULO_TARJETA_CARGA);
export const tituloTarjeta = (tramites: number, tipo?: TipoLote) =>
  tramites > 0 ? `${tituloBaseTarjeta(tipo)} · ${tramites} ${tramites === 1 ? 'trámite' : 'trámites'}` : tituloBaseTarjeta(tipo);

export const TEXTO_ANALIZANDO = 'Analizando documentos…';
export const textoAvance = (p: number, t: number) =>
  `${p.toLocaleString('es-CO')} de ${t.toLocaleString('es-CO')} ${t === 1 ? 'documento' : 'documentos'}`;
export const TEXTO_PUEDES_CERRAR = 'Sigue trabajando; te avisamos aquí cuando esté lista.';
/** «12 documentos · 3 trámites»: lo que se va a revisar, visible sin abrir la revisión. */
export const textoResumenLote = (documentos: number, tramites: number) =>
  `${documentos.toLocaleString('es-CO')} ${documentos === 1 ? 'documento' : 'documentos'} · ${tramites.toLocaleString('es-CO')} ${tramites === 1 ? 'trámite' : 'trámites'}`;
export const TEXTO_LISTA = 'Lista para revisar';
export const TEXTO_SUBIENDO_SIN_ANALIZAR = 'Tienes documentos subidos sin analizar.';
export const TEXTO_ADJUNTANDO = 'Adjuntando documentos…';
export const TEXTO_TERMINADA = 'Carga terminada';
export const TEXTO_TERMINADA_PARCIAL = 'Carga terminada con pendientes';
export const TEXTO_FALLO_GENERAL =
  'No pudimos terminar el análisis. Inténtalo de nuevo; si sigue igual, avisa a soporte.';
export const TEXTO_SIN_CONEXION =
  'Perdimos la conexión con el análisis. Sigue en marcha; volvemos a consultar en unos segundos.';
export const TEXTO_CADUCADA =
  'La revisión caducó por llevar 7 días sin actividad. Vuelve a cargar los documentos.';
export const TEXTO_REINTENTO_FALLA =
  'No se pudo reintentar. Descarta la carga y vuelve a cargar los documentos.';
export const TEXTO_CANCELAR_FALLA = 'No se pudo descartar la carga. Inténtalo de nuevo.';
export const TEXTO_NO_CANCELABLE = 'La carga ya se está adjuntando y no se puede descartar.';
export const TEXTO_CONFIRMAR_TITULO = 'Descartar la carga';
export const TEXTO_CONFIRMAR_CUERPO =
  'Se pierde el análisis y no se adjunta nada. Los archivos no se guardan.';
export const TEXTO_LOTE_ACTIVO_EN_CURSO =
  'Ya tienes una carga de documentos en curso. Espera a que termine o revísala desde la tarjeta.';

/** Anuncios exactos de la región viva (se dicen cada 10 % o al cambiar de estado). */
export const anuncioAnalizando = (pct: number) => `Analizando documentos: ${pct} %.`;
export const ANUNCIO_LISTA = 'La revisión está lista.';
export const ANUNCIO_FALLO = 'No pudimos terminar el análisis.';
export const ANUNCIO_INICIO =
  'Estamos analizando tus documentos. Te avisamos aquí cuando la revisión esté lista.';

// --- Mismos textos con la palabra del tipo de lote: en licencias del OT todo dice «licencias» ---------------------
const esLic = (tipo?: TipoLote) => tipo === TIPO_LOTE_LICENCIAS;
export const palabraDocumentos = (tipo?: TipoLote) => (esLic(tipo) ? 'licencias' : 'documentos');
export const textoAnalizandoDe = (tipo?: TipoLote) => (esLic(tipo) ? 'Analizando licencias…' : TEXTO_ANALIZANDO);
export const textoAvanceDe = (p: number, t: number, tipo?: TipoLote) =>
  esLic(tipo)
    ? `${p.toLocaleString('es-CO')} de ${t.toLocaleString('es-CO')} ${t === 1 ? 'licencia' : 'licencias'}`
    : textoAvance(p, t);
export const textoResumenLoteDe = (n: number, tramites: number, tipo?: TipoLote) =>
  esLic(tipo)
    ? `${n.toLocaleString('es-CO')} ${n === 1 ? 'licencia' : 'licencias'} · ${tramites.toLocaleString('es-CO')} ${tramites === 1 ? 'trámite' : 'trámites'}`
    : textoResumenLote(n, tramites);
export const textoAdjuntandoDe = (tipo?: TipoLote) => (esLic(tipo) ? 'Adjuntando licencias…' : TEXTO_ADJUNTANDO);
export const textoSubiendoSinAnalizarDe = (tipo?: TipoLote) =>
  esLic(tipo) ? 'Tienes licencias subidas sin analizar.' : TEXTO_SUBIENDO_SIN_ANALIZAR;
export const anuncioAnalizandoDe = (pct: number, tipo?: TipoLote) =>
  esLic(tipo) ? `Analizando licencias: ${pct} %.` : anuncioAnalizando(pct);
export const anuncioInicioDe = (tipo?: TipoLote) =>
  esLic(tipo) ? 'Estamos analizando tus licencias. Te avisamos aquí cuando la revisión esté lista.' : ANUNCIO_INICIO;
