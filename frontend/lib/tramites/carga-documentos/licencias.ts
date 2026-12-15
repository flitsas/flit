import type {
  AsignadoPor,
  CotejoCampoLicencia,
  CotejoLicencia,
  LicenciaVigenteTramite,
  OrigenLicencia,
} from './licencias-fila';
import type { ItemRevision, RevisionLote, TramiteRevision } from './revision';
import type { ArchivoResultado, ResultadoLote, TramiteResultado } from './resultado';
import type { TramiteMarcado } from './tipos';

/**
 * Épica #14676 · HU #15067 — la carga de LICENCIAS DE TRÁNSITO en bloque desde la bandeja del OT. Aquí vive lo que no es
 * pantalla: los textos exactos del diseño (`docs/design/epica-14676-ot-licencias-recorrido.md`), la elegibilidad del botón,
 * la normalización del contrato (`/api/v1/admin/ot/licencias/lotes`) al mismo modelo que ya pinta la revisión de la
 * compañía, y la regla «una licencia por trámite». Sin React.
 */

export const DOC_TIPO_LICENCIA = 'licencia_transito';
/** Tope de trámites por carga (el mismo de la compañía). */
export const MAX_TRAMITES_LICENCIAS = 100;
export const MAX_PDF_MB_LICENCIAS = 20;

// ---------------------------------------------------------------------------------------------------------------
// Elegibilidad y botón «Cargar licencias»

/** Un trámite de la bandeja del OT con lo que la ventana necesita (id = instanceId). */
export interface TramiteLicencia extends Pick<TramiteMarcado, 'id' | 'referenceNumber' | 'placa' | 'estado'> {
  vin: string | null;
}

/** Solo Entregado o Aprobado admiten la licencia (la misma regla del adjunto individual). */
export function esElegibleParaLicencia(t: Pick<TramiteLicencia, 'estado'>): boolean {
  const e = t.estado.trim().toLowerCase();
  return e === 'entregado' || e === 'aprobado';
}

export interface SeleccionLicencias {
  entran: TramiteLicencia[];
  noElegibles: number;
  excedidos: number;
}

export function resolverSeleccionLicencias(
  marcados: readonly TramiteLicencia[],
  max: number = MAX_TRAMITES_LICENCIAS,
): SeleccionLicencias {
  const elegibles = marcados.filter(esElegibleParaLicencia);
  return {
    entran: elegibles.slice(0, max),
    noElegibles: marcados.length - elegibles.length,
    excedidos: Math.max(0, elegibles.length - max),
  };
}

export const TEXTO_BOTON_LICENCIAS = 'Cargar licencias';
export const TEXTO_LICENCIAS_SIN_ELEGIBLES = 'Solo se cargan licencias en trámites Entregados o Aprobados.';
export const TEXTO_LICENCIAS_QUIPUX = 'Tu organismo radica con Quipux: aquí no se cargan licencias.';
export const TEXTO_LICENCIAS_PREPARANDO = 'Preparando…';
export const TEXTO_LICENCIAS_NO_PREPARO = 'No se pudo preparar la carga. Inténtalo de nuevo.';

/** «Cargar licencias» o, con no elegibles entre los marcados, «Cargar licencias (N de M)». */
export const etiquetaBotonLicencias = (entran: number, marcados: number): string =>
  entran > 0 && entran < marcados ? `${TEXTO_BOTON_LICENCIAS} (${entran} de ${marcados})` : TEXTO_BOTON_LICENCIAS;

/** Motivo por el que el botón va deshabilitado; `null` = habilitado. `marcadosConocidos`: se sabe el estado de cada marcado. */
export function motivoBotonLicencias(p: {
  quipux: boolean;
  marcadosConocidos: boolean;
  elegibles: number;
}): string | null {
  if (p.quipux) return TEXTO_LICENCIAS_QUIPUX;
  if (p.marcadosConocidos && p.elegibles === 0) return TEXTO_LICENCIAS_SIN_ELEGIBLES;
  return null;
}

export const tituloVentanaLicencias = (n: number) => `Cargar licencias · ${n} trámite${n === 1 ? '' : 's'}`;
export const TEXTO_AYUDA_LICENCIAS =
  'Suelta las licencias en PDF (máx. 20 MB). Las asignamos al trámite por el ID, la placa o el VIN del nombre, o por lo que leemos en el documento.';
