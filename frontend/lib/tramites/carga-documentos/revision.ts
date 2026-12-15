/**
 * Épica #14676 · HU 5.5 — la revisión del lote («Revisa antes de cargar») tal como la ve la ventana: tipos del
 * contrato (`GET/PATCH /lotes/{id}/revision`), normalización defensiva, decisiones optimistas, contadores, chips y
 * textos. Sin React: lo usan el hook `useRevisionLote` y los componentes.
 */

import { PROCEDURE_TYPES } from '@/lib/constants/procedure-types';
import { documentLabel, TIPOS_CATALOGO_DOCUMENTOS } from '@/lib/tramites/document-labels';
import { separarObligatorios } from './resultado';
import {
  chipLicencia,
  textoMotivoLicencia,
  type DatosLicenciaItem,
  type LicenciaVigenteTramite,
} from './licencias-fila';

export type OrigenTipo = 'nombre' | 'ocr' | 'manual' | 'ninguno';
export type OcrStatus = 'verified' | 'rejected' | 'skipped';

export interface FaltanteRevision {
  docTipo: string;
  label: string;
  obligatorio: boolean;
  cargableEnLote: boolean;
  motivoNoCargable: string | null;
  tieneOcr: boolean;
}

export interface OpcionTipo {
  docTipo: string;
  label: string;
  obligatorio: boolean;
  esBolsa: boolean;
}

export interface AvisoTramite {
  codigo: string;
  mensaje: string;
}

export interface ConflictoCarga {
  adjuntoId: string;
  nombreArchivo: string;
  esFlito: boolean;
  reemplazable: boolean;
}

export interface ItemRevision {
  archivoId: string;
  nombre: string;
  tamanoBytes: number;
  mimetype: string | null;
  carpeta: string | null;
  instanceId: string | null;
  docTipo: string | null;
  origenTipo: OrigenTipo;
  marcado: boolean;
  marcable: boolean;
  reemplazar: boolean;
  motivoCodigo: string | null;
  motivo: string | null;
  esError: boolean;
  conflicto: ConflictoCarga | null;
  ocr: { estado: string | null; ok: boolean | null; mensaje: string | null } | null;
  ocrStatus: OcrStatus | null;
  ocrReason: string | null;
  puedeElegirTipo: boolean;
  puedeElegirTramite: boolean;
  /** Solo en la revisión de LICENCIAS DE TRÁNSITO del OT (HU #15067): asignación, cotejo y origen de la vigente. */
  licencia?: DatosLicenciaItem;
}

export interface TramiteRevision {
  instanceId: string;
  id: string;
  placa: string | null;
  procedureId: string;
  vin: string | null;
  editable: boolean;
  faltantes: FaltanteRevision[];
  opcionesTipo: OpcionTipo[];
  avisos: AvisoTramite[];
  /** Ids de archivo del grupo, en el orden en que llegaron. */
  archivoIds: string[];
  /** Solo en licencias del OT: la licencia que el trámite ya tiene (la que se reemplazaría). */
  licenciaVigente?: LicenciaVigenteTramite | null;
}

export interface ResumenRevision {
  archivosTotal: number;
  marcados: number;
  desmarcados: number;
  sinAsignar: number;
  conError: number;
  yaCargados: number;
  reemplazos: number;
  tramitesConMarcados: number;
}

export interface RevisionLote {
  id: string;
  estado: string;
  ocrHabilitado: boolean;
  tramites: TramiteRevision[];
  /** Todos los archivos por id (los de los trámites y los sin asignar). */
  items: Record<string, ItemRevision>;
  /** Orden global de los archivos (el de llegada). */
  orden: string[];
}

/** Una decisión del PATCH. Solo viajan los campos que cambian. */
export interface DecisionRevision {
  archivoId: string;
  incluir?: boolean;
  docTipo?: string;
  instanceId?: string;
  reemplazar?: boolean;
}

export type CambioRevision = Omit<DecisionRevision, 'archivoId'>;

/** Tope del contrato por PATCH. */
export const MAX_DECISIONES_PATCH = 2000;

const str = (v: unknown): string | null => (typeof v === 'string' && v ? v : null);
const bool = (v: unknown): boolean => v === true;
const nonNegInt = (v: unknown): number =>
  typeof v === 'number' && Number.isFinite(v) && v > 0 ? Math.floor(v) : 0;

const ORIGENES: ReadonlySet<string> = new Set(['nombre', 'ocr', 'manual', 'ninguno']);
const OCR_STATUS: ReadonlySet<string> = new Set(['verified', 'rejected', 'skipped']);

