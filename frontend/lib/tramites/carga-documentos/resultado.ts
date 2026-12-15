/**
 * Épica #14676 · HU 5.7 — resultado de la carga de documentos: tipos del contrato
 * (`GET /lotes/{id}/resultado`, HU #15006), normalización defensiva y los textos exactos del recorrido UX (§3.5).
 */

export type SituacionTramite = 'completo' | 'faltan_documentos' | 'no_editable';

export interface FaltanteResultado {
  docTipo: string;
  etiqueta: string;
  obligatorio: boolean;
  /** Se completa en el trámite (p. ej. prenda): no se carga en lote. */
  pendienteEnTramite: boolean;
  texto: string;
}

export interface ArchivoResultado {
  archivoId: string;
  nombre: string;
  instanceId: string | null;
  tramiteId: string | null;
  placa: string | null;
  docTipo: string | null;
  docTipoEtiqueta: string | null;
  estado: 'cargado' | 'no_cargado';
  motivoCodigo: string | null;
  motivo: string | null;
  reemplazado: boolean;
}

export interface TramiteResultado {
  instanceId: string;
  tramiteId: string;
  placa: string | null;
  procedureId: string;
  cargados: number;
  noCargados: number;
  archivosCargados: ArchivoResultado[];
  archivosNoCargados: ArchivoResultado[];
  situacion: SituacionTramite;
  situacionTexto: string;
  faltantes: FaltanteResultado[];
  /** Solo en el lote de licencias del OT (HU #15067): qué pasó con la licencia del trámite. */
  resultadoLicencia?: 'adjuntada' | 'reemplazada' | 'no_cargada';
}

export interface ResumenResultado {
  cargados: number;
  noCargados: number;
  reemplazados: number;
  tramites: number;
  tramitesCompletos: number;
  tramitesConFaltantes: number;
}

export interface ResultadoLote {
  loteId: string;
  estado: 'completado' | 'completado_parcial';
  terminadoEn: string | null;
  expiraEn: string | null;
  resumen: ResumenResultado;
  porTramite: TramiteResultado[];
  porArchivo: ArchivoResultado[];
}

const str = (v: unknown): string | null => (typeof v === 'string' && v ? v : null);
const num = (v: unknown): number =>
  typeof v === 'number' && Number.isFinite(v) && v > 0 ? Math.floor(v) : 0;
const obj = (v: unknown): Record<string, unknown> =>
  v && typeof v === 'object' ? (v as Record<string, unknown>) : {};
const lista = (v: unknown): unknown[] => (Array.isArray(v) ? v : []);

function normalizarArchivo(raw: unknown): ArchivoResultado {
  const r = obj(raw);
  return {
    archivoId: str(r.archivoId) ?? '',
    nombre: str(r.nombre) ?? '',
    instanceId: str(r.instanceId),
    tramiteId: str(r.tramiteId),
    placa: str(r.placa),
    docTipo: str(r.docTipo),
    docTipoEtiqueta: str(r.docTipoEtiqueta),
    estado: r.estado === 'cargado' ? 'cargado' : 'no_cargado',
    motivoCodigo: str(r.motivoCodigo),
    motivo: str(r.motivo),
    reemplazado: r.reemplazado === true,
  };
}

function normalizarTramite(raw: unknown): TramiteResultado {
  const r = obj(raw);
  const situacion: SituacionTramite =
    r.situacion === 'completo' || r.situacion === 'no_editable' ? r.situacion : 'faltan_documentos';
  const cargadosArr = lista(r.archivosCargados).map(normalizarArchivo);
  const noCargadosArr = lista(r.archivosNoCargados).map(normalizarArchivo);
  return {
    instanceId: str(r.instanceId) ?? '',
    tramiteId: str(r.tramiteId) ?? '',
    placa: str(r.placa),
    procedureId: str(r.procedureId) ?? '',
    cargados: r.cargados === undefined ? cargadosArr.length : num(r.cargados),
    noCargados: r.noCargados === undefined ? noCargadosArr.length : num(r.noCargados),
    archivosCargados: cargadosArr,
    archivosNoCargados: noCargadosArr,
    situacion,
    situacionTexto: str(r.situacionTexto) ?? '',
    faltantes: lista(r.faltantes).map((f) => {
      const x = obj(f);
      return {
        docTipo: str(x.docTipo) ?? '',
        etiqueta: str(x.etiqueta) ?? str(x.docTipo) ?? '',
        obligatorio: x.obligatorio !== false,
        pendienteEnTramite: x.pendienteEnTramite === true,
        texto: str(x.texto) ?? '',
      };
    }),
  };
}