export const textoNoElegiblesLicencias = (n: number) =>
  n === 1
    ? '1 trámite no entra: solo se cargan licencias en trámites Entregados o Aprobados.'
    : `${n} trámites no entran: solo se cargan licencias en trámites Entregados o Aprobados.`;
export const textoExcedidosLicencias = () => 'Entran los primeros 100; el resto quedó marcado en la bandeja.';
export const TEXTO_ANALIZAR_LICENCIAS = 'Analizar licencias';
export const TEXTO_ANADE_UNA = 'Añade al menos una licencia.';
export const TEXTO_ENVIANDO_LICENCIAS = 'Enviando tus licencias a analizar…';
export const TEXTO_SUELTA_LICENCIAS = 'Suelta aquí o';
export const TEXTO_SOLO_PDF = 'solo se admite PDF.';
export const textoSoloPdf = (nombre: string) => `${nombre}: solo se admite PDF.`;
export const textoPesaMucho = (nombre: string, mb: number) => `${nombre}: pesa más de ${mb} MB.`;
export const textoYaAnadiste = (nombre: string) => `${nombre}: ya lo añadiste.`;
export const TEXTO_LICENCIAS_DEMASIADAS = 'Subiste demasiadas licencias para una sola carga. Quita algunas.';
export const TEXTO_LICENCIAS_RED = 'No se pudo subir los documentos. Revisa tu conexión e inténtalo de nuevo.';
export const TEXTO_LICENCIAS_GENERAL = 'No se pudo subir los documentos. No se adjuntó nada. Inténtalo de nuevo.';
export const TEXTO_LICENCIAS_SIN_ELEGIBLES_CARGA = 'Ninguno de estos trámites admite licencia ahora. Revisa su estado.';
export const TEXTO_LICENCIAS_TRAMITES_TITULO = 'Trámites de la carga';
export const textoArchivosContador = (n: number) => `${n} archivos`;

/** Validación previa en el navegador (ayuda de UX; manda el servidor). Un texto por archivo rechazado. */
export function clasificarLicencias(
  nuevos: readonly File[],
  yaAnadidos: readonly File[],
  maxMb: number = MAX_PDF_MB_LICENCIAS,
): { aceptados: File[]; errores: string[] } {
  const clave = (f: File) => `${f.name.toLowerCase()}|${f.size}`;
  const vistos = new Set(yaAnadidos.map(clave));
  const aceptados: File[] = [];
  const errores: string[] = [];
  for (const f of nuevos) {
    const esPdf = f.name.toLowerCase().endsWith('.pdf') || f.type.toLowerCase() === 'application/pdf';
    if (!esPdf) errores.push(textoSoloPdf(f.name));
    else if (f.size === 0) errores.push(`${f.name}: el archivo está vacío.`);
    else if (f.size > maxMb * 1024 * 1024) errores.push(textoPesaMucho(f.name, maxMb));
    else if (vistos.has(clave(f))) errores.push(textoYaAnadiste(f.name));
    else {
      vistos.add(clave(f));
      aceptados.push(f);
    }
  }
  return { aceptados, errores };
}

// ---------------------------------------------------------------------------------------------------------------
// Textos de la revisión (variante licencias)

export const AYUDA_REVISION_LICENCIAS =
  'Marca las licencias que se cargan. Lo dudoso viene desmarcado. Nada se adjunta hasta que confirmes.';
export const TEXTO_OCR_APAGADO_REVISION =
  'La lectura OCR está apagada: las licencias se asignan por el nombre del archivo.';
export const TEXTO_MARCA_AL_MENOS_UNA = 'Marca al menos una licencia';
export const TEXTO_CARGANDO_LICENCIAS = 'Cargando licencias…';
export const TEXTO_SIN_ASIGNAR = 'Sin asignar';
export const TEXTO_SIN_ASIGNAR_AYUDA = 'No supimos de qué trámite son. Elige el trámite en cada una.';
export const TEXTO_ASIGNAR_A_TRAMITE = 'Asignar a trámite…';
export const TEXTO_YA_TIENE_UNA_OPCION = ' · ya tiene una';
export const textoSinLicenciaEnCarga = (n: number) => `Sin licencia en esta carga (${n})`;
export const textoMarcadasLicencias = (c: number, t: number, n: number) =>
  `${c.toLocaleString('es-CO')} de ${t.toLocaleString('es-CO')} ${t === 1 ? 'licencia marcada' : 'licencias marcadas'} · ${n.toLocaleString('es-CO')} ${n === 1 ? 'trámite' : 'trámites'}`;