export function normalizarItem(raw: unknown): ItemRevision | null {
  if (!raw || typeof raw !== 'object') return null;
  const r = raw as Record<string, unknown>;
  const archivoId = str(r.archivoId);
  if (!archivoId) return null;
  const c =
    r.conflicto && typeof r.conflicto === 'object'
      ? (r.conflicto as Record<string, unknown>)
      : null;
  const o = r.ocr && typeof r.ocr === 'object' ? (r.ocr as Record<string, unknown>) : null;
  const origen =
    typeof r.origenTipo === 'string' && ORIGENES.has(r.origenTipo)
      ? (r.origenTipo as OrigenTipo)
      : 'ninguno';
  return {
    archivoId,
    nombre: str(r.nombre) ?? archivoId,
    tamanoBytes: nonNegInt(r.tamanoBytes),
    mimetype: str(r.mimetype),
    carpeta: str(r.carpeta),
    instanceId: str(r.instanceId),
    docTipo: str(r.docTipo),
    origenTipo: origen,
    marcado: bool(r.marcado),
    marcable: r.marcable !== false,
    reemplazar: bool(r.reemplazar),
    motivoCodigo: str(r.motivoCodigo),
    motivo: str(r.motivo),
    esError: bool(r.esError),
    conflicto: c
      ? {
          adjuntoId: str(c.adjuntoId) ?? '',
          nombreArchivo: str(c.nombreArchivo) ?? '',
          esFlito: bool(c.esFlito),
          reemplazable: bool(c.reemplazable),
        }
      : null,
    ocr: o ? { estado: str(o.estado), ok: typeof o.ok === 'boolean' ? o.ok : null, mensaje: str(o.mensaje) } : null,
    ocrStatus: typeof r.ocrStatus === 'string' && OCR_STATUS.has(r.ocrStatus) ? (r.ocrStatus as OcrStatus) : null,
    ocrReason: str(r.ocrReason),
    puedeElegirTipo: bool(r.puedeElegirTipo),
    puedeElegirTramite: bool(r.puedeElegirTramite),
  };
}

export function normalizarRevision(raw: unknown): RevisionLote | null {
  if (!raw || typeof raw !== 'object') return null;
  const r = raw as Record<string, unknown>;
  const id = str(r.id);
  if (!id) return null;
  const items: Record<string, ItemRevision> = {};
  const orden: string[] = [];
  const agregar = (x: unknown): string | null => {
    const it = normalizarItem(x);
    if (!it) return null;
    if (!items[it.archivoId]) orden.push(it.archivoId);
    items[it.archivoId] = it;
    return it.archivoId;
  };
  const tramites: TramiteRevision[] = (Array.isArray(r.tramites) ? r.tramites : [])
    .map((t): TramiteRevision | null => {
      if (!t || typeof t !== 'object') return null;
      const o = t as Record<string, unknown>;
      const instanceId = str(o.instanceId);
      if (!instanceId) return null;
      const lista = <T>(v: unknown, f: (x: Record<string, unknown>) => T): T[] =>
        (Array.isArray(v) ? v : [])
          .filter((x) => x && typeof x === 'object')
          .map((x) => f(x as Record<string, unknown>));
      return {
        instanceId,
        id: str(o.id) ?? instanceId,
        placa: str(o.placa),
        procedureId: str(o.procedureId) ?? '',
        vin: str(o.vin),
        editable: o.editable !== false,
        faltantes: lista(o.faltantes, (f) => ({
          docTipo: str(f.docTipo) ?? '',
          label: str(f.label) ?? str(f.docTipo) ?? '',
          obligatorio: bool(f.obligatorio),
          cargableEnLote: f.cargableEnLote !== false,
          motivoNoCargable: str(f.motivoNoCargable),
          tieneOcr: bool(f.tieneOcr),
        })),
        opcionesTipo: lista(o.opcionesTipo, (f) => ({
          docTipo: str(f.docTipo) ?? '',
          label: str(f.label) ?? str(f.docTipo) ?? '',
          obligatorio: bool(f.obligatorio),
          esBolsa: bool(f.esBolsa),
        })),
        avisos: lista(o.avisos, (a) => ({ codigo: str(a.codigo) ?? '', mensaje: str(a.mensaje) ?? '' })).filter((a) => a.mensaje),
        archivoIds: (Array.isArray(o.archivos) ? o.archivos : []).map(agregar).filter((x): x is string => !!x),
      };
    })
    .filter((t): t is TramiteRevision => !!t);
  (Array.isArray(r.sinAsignar) ? r.sinAsignar : []).forEach(agregar);
  return {
    id,
    estado: str(r.estado) ?? 'listo_revision',
    ocrHabilitado: r.ocrHabilitado !== false,
    tramites,
    items,
    orden,
  };
}

/** Respuesta del PATCH: los ítems reevaluados (el resumen se recalcula en el cliente). */
export function normalizarActualizados(raw: unknown): ItemRevision[] {
  const lista =
    raw && typeof raw === 'object' ? (raw as Record<string, unknown>).actualizados : null;
  return (Array.isArray(lista) ? lista : [])
    .map(normalizarItem)
    .filter((x): x is ItemRevision => !!x);
}

// ---------------------------------------------------------------------------------------------------------------
// Decisiones optimistas

/**
 * Aplica en local lo que el usuario acaba de decidir, sin esperar al servidor. Es una aproximación: la respuesta del
 * PATCH trae el ítem reevaluado y la reemplaza (o, si el servidor rechaza, se vuelve a lo último confirmado).
 */