/** Normaliza el 200 del servidor; `null` si no trae el lote (respuesta inservible). */
export function normalizarResultado(raw: unknown): ResultadoLote | null {
  const r = obj(raw);
  const loteId = str(r.loteId);
  if (!loteId) return null;
  const porTramite = lista(r.porTramite).map(normalizarTramite);
  const porArchivo = lista(r.porArchivo).map(normalizarArchivo);
  const s = obj(r.resumen);
  const cargados =
    s.cargados === undefined
      ? porArchivo.filter((a) => a.estado === 'cargado').length
      : num(s.cargados);
  const noCargados =
    s.noCargados === undefined
      ? porArchivo.filter((a) => a.estado === 'no_cargado').length
      : num(s.noCargados);
  const completos =
    s.tramitesCompletos === undefined
      ? porTramite.filter((t) => t.situacion === 'completo').length
      : num(s.tramitesCompletos);
  const tramites = s.tramites === undefined ? porTramite.length : num(s.tramites);
  return {
    loteId,
    estado: r.estado === 'completado' ? 'completado' : 'completado_parcial',
    terminadoEn: str(r.terminadoEn),
    expiraEn: str(r.expiraEn),
    resumen: {
      cargados,
      noCargados,
      reemplazados: num(s.reemplazados),
      tramites,
      tramitesCompletos: completos,
      tramitesConFaltantes: s.tramitesConFaltantes === undefined ? Math.max(0, tramites - completos) : num(s.tramitesConFaltantes),
    },
    porTramite,
    porArchivo,
  };
}

/** Motivos técnicos que el reintento manual puede volver a intentar (los demás no cambian por reintentar). */
export const MOTIVOS_REINTENTABLES: ReadonlySet<string> = new Set(['error_almacenamiento', 'error_tecnico']);

export const esReintentable = (a: Pick<ArchivoResultado, 'estado' | 'motivoCodigo'>): boolean =>
  a.estado === 'no_cargado' && !!a.motivoCodigo && MOTIVOS_REINTENTABLES.has(a.motivoCodigo);

export const archivosNoCargados = (r: ResultadoLote): ArchivoResultado[] => r.porArchivo.filter((a) => a.estado === 'no_cargado');

/** Cuántos no cargados puede reintentar el servidor (solo aplica a `completado_parcial`). */
export const cuantosReintentables = (r: ResultadoLote): number =>
  r.estado === 'completado_parcial' ? r.porArchivo.filter(esReintentable).length : 0;

/**
 * Única regla para separar lo que de verdad «Falta» (obligatorios) de lo opcional (p. ej. el certificado de aduana,
 * que solo aplica a importados). La usan la ventana de carga, la revisión y el resultado.
 */
export function separarObligatorios<T extends { obligatorio: boolean }>(
  items: readonly T[],
): { obligatorios: T[]; opcionales: T[] } {
  return {
    obligatorios: items.filter((i) => i.obligatorio),
    opcionales: items.filter((i) => !i.obligatorio),
  };
}

/** Línea de «Faltan» de un trámite: los obligatorios (con su texto si se completan en el trámite) y los opcionales aparte. */
export interface FaltanteLinea {
  clave: string;
  texto: string;
  opcional: boolean;
}
export function lineasFaltantes(t: TramiteResultado): FaltanteLinea[] {
  return t.faltantes.map((f) => ({
    clave: f.docTipo || f.etiqueta,
    texto: f.pendienteEnTramite ? `${f.etiqueta}: ${f.texto || TEXTO_SE_COMPLETA_EN_TRAMITE}` : f.etiqueta,
    opcional: !f.obligatorio,
  }));
}

/** Motivo en texto claro: manda el del servidor; sin él, el de la tabla del recorrido por código. */
export function textoMotivo(a: Pick<ArchivoResultado, 'motivo' | 'motivoCodigo'>): string {
  if (a.motivo) return a.motivo;
  return (a.motivoCodigo && MOTIVO_POR_CODIGO[a.motivoCodigo]) || TEXTO_MOTIVO_GENERICO;
}

// --- Textos (recorrido UX §3.5) ---------------------------------------------------------------------------------
export const TITULO_RESULTADO = 'Carga terminada';
export const TITULO_CARGANDO = 'Cargando documentos';
export const AYUDA_RESULTADO =
  'Cada documento quedó en su trámite, con su bitácora y el veredicto OCR guardado en el documento.';
export const TEXTO_CARGANDO_RESULTADO = 'Cargando documentos…';
export const TEXTO_SIGUE_EN_SEGUNDO_PLANO = 'Sigue en segundo plano. Puedes cerrar esta ventana.';
export const TEXTO_ABRIENDO_RESULTADO = 'Abriendo el resultado…';
export const TEXTO_SE_COMPLETA_EN_TRAMITE = 'Se completa en el trámite.';
export const TEXTO_SIN_OBLIGATORIOS_PENDIENTES = 'Sin documentos obligatorios pendientes.';
export const TEXTO_MOTIVO_GENERICO = 'No se pudo cargar. Inténtalo de nuevo desde el trámite.';
export const TEXTO_ERROR_RESULTADO = 'No se pudo abrir el resultado. Inténtalo de nuevo.';
export const TEXTO_FALLO_TOTAL =
  'No se pudo completar la carga. Lo que ya entró aparece en cada trámite.';