export const textoBotonCargarLicencias = (c: number, reemplazos: number) =>
  c === 0
    ? TEXTO_MARCA_AL_MENOS_UNA
    : `${c === 1 ? 'Cargar 1 licencia' : `Cargar ${c.toLocaleString('es-CO')} licencias`}${reemplazos > 0 ? ` (${reemplazos} ${reemplazos === 1 ? 'reemplazo' : 'reemplazos'})` : ''}`;
export const textoReemplazosLicencias = (r: number) =>
  `Se ${r === 1 ? 'reemplazará 1 licencia que ya estaba cargada' : `reemplazarán ${r} licencias que ya estaban cargadas`}.`;
export const textoEsperanTramite = (n: number) =>
  n === 1 ? '1 licencia espera que elijas su trámite.' : `${n} licencias esperan que elijas su trámite.`;
export const textoSeDesmarco = (nombre: string) => `Se desmarcó ${nombre}.`;
export const TEXTO_REPETIDA_AYUDA = 'Subiste dos archivos para este trámite. Marca el que sirve.';
export const TEXTO_YA_TIENE_UNA_LICENCIA = 'Este trámite ya tiene una licencia.';
export const textoSeReemplazaraLicencia = (actual: string) => `Se reemplazará “${actual}” por este archivo.`;

// ---------------------------------------------------------------------------------------------------------------
// Resultado

export const TEXTO_SIGUEN_EN_SU_ESTADO = 'Los trámites siguen en su estado.';
export const textoLicenciasAdjuntadas = (n: number) =>
  `${n.toLocaleString('es-CO')} ${n === 1 ? 'licencia adjuntada' : 'licencias adjuntadas'}. ${TEXTO_SIGUEN_EN_SU_ESTADO}`;
export const textoDeEllasReemplazaron = (m: number) =>
  `De ellas, ${m.toLocaleString('es-CO')} ${m === 1 ? 'reemplazó la que ya tenía' : 'reemplazaron la que ya tenían'}.`;
export const TEXTO_NINGUNA_ADJUNTADA = 'No se adjuntó ninguna licencia.';
export const TEXTO_RESULTADO_ADJUNTADA = 'Adjuntada';
export const TEXTO_RESULTADO_REEMPLAZADA = 'Reemplazada';
export const textoNoSeCargo = (motivo: string) => `No se cargó: ${motivo}`;
export const TEXTO_TRAMITES_DE_LA_CARGA = 'Trámites de la carga';

// ---------------------------------------------------------------------------------------------------------------
// Normalización del contrato

const str = (v: unknown): string | null => (typeof v === 'string' && v ? v : null);
const bool = (v: unknown): boolean => v === true;
const obj = (v: unknown): Record<string, unknown> => (v && typeof v === 'object' ? (v as Record<string, unknown>) : {});
const lista = (v: unknown): unknown[] => (Array.isArray(v) ? v : []);
const nonNegInt = (v: unknown): number => (typeof v === 'number' && Number.isFinite(v) && v > 0 ? Math.floor(v) : 0);

const ASIGNADO: ReadonlySet<string> = new Set(['nombre_id', 'nombre_placa', 'nombre_vin', 'ocr_placa', 'ocr_vin', 'fila', 'manual', 'ninguno']);
const ORIGENES: ReadonlySet<string> = new Set(['ot', 'compania', 'externo']);

function campoCotejo(raw: unknown): CotejoCampoLicencia {
  const r = obj(raw);
  return { esperado: str(r.esperado), leido: str(r.leido), coincide: typeof r.coincide === 'boolean' ? r.coincide : null };
}