export function aplicarDecision(item: ItemRevision, cambio: CambioRevision): ItemRevision {
  let n: ItemRevision = item;
  if (cambio.instanceId !== undefined && cambio.instanceId !== item.instanceId) {
    // Pasa a otro trámite: se evalúa de nuevo en el servidor; mientras, no se ofrece para cargar.
    n = { ...n, instanceId: cambio.instanceId, docTipo: null, origenTipo: 'ninguno', marcado: false, reemplazar: false };
  }
  if (cambio.docTipo !== undefined) {
    const desbloquea = n.motivoCodigo === 'sin_tipo';
    n = {
      ...n,
      docTipo: cambio.docTipo,
      origenTipo: 'manual',
      ...(desbloquea ? { marcable: true, motivoCodigo: null, motivo: null } : {}),
    };
  }
  if (cambio.incluir !== undefined)
    n = { ...n, marcado: cambio.incluir, ...(cambio.incluir ? {} : { reemplazar: false }) };
  // Reemplazar implica marcar (así lo hace el servidor).
  if (cambio.reemplazar !== undefined)
    n = { ...n, reemplazar: cambio.reemplazar, ...(cambio.reemplazar ? { marcado: true } : {}) };
  return n;
}

/** La decisión de marcar o desmarcar: en un «ya cargado» reemplazable, marcar es reemplazar. */
export function cambioDeMarcado(item: ItemRevision, incluir: boolean): CambioRevision {
  return item.conflicto?.reemplazable ? { incluir, reemplazar: incluir } : { incluir };
}

/** Los «ya cargado» que se pueden reemplazar: ni FLITO ni «gana quien carga primero». Las bolsas nunca traen conflicto. */
export const esConflictoReemplazable = (i: ItemRevision): boolean =>
  i.motivoCodigo === 'ya_cargado' && !!i.conflicto && i.conflicto.reemplazable && !i.conflicto.esFlito;

export const conflictosReemplazables = (items: Record<string, ItemRevision>): ItemRevision[] =>
  Object.values(items).filter(esConflictoReemplazable);

/** Une dos decisiones del mismo archivo: la última gana campo a campo. */
export const unirCambios = (a: CambioRevision | undefined, b: CambioRevision): CambioRevision => ({
  ...a,
  ...b,
});

// ---------------------------------------------------------------------------------------------------------------
// Contadores

const CODIGOS_SIN_ASIGNAR: ReadonlySet<string> = new Set(['sin_tipo', 'sin_tramite', 'carpeta_no_seleccionada']);

export const estaSinAsignar = (i: ItemRevision): boolean =>
  !i.instanceId || (!!i.motivoCodigo && CODIGOS_SIN_ASIGNAR.has(i.motivoCodigo));

/** Contadores de la cabecera, calculados sobre el estado local para que sigan a las decisiones sin esperar al PATCH. */
export function resumir(items: Record<string, ItemRevision>): ResumenRevision {
  const r: ResumenRevision = {
    archivosTotal: 0,
    marcados: 0,
    desmarcados: 0,
    sinAsignar: 0,
    conError: 0,
    yaCargados: 0,
    reemplazos: 0,
    tramitesConMarcados: 0,
  };
  const tramites = new Set<string>();
  for (const k in items) {
    const i = items[k]!;
    r.archivosTotal++;
    if (i.marcado) {
      r.marcados++;
      if (i.instanceId) tramites.add(i.instanceId);
      if (i.reemplazar) r.reemplazos++;
    } else r.desmarcados++;
    if (estaSinAsignar(i)) r.sinAsignar++;
    if (i.esError) r.conError++;
    if (i.conflicto) r.yaCargados++;
  }
  r.tramitesConMarcados = tramites.size;
  return r;
}

/** Faltantes del trámite (obligatorios y opcionales) que ningún archivo marcado de su grupo cubre. */
export function faltantesQueQuedan(
  t: TramiteRevision,
  items: readonly ItemRevision[],
): FaltanteRevision[] {
  const cubiertos = new Set(
    items.filter((i) => i.marcado && i.docTipo).map((i) => i.docTipo as string),
  );
  return t.faltantes.filter((f) => !cubiertos.has(f.docTipo));
}

/** Solo los obligatorios que quedan: lo que la cabecera del grupo llama «Faltan» (los opcionales no cuentan). */
export function obligatoriosQueQuedan(
  t: TramiteRevision,
  items: readonly ItemRevision[],
): FaltanteRevision[] {
  return separarObligatorios(faltantesQueQuedan(t, items)).obligatorios;
}

// ---------------------------------------------------------------------------------------------------------------
// Chips y textos

export type TonoChip = 'success' | 'warning' | 'danger' | 'info' | 'neutral';
export interface ChipRevision {
  label: string;
  tone: TonoChip;
}

const SIN_LECTURA_FALLO = new Set(['error', 'fallido', 'failed', 'no_disponible', 'unavailable']);