export const TEXTO_RESULTADO_EXPIRADO = 'El resultado ya no está disponible.';
export const TEXTO_RESULTADO_NO_DISPONIBLE =
  'El resultado todavía no está disponible. Inténtalo en unos segundos.';
export const TEXTO_RESULTADO_CANCELADO = 'Esta carga se descartó: no hay resultado que mostrar.';
export const TEXTO_SIN_DOCUMENTOS = 'No hay documentos en esta carga.';
export const TEXTO_REINTENTO_RESULTADO_FALLA =
  'No se pudo reintentar. Inténtalo de nuevo en unos minutos.';
export const TEXTO_REINTENTO_NO_DISPONIBLE =
  'El reintento todavía no está disponible. Lo que ya entró queda guardado.';
export const TEXTO_REINTENTO_NO_APLICA = 'Ya no hay pendientes que reintentar.';
export const TITULO_NO_CARGARON = 'No se cargaron';
export const TITULO_FALTANTES = 'Lo que le sigue faltando a cada trámite';

export const textoCifraCargados = (n: number) => (n === 1 ? 'cargado' : 'cargados');
export const textoCifraNoCargados = (n: number) => (n === 1 ? 'no cargado' : 'no cargados');
export const textoCifraTramites = (n: number) => (n === 1 ? 'trámite' : 'trámites');
export const textoReemplazados = (n: number) =>
  n === 1 ? '1 reemplazó un documento anterior' : `${n.toLocaleString('es-CO')} reemplazaron uno anterior`;
export const textoTramitesCompletos = (completos: number, faltantes: number) =>
  `${completos.toLocaleString('es-CO')} ${completos === 1 ? 'completo' : 'completos'} · ${faltantes.toLocaleString('es-CO')} con faltantes`;
export const textoTodoCargado = (n: number) =>
  n === 1 ? 'Se cargó el documento.' : `Se cargaron los ${n.toLocaleString('es-CO')} documentos.`;
export const textoAvanceConfirmacion = (x: number, y: number) =>
  `${x.toLocaleString('es-CO')} de ${y.toLocaleString('es-CO')} ${y === 1 ? 'documento' : 'documentos'}`;
export const textoReintentar = (n: number) =>
  n === 1 ? 'Reintentar 1 pendiente' : `Reintentar ${n.toLocaleString('es-CO')} pendientes`;
export const textoCerrarCarga = (cargados: number, tramites: number, noCargados: number) =>
  noCargados > 0
    ? `Se cargaron ${cargados.toLocaleString('es-CO')} ${cargados === 1 ? 'documento' : 'documentos'}; ${noCargados.toLocaleString('es-CO')} no entraron.`
    : `Se cargaron ${cargados.toLocaleString('es-CO')} ${cargados === 1 ? 'documento' : 'documentos'} en ${tramites.toLocaleString('es-CO')} ${tramites === 1 ? 'trámite' : 'trámites'}.`;

/** Anuncio de la región viva al llegar el resultado. */
export const anuncioResultado = (r: ResumenResultado): string =>
  r.noCargados > 0
    ? `Carga terminada: ${r.cargados.toLocaleString('es-CO')} cargados y ${r.noCargados.toLocaleString('es-CO')} no cargados.`
    : `Carga terminada: ${textoTodoCargado(r.cargados)}`;

/** Motivos del recorrido §3.5 por código (respaldo si el servidor no manda `motivo`). */
export const MOTIVO_POR_CODIGO: Readonly<Record<string, string>> = {
  desmarcado_por_usuario: 'Lo desmarcaste.',
  ya_cargado: 'Ya estaba cargado; no se reemplazó.',
  ya_cargado_flito: 'Ya lo cargó otra persona o proceso primero; no se puede reemplazar.',
  sin_tipo: 'Sin tipo asignado.',
  sin_tramite: 'No encontramos este trámite entre los seleccionados.',
  carpeta_no_seleccionada: 'No encontramos este trámite entre los seleccionados.',
  tramite_no_necesita: 'El trámite ya no necesita este documento.',
  estado_no_editable: 'El trámite ya no admite cambios.',
  prenda_sin_decision: 'Falta la decisión de prenda en el trámite.',
  tipo_no_cargable: 'Este tipo de documento se completa en el trámite.',
  tramite_no_disponible: 'El trámite ya no está disponible.',
  ocr_no_coincide: 'No coincide con el trámite (lo desmarcaste).',
  ocr_tipo_invalido: 'El documento no corresponde al tipo elegido.',
  ocr_varios_documentos: 'El archivo trae varios documentos.',
  error_almacenamiento: 'No se pudo adjuntar. Inténtalo de nuevo desde el trámite.',
  archivo_corrupto: 'El archivo está protegido o dañado.',
  archivo_no_encontrado: 'No encontramos el archivo. Súbelo de nuevo en otra carga.',
  error_tecnico: 'No se pudo adjuntar. Inténtalo de nuevo desde el trámite.',
};

/** Enlace al trámite (misma ruta que «Abrir trámite» de la ventana de carga). */
export const hrefTramite = (instanceId: string) => `/tramites/${encodeURIComponent(instanceId)}`;