function normalizarCotejo(raw: unknown): CotejoLicencia | null {
  if (!raw || typeof raw !== 'object') return null;
  const r = raw as Record<string, unknown>;
  const parece = r.parecerLicencia ?? r.pareceLicencia;
  return { parece: typeof parece === 'boolean' ? parece : null, placa: campoCotejo(r.placa), vin: campoCotejo(r.vin) };
}

/** Un archivo de la revisión de licencias, en el modelo que pinta la revisión de la compañía (con `licencia` aparte). */
export function normalizarItemLicencia(raw: unknown): ItemRevision | null {
  if (!raw || typeof raw !== 'object') return null;
  const r = raw as Record<string, unknown>;
  const archivoId = str(r.archivoId);
  if (!archivoId) return null;
  const c = r.conflicto && typeof r.conflicto === 'object' ? (r.conflicto as Record<string, unknown>) : null;
  const o = r.ocr && typeof r.ocr === 'object' ? (r.ocr as Record<string, unknown>) : null;
  const asignadoPor: AsignadoPor = typeof r.asignadoPor === 'string' && ASIGNADO.has(r.asignadoPor) ? (r.asignadoPor as AsignadoPor) : 'ninguno';
  const origen: OrigenLicencia | null = c && typeof c.origen === 'string' && ORIGENES.has(c.origen) ? (c.origen as OrigenLicencia) : null;
  const ocrOk = o && typeof o.ok === 'boolean' ? o.ok : null;
  return {
    archivoId,
    nombre: str(r.nombre) ?? archivoId,
    tamanoBytes: nonNegInt(r.tamanoBytes),
    mimetype: 'application/pdf',
    carpeta: null,
    instanceId: str(r.instanceId),
    docTipo: DOC_TIPO_LICENCIA,
    origenTipo: asignadoPor === 'manual' ? 'manual' : asignadoPor === 'ninguno' ? 'ninguno' : 'nombre',
    marcado: bool(r.marcado),
    marcable: r.marcable !== false,
    reemplazar: bool(r.reemplazar),
    motivoCodigo: str(r.motivoCodigo),
    motivo: str(r.motivo),
    esError: bool(r.esError),
    // Toda licencia vigente se puede reemplazar (también la de FLITO o la de la compañía): `esFlito` no aplica aquí.
    conflicto: c
      ? { adjuntoId: '', nombreArchivo: str(c.nombreArchivoVigente) ?? '', esFlito: false, reemplazable: c.reemplazable !== false }
      : null,
    ocr: o ? { estado: str(o.estado), ok: ocrOk, mensaje: str(o.mensaje) } : null,
    ocrStatus: ocrOk === true ? 'verified' : ocrOk === false ? 'rejected' : null,
    ocrReason: null,
    puedeElegirTipo: false,
    puedeElegirTramite: bool(r.puedeElegirTramite),
    licencia: { asignadoPor, cotejo: normalizarCotejo(r.cotejo), origenVigente: origen },
  };
}

/** `GET …/revision` del lote de licencias → `RevisionLote` (el modelo de la revisión de la compañía). */
export function normalizarRevisionLicencias(raw: unknown): RevisionLote | null {
  const r = obj(raw);
  const id = str(r.id);
  if (!id) return null;
  const items: Record<string, ItemRevision> = {};
  const orden: string[] = [];
  const agregar = (x: unknown): string | null => {
    const it = normalizarItemLicencia(x);
    if (!it) return null;
    if (!items[it.archivoId]) orden.push(it.archivoId);
    items[it.archivoId] = it;
    return it.archivoId;
  };
  const tramites: TramiteRevision[] = lista(r.tramites)
    .map((t): TramiteRevision | null => {
      const o = obj(t);
      const instanceId = str(o.instanceId);
      if (!instanceId) return null;
      const v = o.licenciaVigente && typeof o.licenciaVigente === 'object' ? (o.licenciaVigente as Record<string, unknown>) : null;
      return {
        instanceId,
        id: str(o.id) ?? instanceId,
        placa: str(o.placa),
        vin: str(o.vin),
        procedureId: '',
        editable: true,
        faltantes: [],
        opcionesTipo: [],
        avisos: [],
        archivoIds: lista(o.archivos).map(agregar).filter((x): x is string => !!x),
        licenciaVigente: v
          ? {
              nombreArchivo: str(v.nombreArchivo) ?? '',
              origen: typeof v.origen === 'string' && ORIGENES.has(v.origen) ? (v.origen as OrigenLicencia) : 'compania',
              reemplazable: v.reemplazable !== false,
            }
          : null,
      };
    })
    .filter((t): t is TramiteRevision => !!t);
  lista(r.sinAsignar).forEach(agregar);
  return { id, estado: str(r.estado) ?? 'listo_revision', ocrHabilitado: r.ocrHabilitado !== false, tramites, items, orden };
}