/** Estado del archivo en una palabra. Siempre trae texto: el color nunca es lo único que lo dice. */
export function chipDe(i: ItemRevision, ocrHabilitado: boolean, opciones?: readonly OpcionTipo[], faltantes?: readonly FaltanteRevision[]): ChipRevision {
  if (i.licencia) return chipLicencia(i, ocrHabilitado);
  switch (i.motivoCodigo) {
    case 'archivo_corrupto':
    case 'archivo_no_encontrado':
      return { label: 'No se pudo leer', tone: 'danger' };
    case 'error_tecnico':
      return { label: 'Con error', tone: 'danger' };
    case 'sin_tramite':
    case 'carpeta_no_seleccionada':
    case 'tramite_no_disponible':
      return { label: 'Trámite no seleccionado', tone: 'danger' };
    case 'sin_tipo':
      return { label: 'Sin asignar', tone: 'warning' };
    case 'ya_cargado':
      return { label: 'Ya tiene uno', tone: 'neutral' };
    case 'ya_cargado_flito':
      return { label: 'No reemplazable', tone: 'neutral' };
    case 'ocr_no_coincide':
    case 'ocr_tipo_invalido':
      return { label: 'No coincide', tone: 'danger' };
    case 'ocr_varios_documentos':
      return { label: '¿Tipo correcto?', tone: 'warning' };
    case 'prenda_sin_decision':
      return { label: 'Prenda pendiente', tone: 'warning' };
    case 'estado_no_editable':
      return { label: 'No editable', tone: 'neutral' };
    case 'tipo_no_cargable':
    case 'tramite_no_necesita':
      return { label: 'No se carga', tone: 'neutral' };
    default:
      break;
  }
  if (i.esError) return { label: 'Con error', tone: 'danger' };
  if (i.ocrStatus === 'rejected') return { label: 'No coincide', tone: 'danger' };
  if (i.ocrStatus === 'verified') return { label: 'OCR válido', tone: 'success' };
  if (opciones?.find((o) => o.docTipo === i.docTipo)?.esBolsa)
    return { label: 'Se agrega', tone: 'info' };
  if (!ocrHabilitado) return { label: 'OCR apagado', tone: 'neutral' };
  const fallo =
    i.ocr &&
    (i.ocr.ok === false || (i.ocr.estado && SIN_LECTURA_FALLO.has(i.ocr.estado.toLowerCase())));
  if (fallo) return { label: 'OCR no disponible', tone: 'warning' };
  const tieneOcr = faltantes?.find((f) => f.docTipo === i.docTipo)?.tieneOcr;
  if (i.ocrStatus === 'skipped' && tieneOcr !== false) return { label: 'OCR no disponible', tone: 'warning' };
  return { label: 'Sin OCR', tone: 'neutral' };
}

const MENSAJES_OCR_TRIVIALES = new Set(["ok", "ok.", "válido", "valido", "valid", "success"]);

/** «Trivial» = vacío, de menos de 4 letras o un «ok» a secas: no aporta nada al usuario. */
export function esMensajeOcrTrivial(m: string | null | undefined): boolean {
  const t = (m ?? "").trim().toLowerCase();
  if (t.length === 0) return true;
  if (MENSAJES_OCR_TRIVIALES.has(t)) return true;
  return t.replace(/[^\p{L}]/gu, "").length < 4;
}

/**
 * La línea gris del archivo. Regla: lo que dice el servidor (`motivo`, `ocrReason`) siempre sale; el mensaje
 * crudo del OCR solo cuando el resultado es dudoso (OCR no ok o chip de aviso/peligro) y no es trivial; con
 * el chip «OCR válido» no se escribe nada (el chip ya lo dice). Los demás textos por defecto se conservan.
 */
export function textoMotivo(i: ItemRevision, chip: ChipRevision): string {
  if (i.licencia) return textoMotivoLicencia(i, chip);
  // «Ya cargado»: lo dice el bloque de conflicto de la fila (una sola vez); aquí no se repite.
  if (i.conflicto && (i.motivoCodigo === 'ya_cargado' || i.motivoCodigo === 'ya_cargado_flito')) return '';
  const dudoso = i.ocr?.ok === false || chip.tone === 'warning' || chip.tone === 'danger';
  const mensajeOcr =
    dudoso && !esMensajeOcrTrivial(i.ocr?.mensaje) ? (i.ocr?.mensaje ?? null) : null;
  const forzado =
    i.marcado && (i.motivoCodigo === 'ocr_no_coincide' || i.motivoCodigo === 'ocr_tipo_invalido');
  // Varios documentos en un PDF: el texto lo pone la ventana (qué pasa + qué hacer), no el servidor.
  if (i.motivoCodigo === 'ocr_varios_documentos') return TEXTO_MOTIVO_VARIOS;
  const base = i.motivo ?? i.ocrReason ?? mensajeOcr;
  if (base) {
    if (forzado) return `${base} Se cargará aunque no coincide.`;
    return conAccion(i, base);
  }
  switch (chip.label) {
    case 'OCR no disponible':
      return 'OCR no disponible: se carga sin validar.';
    case 'OCR apagado':
      return 'OCR apagado · tipo por nombre.';
    case 'Sin OCR':
      return 'Este tipo no tiene lectura OCR: se carga por el nombre del archivo.';
    case 'Se agrega':
      return 'Se suma a los que ya hay; no reemplaza ninguno.';
    default:
      return '';
  }
}

/** Añade al motivo del servidor lo que la persona puede hacer, sin repetirlo si ya lo trae. */
function conAccion(i: ItemRevision, base: string): string {
  const t = base.trim();
  switch (i.motivoCodigo) {
    case 'ocr_no_coincide':
    case 'ocr_tipo_invalido':
      return /márcalo/i.test(t) ? t : `${t.replace(/\s*Revísalo\.?$/i, '').trim()} Márcalo solo si está bien.`.replace(/\s+/g, ' ');
    case 'sin_tipo':
      return i.puedeElegirTipo && !/elige|elígelo/i.test(t) ? `${t} Elige el tipo en la lista y márcalo.` : t;
    case 'sin_tramite':
    case 'carpeta_no_seleccionada':
      return i.puedeElegirTramite && !/asígnalo|elige/i.test(t) ? `${t} Asígnalo a un trámite de la lista.` : t;
    default:
      return t;
  }
}

export const TEXTO_MOTIVO_VARIOS = 'Parece traer varios documentos en un PDF. Ábrelo con «Ver» y confirma el tipo a la derecha antes de marcarlo.';

/**
 * Nombre legible del tipo de documento de un archivo. Orden: opciones y faltantes del trámite del archivo, luego los
 * de los demás trámites de la carga (un tipo ya cargado en este trámite no es «faltante» y ahí no trae etiqueta), luego
 * el catálogo de nombres y, al final, el código humanizado. Nunca el código crudo.
 */
export function etiquetaTipoDocumento(
  docTipo: string,
  tramite: TramiteRevision | null | undefined,
  tramites: readonly TramiteRevision[] = [],
): string {
  const buscar = (t: TramiteRevision | null | undefined): string | null => {
    if (!t) return null;
    const l = t.opcionesTipo.find((o) => o.docTipo === docTipo)?.label ?? t.faltantes.find((f) => f.docTipo === docTipo)?.label;
    return l && l !== docTipo ? l : null;
  };
  const propio = buscar(tramite);
  if (propio) return propio;
  for (const t of tramites) {
    const l = buscar(t);
    if (l) return l;
  }
  return documentLabel(docTipo);
}

/**
 * Los archivos que «Marcar todos» marca: los que el servidor daría como marcados por defecto — con trámite y tipo,
 * marcables, sin error, sin conflicto y sin ningún motivo de revisión (`CargaDocumentosMotivos`). Lo dudoso («Revisar
 * tipo», OCR que no coincide, prenda pendiente…) se marca uno a uno.
 */
export const esMarcableEnBloque = (i: ItemRevision): boolean =>
  i.marcable && !!i.instanceId && !!i.docTipo && !i.esError && !i.conflicto && !i.motivoCodigo;

/** Archivo dudoso que se puede marcar pero no en bloque: tiene motivo de revisión, trámite y tipo, y no es un «ya cargado». */
export const esDudosoPorRevisar = (i: ItemRevision): boolean =>
  !i.marcado && i.marcable && !!i.instanceId && !!i.docTipo && !i.esError && !i.conflicto && !!i.motivoCodigo && i.motivoCodigo !== 'repetida_resuelta';

export const textoPorRevisarUnoAUno = (n: number): string => `${n.toLocaleString('es-CO')} por revisar uno a uno`;

/** Texto de estado de la cabecera de un trámite: lo que falta, o si ya estaba completo antes de esta carga. */
export function estadoCompletoTramite(t: TramiteRevision, archivos: readonly ItemRevision[]): 'ya_completo' | 'completo' | 'faltan' {
  if (separarObligatorios(t.faltantes).obligatorios.length === 0) return 'ya_completo';
  return obligatoriosQueQuedan(t, archivos).length === 0 ? 'completo' : 'faltan';
}
export const textoYaCompleto = (archivos: number) =>
  `Ya tiene todo lo obligatorio · ${archivos === 1 ? 'este documento es extra' : 'estos documentos son extra'}`;
export const TEXTO_YA_COMPLETO = textoYaCompleto(2);

/**
 * Nombre legible del tipo de trámite (el del listado, «Matrícula inicial»). Resuelve por `code` del catálogo
 * `PROCEDURE_TYPES` (o por su `id`); si no está, el código en minúscula con inicial mayúscula. Nunca el código crudo.
 */
export function nombreTipoTramite(code: string | null | undefined): string {
  const c = (code ?? "").trim();
  if (!c) return "";
  if (/^[0-9a-f]{8}-[0-9a-f]{4}-/i.test(c) && !PROCEDURE_TYPES.some((p) => p.id === c)) return "";
  const tipo = PROCEDURE_TYPES.find(
    (p) => p.code === c || p.id === c || p.code === c.toUpperCase(),
  );
  if (tipo) return tipo.name;
  const texto = c.replace(/[_-]+/g, " ").toLowerCase();
  return texto.charAt(0).toUpperCase() + texto.slice(1);
}

export function formatearTamano(bytes: number): string {
  if (bytes <= 0) return '';
  if (bytes < 1024 * 1024) return `${Math.max(1, Math.round(bytes / 1024)).toLocaleString('es-CO')} KB`;
  return `${(bytes / (1024 * 1024)).toLocaleString('es-CO', { maximumFractionDigits: 1 })} MB`;
}

export const etiquetaTramite = (t: Pick<TramiteRevision, 'id' | 'placa'>): string =>
  t.placa ? `${t.id} · ${t.placa}` : t.id;

// Textos de la ventana (propuestos; ver la entrega de la HU 5.5).
export const TITULO_REVISION = 'Revisa antes de cargar';
export const AYUDA_REVISION = 'Marca lo que se carga. Lo dudoso viene desmarcado. Nada se adjunta hasta que confirmes.';
export const TEXTO_OCR_APAGADO =
  'La lectura OCR está apagada en la configuración: los tipos salen del nombre del archivo o del selector.';
export const TEXTO_MARCA_AL_MENOS_UNO = 'Marca al menos un documento';
export const TEXTO_SIN_ARCHIVOS = 'Esta carga no tiene documentos para revisar.';
export const TEXTO_CARPETA_SIN_TRAMITE = 'Carpeta sin trámite';
export const TEXTO_CARPETA_SIN_TRAMITE_AYUDA =
  'Archivos sin asignar: elige a qué trámite van y de qué tipo son. Solo se ofrecen los trámites seleccionados.';