/** Respuesta del PATCH: los archivos reevaluados. */
export function normalizarActualizadosLicencias(raw: unknown): ItemRevision[] {
  return lista(obj(raw).actualizados)
    .map(normalizarItemLicencia)
    .filter((x): x is ItemRevision => !!x);
}

function archivoResultado(raw: unknown): ArchivoResultado {
  const r = obj(raw);
  return {
    archivoId: str(r.archivoId) ?? '',
    nombre: str(r.nombre) ?? '',
    instanceId: str(r.instanceId),
    tramiteId: str(r.tramiteId),
    placa: str(r.placa),
    docTipo: DOC_TIPO_LICENCIA,
    docTipoEtiqueta: 'Licencia de Tránsito',
    estado: r.estado === 'cargado' ? 'cargado' : 'no_cargado',
    motivoCodigo: str(r.motivoCodigo),
    motivo: str(r.motivo),
    reemplazado: r.reemplazado === true,
  };
}

/** `GET …/resultado` del lote de licencias → `ResultadoLote` (con el resultado por trámite en `licencia`). */
export function normalizarResultadoLicencias(raw: unknown): ResultadoLote | null {
  const r = obj(raw);
  const loteId = str(r.loteId);
  if (!loteId) return null;
  const porArchivo = lista(r.porArchivo).map(archivoResultado);
  const porTramite: TramiteResultado[] = lista(r.porTramite).map((t) => {
    const o = obj(t);
    const archivos = lista(o.archivos).map(archivoResultado);
    const cargados = archivos.filter((a) => a.estado === 'cargado');
    const no = archivos.filter((a) => a.estado === 'no_cargado');
    const resultado = o.resultado === 'adjuntada' || o.resultado === 'reemplazada' ? o.resultado : 'no_cargada';
    return {
      instanceId: str(o.instanceId) ?? '',
      tramiteId: str(o.tramiteId) ?? '',
      placa: str(o.placa),
      procedureId: '',
      cargados: cargados.length,
      noCargados: no.length,
      archivosCargados: cargados,
      archivosNoCargados: no,
      situacion: 'completo',
      situacionTexto: '',
      faltantes: [],
      resultadoLicencia: resultado,
    };
  });
  const s = obj(r.resumen);
  const cargados = s.cargados === undefined ? porArchivo.filter((a) => a.estado === 'cargado').length : nonNegInt(s.cargados);
  const noCargados = s.noCargados === undefined ? porArchivo.filter((a) => a.estado === 'no_cargado').length : nonNegInt(s.noCargados);
  return {
    loteId,
    estado: r.estado === 'completado' ? 'completado' : 'completado_parcial',
    terminadoEn: str(r.terminadoEn),
    expiraEn: str(r.expiraEn),
    resumen: {
      cargados,
      noCargados,
      reemplazados: nonNegInt(s.reemplazados),
      tramites: s.tramites === undefined ? porTramite.length : nonNegInt(s.tramites),
      tramitesCompletos: porTramite.filter((t) => t.resultadoLicencia !== 'no_cargada').length,
      tramitesConFaltantes: porTramite.filter((t) => t.resultadoLicencia === 'no_cargada').length,
    },
    porTramite,
    porArchivo,
  };
}

// ---------------------------------------------------------------------------------------------------------------
// Una licencia por trámite

/**
 * Marcar una licencia desmarca la otra del mismo trámite (comportamiento tipo radio; el servidor rechaza dos marcadas con
 * `decision_no_marcable`). Devuelve los archivos que hay que desmarcar junto con el marcado. Desmarcar nunca arrastra a otros.
 */