export const TEXTO_ABRIENDO = 'Abriendo la revisión…';
export const TEXTO_ERROR_ABRIR = 'No se pudo abrir la revisión. Inténtalo de nuevo.';
export const TEXTO_ERROR_CONFIRMAR =
  'No se pudo cargar los documentos. No se adjuntó nada. Inténtalo de nuevo.';
export const TEXTO_CONFIRMAR_NO_DISPONIBLE =
  'La carga de documentos todavía no está disponible. Tu revisión queda guardada; inténtalo más tarde.';
export const TEXTO_ERROR_GUARDAR =
  'No se pudo guardar el cambio. Volvimos a lo último guardado. Inténtalo de nuevo.';
export const TEXTO_GUARDANDO = 'Guardando…';
export const TEXTO_GUARDADO = 'Cambios guardados.';
export const TEXTO_CANCELAR_TITULO = 'Cancelar la carga';
export const TEXTO_CANCELAR_CUERPO =
  'Se pierde el análisis y no se adjunta nada. Los archivos no se guardan.';

export const textoMarcados = (c: number, t: number, n: number) =>
  `${c.toLocaleString('es-CO')} de ${t.toLocaleString('es-CO')} ${t === 1 ? 'documento marcado' : 'documentos marcados'} · ${n.toLocaleString('es-CO')} ${n === 1 ? 'trámite' : 'trámites'}`;
export const textoBotonCargar = (c: number, reemplazos: number) =>
  c === 0 ? TEXTO_MARCA_AL_MENOS_UNO : `${c === 1 ? 'Cargar 1 documento' : `Cargar ${c.toLocaleString('es-CO')} documentos`}${reemplazos > 0 ? ` (${reemplazos} ${reemplazos === 1 ? 'reemplazo' : 'reemplazos'})` : ''}`;
export const textoReemplazos = (r: number) =>
  `Se ${r === 1 ? 'reemplazará 1 documento que ya estaba cargado' : `reemplazarán ${r} documentos que ya estaban cargados`}.`;

// Textos de la HU 5.6 (propuestos; ver la entrega).
export const TEXTO_BOTON_REEMPLAZAR = 'Reemplazar por este';
export const TEXTO_BOTON_CONSERVAR = 'Conservar el actual';
export const TEXTO_BOTON_REEMPLAZAR_TODOS = 'Reemplazar en todos';
export const TEXTO_CANCELAR_REEMPLAZO = 'Cancelar';
export const TEXTO_TODOS_REEMPLAZADOS = 'Ya están marcados para reemplazar.';
export const TEXTO_CONFLICTO_FLITO = 'Lo cargó FLITO y no se reemplaza.';
export const TEXTO_CONFLICTO_PRIMERO =
  'Ya lo cargó otra persona o proceso primero y no se puede reemplazar.';
export const TEXTO_PRENDA_SIGNIFICA = 'No se adjunta; se completa en el trámite.';
export const textoConflictoPorDescarte = (tipo: string, actual: string) =>
  `¿Es un ${tipo}? El trámite ya tiene uno (“${actual}”). Ábrelo con «Ver» antes de reemplazarlo.`;
export const textoYaTiene = (actual: string) => `Ya tiene “${actual}”. Se conserva, salvo que lo reemplaces.`;
export const textoSeReemplazara = (actual: string) => `Se reemplazará “${actual}” por este archivo.`;
export const textoConsecuenciaConflicto = (reemplazando: boolean, actual: string) =>
  reemplazando ? textoSeReemplazara(actual) : textoYaTiene(actual);
export const textoAvisoReemplazoMasivo = (documentos: number, tramites: number) =>
  documentos === tramites
    ? `${documentos.toLocaleString('es-CO')} trámites ya tienen ese documento cargado.`
    : `${documentos.toLocaleString('es-CO')} documentos ya estaban cargados en ${tramites.toLocaleString('es-CO')} ${tramites === 1 ? 'trámite' : 'trámites'}.`;
export const textoConfirmarReemplazoTitulo = (n: number) =>
  n === 1 ? 'Reemplazar 1 documento' : `Reemplazar ${n.toLocaleString('es-CO')} documentos`;
export const textoConfirmarReemplazoCuerpo = (n: number) =>
  `${n === 1 ? 'Se sustituirá 1 documento ya cargado' : `Se sustituirán ${n.toLocaleString('es-CO')} documentos ya cargados`} por los nuevos al cargar. No se toca lo cargado por FLITO.`;

/** Mensaje de un error de la revisión: el del servidor cuando es claro; si no, el de la tabla por código. */
const POR_CODIGO: Record<string, string> = {
  lote_no_encontrado: 'Esta carga ya no existe. Cierra y vuelve a cargar los documentos.',
  lote_no_listo: 'La revisión todavía no está lista. Espera a que termine el análisis.',
  lote_expirado:
    'La revisión caducó por llevar 7 días sin actividad. Vuelve a cargar los documentos.',
  decisiones_vacias: 'No había nada que guardar.',
  decision_archivo_invalido: 'Ese archivo ya no forma parte de la carga.',
  decision_tipo_invalido: 'Ese tipo de documento no se puede asignar a este trámite.',
  decision_tramite_invalido: 'Ese trámite no está entre los seleccionados.',
  decision_no_marcable: 'Este documento no se puede marcar.',
  decision_no_reemplazable: 'Este documento ya cargado no se puede reemplazar.',
};

export function mensajeErrorRevision(
  e: { status?: number; codigo?: string | null; message?: string } | null | undefined,
  porDefecto: string,
): string {
  if (!e) return porDefecto;
  // El texto del servidor (`detail`) manda en los rechazos de la petición; sin él, el de la tabla por código.
  if (e.status && e.status >= 400 && e.status < 500 && e.status !== 404 && e.status !== 405 && e.message && !/^Error \d+/.test(e.message)) {
    return e.message;
  }
  if (e.codigo && POR_CODIGO[e.codigo]) return POR_CODIGO[e.codigo]!;
  return porDefecto;
}

// ---------------------------------------------------------------------------------------------------------------
// Aviso «el nombre no coincide con el tipo» (réplica en el cliente de `CargaDocumentosNombreTipo`)

export const TEXTO_NOMBRE_NO_COINCIDE = 'El nombre no coincide con el tipo elegido.';

/** Minúsculas, sin tildes y todo lo que no sea letra o dígito como separador; devuelve los tokens. */
export function tokensDeTexto(texto: string): string[] {
  const t = texto
    .toLowerCase()
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/[^a-z0-9]+/g, '_');
  return t.split('_').filter(Boolean);
}

const contiene = (tokens: readonly string[], buscado: readonly string[]): boolean => {
  for (let i = 0; i + buscado.length <= tokens.length; i++) {
    if (buscado.every((b, j) => tokens[i + j] === b)) return true;
  }
  return false;
};

/** Tipo que dice el nombre del archivo: un código conocido, o null si no dice nada o es ambiguo. */
export function tipoPorNombre(
  nombreArchivo: string,
  conocidos: readonly { docTipo: string; label?: string | null; esBolsa?: boolean }[],
): string | null {
  const sinExt = nombreArchivo.replace(/\.[A-Za-z0-9]{1,5}$/, '');
  const tokens = tokensDeTexto(sinExt);
  while (tokens.length > 0 && /^\d+$/.test(tokens[tokens.length - 1]!)) tokens.pop();
  if (tokens.length === 0) return null;

  const largoPorTipo = new Map<string, number>();
  for (const c of conocidos) {
    if (!c.docTipo) continue;
    for (const clave of [c.docTipo, c.label ?? '']) {
      const t = tokensDeTexto(clave);
      if (t.length === 0 || t.length > tokens.length) continue;
      const coincide = c.esBolsa ? t.length === tokens.length && t.every((x, i) => x === tokens[i]) : contiene(tokens, t);
      if (coincide) largoPorTipo.set(c.docTipo, Math.max(largoPorTipo.get(c.docTipo) ?? 0, t.length));
    }
  }
  let mejor: string | null = null;
  let mejorLargo = 0;
  let empate = false;
  for (const [tipo, largo] of largoPorTipo) {
    if (largo > mejorLargo) [mejor, mejorLargo, empate] = [tipo, largo, false];
    else if (largo === mejorLargo) empate = true;
  }
  return empate ? null : mejor;
}

type ConjuntoTipos = Pick<TramiteRevision, 'opcionesTipo' | 'faltantes'>;

/** Tipos que se reconocen por nombre: 1) los del trámite; 2) los de los demás trámites de la carga; 3) el catálogo global. */
function tiposConocidos(tramite: ConjuntoTipos, otrosTramites: readonly ConjuntoTipos[]) {
  const vistos = new Set<string>();
  const conocidos: { docTipo: string; label: string; esBolsa: boolean }[] = [];
  const agregar = (docTipo: string, label: string, esBolsa: boolean) => {
    const k = docTipo.toLowerCase();
    if (!docTipo || vistos.has(k)) return;
    vistos.add(k);
    conocidos.push({ docTipo, label, esBolsa: esBolsa || BOLSAS_GENERICAS.has(k) });
  };
  for (const t of [tramite, ...otrosTramites]) {
    t.opcionesTipo.forEach((o) => agregar(o.docTipo, o.label, o.esBolsa));
    t.faltantes.forEach((f) => agregar(f.docTipo, f.label, false));
  }
  TIPOS_CATALOGO_DOCUMENTOS.forEach((c) => agregar(c.docTipo, c.label, false));
  return conocidos;
}

/** `true` cuando el nombre apunta con claridad a UN tipo conocido distinto del tipo actual del archivo. */
export function nombreNoCoincideConTipo(
  item: Pick<ItemRevision, 'nombre' | 'docTipo'>,
  tramite: ConjuntoTipos | null | undefined,
  otrosTramites: readonly ConjuntoTipos[] = [],
): boolean {
  if (!item.docTipo || !tramite) return false;
  const porNombre = tipoPorNombre(item.nombre, tiposConocidos(tramite, otrosTramites));
  return !!porNombre && porNombre.toLowerCase() !== item.docTipo.toLowerCase();
}

/** El OCR trae señal de duda: varios documentos en el PDF, lectura no ok o rechazada/omitida. */
export function ocrConDuda(
  item: Pick<ItemRevision, 'ocr' | 'ocrStatus' | 'ocrReason' | 'motivoCodigo'>,
): boolean {
  const varios = /varios\s+documentos/i;
  return (
    item.motivoCodigo === 'ocr_varios_documentos' ||
    varios.test(item.ocr?.mensaje ?? '') ||
    varios.test(item.ocrReason ?? '') ||
    item.ocr?.ok === false ||
    item.ocrStatus === 'rejected' ||
    item.ocrStatus === 'skipped'
  );
}