export function archivosADesmarcar(items: Readonly<Record<string, ItemRevision>>, archivoId: string, incluir: boolean): ItemRevision[] {
  if (!incluir) return [];
  const it = items[archivoId];
  if (!it?.instanceId) return [];
  return Object.values(items).filter((o) => o.archivoId !== archivoId && o.instanceId === it.instanceId && o.marcado);
}

export type { LicenciaVigenteTramite };

/** Código local: la «repetida» cuya pareja ya está marcada (no pide nada más). */
export const MOTIVO_REPETIDA_RESUELTA = 'repetida_resuelta';
export const TEXTO_SE_CARGA_LA_OTRA = 'Se carga la otra.';

/**
 * «Repetida» ya resuelta: cuando una de las dos está marcada, la marcada no lleva el aviso y la otra solo dice que se
 * carga la otra. Si ninguna está marcada, ambas siguen pidiendo que se elija. Devuelve el mismo objeto si nada cambia.
 */
export function reconciliarRepetidas(items: Record<string, ItemRevision>): Record<string, ItemRevision> {
  const lista = Object.values(items);
  let sig: Record<string, ItemRevision> | null = null;
  for (const it of lista) {
    if (it.motivoCodigo !== 'repetida' || !it.instanceId) continue;
    const hayMarcada = lista.some((o) => o.archivoId !== it.archivoId && o.instanceId === it.instanceId && o.marcado);
    const cambio: ItemRevision | null = it.marcado
      ? { ...it, motivoCodigo: null, motivo: null }
      : hayMarcada
        ? { ...it, motivoCodigo: MOTIVO_REPETIDA_RESUELTA, motivo: TEXTO_SE_CARGA_LA_OTRA }
        : null;
    if (cambio) (sig ??= { ...items })[it.archivoId] = cambio;
  }
  return sig ?? items;
}

// --- Resultado y progreso en palabras de licencias (en el resultado ya no hay nada que marcar) --------------------
const MOTIVO_RESULTADO_LICENCIA: Readonly<Record<string, string>> = {
  repetida: 'había dos licencias para este trámite.',
  sin_tramite: 'no supimos de qué trámite era.',
  desmarcado_por_usuario: 'la desmarcaste.',
  estado_invalido: 'el trámite ya no está Entregado ni Aprobado.',
  quipux_solo_lectura: 'tu organismo radica con Quipux.',
  tramite_no_disponible: 'el trámite ya no está disponible.',
  no_es_licencia: 'no parecía una licencia de tránsito.',
  otro_vehiculo: 'parecía de otro vehículo.',
  ya_cargado: 'el trámite ya tenía una licencia y no la reemplazaste.',
  analisis_pendiente: 'no alcanzó a analizarse.',
  error_almacenamiento: 'falló la subida. Inténtalo de nuevo.',
  archivo_corrupto: 'el archivo está protegido o dañado.',
  archivo_no_encontrado: 'no encontramos el archivo.',
};

/** Motivo de «No se cargó» en el resultado: texto propio por código (el del servidor era de la revisión). */
export function motivoResultadoLicencia(a: { motivo: string | null; motivoCodigo: string | null }): string | null {
  return (a.motivoCodigo && MOTIVO_RESULTADO_LICENCIA[a.motivoCodigo]) || null;
}

export const TITULO_CARGANDO_LICENCIAS = 'Cargando licencias';
export const ETIQUETA_AVANCE_LICENCIAS = 'Avance de la carga de licencias';
export const textoAvanceLicencias = (x: number, y: number) =>
  `${x.toLocaleString('es-CO')} de ${y.toLocaleString('es-CO')} ${y === 1 ? 'licencia' : 'licencias'}`;

const clavePendientes = (loteId: string) => `flit.licencias.marcadas.${loteId}`;
/** Cuántas licencias se confirmaron: el avance cuenta solo las marcadas, no todos los PDF subidos. */
export function recordarMarcadasLicencias(loteId: string, n: number): void {
  try {
    window.sessionStorage.setItem(clavePendientes(loteId), String(n));
  } catch {
    /* sin almacenamiento: el avance usa el total del servidor */
  }
}
export function marcadasLicencias(loteId: string): number | null {
  try {
    const n = Number(window.sessionStorage.getItem(clavePendientes(loteId)));
    return Number.isInteger(n) && n > 0 ? n : null;
  } catch {
    return null;
  }
}