/**
 * «Tipo por descarte»: el tipo del archivo NO viene respaldado por evidencia firme. Regla (el contrato expone
 * `origenTipo` = nombre | ocr | manual | ninguno, pero el servidor cae en «nombre» cuando no sabe el origen, y un
 * OCR con duda no prueba nada: p. ej. «parece traer varios documentos»; en un «ya cargado» ese motivo queda tapado
 * por `ya_cargado`, así que se lee de `ocr.mensaje` / `ocrReason`):
 *  - sin tipo → false; tipo elegido por la persona (`manual`) → false (evidencia);
 *  - OCR (`origenTipo = ocr` o `ocrStatus = verified`) SIN señal de duda (`ocrConDuda`) → false (evidencia);
 *  - en cualquier otro caso se exige que el NOMBRE del archivo proponga ese mismo tipo (`tipoPorNombre`); si no lo
 *    propone (o propone otro, o es ambiguo) el tipo fue lo único que le quedaba al trámite → true.
 */
export function tipoAsignadoPorDescarte(
  item: Pick<ItemRevision, 'nombre' | 'docTipo' | 'origenTipo' | 'ocrStatus'> &
    Partial<Pick<ItemRevision, 'ocr' | 'ocrReason' | 'motivoCodigo'>>,
  tramite: ConjuntoTipos | null | undefined,
  otrosTramites: readonly ConjuntoTipos[] = [],
): boolean {
  if (!item.docTipo) return false;
  if (item.origenTipo === 'manual') return false;
  const duda = ocrConDuda({ ocr: item.ocr ?? null, ocrStatus: item.ocrStatus, ocrReason: item.ocrReason ?? null, motivoCodigo: item.motivoCodigo ?? null });
  if ((item.origenTipo === 'ocr' || item.ocrStatus === 'verified') && !duda) return false;
  if (!tramite) return true;
  const porNombre = tipoPorNombre(item.nombre, tiposConocidos(tramite, otrosTramites));
  return !porNombre || porNombre.toLowerCase() !== item.docTipo.toLowerCase();
}

/** Nombre corto del tipo para el selector: lo que va antes de « / » (el nombre completo va en el tooltip). */
export const nombreCortoTipo = (label: string): string => {
  const corto = label.split(' / ')[0]!.trim();
  return corto || label;
};

const BOLSAS_GENERICAS: ReadonlySet<string> = new Set(['otro', 'otros', 'otro_documento', 'anexos_generales']);

// ---------------------------------------------------------------------------------------------------------------
// Botón «Ver» de la fila (abre el archivo temporal en una pestaña nueva)

export const TEXTO_VER = 'Ver';
export const TEXTO_VER_ABRIENDO = 'Abriendo…';
export const TEXTO_VER_NO_DISPONIBLE = 'Este archivo ya no está disponible.';
export const TEXTO_VER_NO_VISIBLE = 'Este archivo no se puede ver en el navegador.';
export const TEXTO_VER_DEMASIADAS = 'Estás abriendo muchos archivos a la vez. Espera un momento.';
export const TEXTO_VER_ERROR = 'No se pudo abrir el archivo. Inténtalo de nuevo.';

/** Tipos que el navegador puede mostrar sin riesgo; cualquier otro `Content-Type` no se abre. */
export const TIPOS_VISIBLES = ['application/pdf', 'image/jpeg', 'image/png', 'image/webp'] as const;

/** `Content-Type` normalizado (sin parámetros, en minúsculas) si está en la lista permitida; si no, null. */
export function tipoVisible(contentType: string | null | undefined): string | null {
  const t = (contentType ?? '').split(';')[0]!.trim().toLowerCase();
  return (TIPOS_VISIBLES as readonly string[]).includes(t) ? t : null;
}

/** «Ver» solo en documentos: ni en contenedores zip ni en archivos con error. */
export function puedeVerArchivo(i: Pick<ItemRevision, 'esError' | 'nombre' | 'mimetype'>): boolean {
  if (i.esError) return false;
  const mime = (i.mimetype ?? '').toLowerCase();
  if (mime.includes('zip')) return false;
  return !/\.zip$/i.test(i.nombre);
}

/** Mensaje de la fila cuando falla «Ver»: 410 y 415 con su texto; otros, el `detail` del servidor o el genérico. */
export function textoErrorVer(e: { status?: number; codigo?: string | null; message?: string } | null | undefined): string {
  if (e?.status === 410 || e?.codigo === 'archivo_no_disponible') return TEXTO_VER_NO_DISPONIBLE;
  if (e?.status === 415 || e?.codigo === 'archivo_tipo_no_visible') return TEXTO_VER_NO_VISIBLE;
  if (e?.status === 429 || e?.codigo === 'demasiadas_aperturas') {
    return e.message && !/^Error \d+/.test(e.message) ? e.message : TEXTO_VER_DEMASIADAS;
  }
  if (e?.status && e.status >= 400 && e.status < 500 && e.message && !/^Error \d+/.test(e.message)) return e.message;
  return TEXTO_VER_ERROR;
}
