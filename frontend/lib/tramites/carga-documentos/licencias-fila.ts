import { cotejarPares, type CotejoVehiculo } from '@/lib/tramites/cotejo-licencia';
import type { ChipRevision, ItemRevision } from './revision';

/**
 * Épica #14676 · HU #15067 — lo propio de la fila de la revisión cuando el lote es de LICENCIAS DE TRÁNSITO del OT: de qué
 * manera se asignó el archivo al trámite, el cotejo placa/VIN, el chip y el texto que dice qué hacer. Sin React.
 * Solo importa TIPOS de `revision.ts` (que sí importa de aquí): no hay ciclo en tiempo de ejecución.
 */

export type AsignadoPor =
  | 'nombre_id'
  | 'nombre_placa'
  | 'nombre_vin'
  | 'ocr_placa'
  | 'ocr_vin'
  | 'fila'
  | 'manual'
  | 'ninguno';

export interface CotejoCampoLicencia {
  esperado: string | null;
  leido: string | null;
  coincide: boolean | null;
}

export interface CotejoLicencia {
  /** `es_valido` del OCR: `null` si no hubo lectura. */
  parece: boolean | null;
  placa: CotejoCampoLicencia;
  vin: CotejoCampoLicencia;
}

export type OrigenLicencia = 'ot' | 'compania' | 'externo';

/** Lo que trae un archivo de la revisión de licencias y no existe en la de documentos. */
export interface DatosLicenciaItem {
  asignadoPor: AsignadoPor;
  cotejo: CotejoLicencia | null;
  /** Origen de la licencia vigente del trámite (si ya tiene una). */
  origenVigente: OrigenLicencia | null;
}

/** Licencia que el trámite ya tiene (la que se reemplazaría). */
export interface LicenciaVigenteTramite {
  nombreArchivo: string;
  origen: OrigenLicencia;
  reemplazable: boolean;
}

const TEXTOS_ASIGNADO_POR: Readonly<Record<AsignadoPor, string>> = {
  nombre_id: 'Por el ID en el nombre',
  nombre_placa: 'Por la placa en el nombre',
  nombre_vin: 'Por el VIN en el nombre',
  ocr_placa: 'Por la placa leída en el documento',
  ocr_vin: 'Por el VIN leído en el documento',
  manual: 'Elegido por ti',
  fila: '',
  ninguno: '',
};

/** «Se asignó por…»: una sola línea; vacía si el archivo no se asignó. */
export function textoAsignadoPor(a: AsignadoPor | null | undefined): string {
  return a ? TEXTOS_ASIGNADO_POR[a] : '';
}

export const TEXTO_OCR_NO_DISPONIBLE_LT =
  'No pudimos leer el documento: se carga sin validar. Ábrelo con «Ver» si quieres comprobarlo.';
export const TEXTO_OCR_APAGADO_LT = 'OCR apagado: se asigna por el nombre.';
export const TEXTO_REVISAR_UN_CARACTER =
  'La placa o el VIN coinciden salvo un carácter: puede ser un error de lectura. Compruébalo.';
export const TEXTO_SIN_PERMISO_LT = 'El trámite ya no admite licencia.';

/** Cotejo en el formato de `lib/tramites/cotejo-licencia`, o `null` si el OCR no leyó nada comparable. */
export function cotejoDeItem(item: Pick<ItemRevision, 'licencia'>): CotejoVehiculo | null {
  const c = item.licencia?.cotejo;
  if (!c) return null;
  const v = cotejarPares([
    { label: 'Placa', leido: c.placa.leido ?? '', esperado: c.placa.esperado ?? '' },
    { label: 'VIN', leido: c.vin.leido ?? '', esperado: c.vin.esperado ?? '' },
  ]);
  return v.campos.length > 0 ? v : null;
}

const SIN_LECTURA_FALLO = new Set(['error', 'fallido', 'failed', 'no_disponible', 'unavailable']);

function ocrCaido(i: ItemRevision): boolean {
  const fallo = !!i.ocr && (i.ocr.ok === false || (!!i.ocr.estado && SIN_LECTURA_FALLO.has(i.ocr.estado.toLowerCase())));
  return fallo || i.licencia?.cotejo?.parece == null;
}

/** Placa/VIN coinciden salvo un carácter (lectura dudosa): el chip dice «Revisar» y no «Otro vehículo». */
export const esDudaDeLectura = (i: ItemRevision): boolean => {
  const c = cotejoDeItem(i);
  return !!c && c.dudas && !c.difiere;
};

/** Estado del archivo en una palabra. Siempre trae texto: el color nunca es lo único que lo dice. */
export function chipLicencia(i: ItemRevision, ocrHabilitado: boolean): ChipRevision {
  switch (i.motivoCodigo) {
    case 'archivo_corrupto':
    case 'archivo_no_encontrado':
      return { label: 'No se pudo leer', tone: 'danger' };
    case 'error_tecnico':
      return { label: 'Con error', tone: 'danger' };
    case 'sin_tramite':
      return { label: 'Sin asignar', tone: 'warning' };
    case 'estado_invalido':
    case 'quipux_solo_lectura':
    case 'tramite_no_disponible':
      return { label: 'No admite licencia', tone: 'danger' };
    case 'repetida':
      return { label: 'Repetida', tone: 'warning' };
    case 'repetida_resuelta':
      return { label: 'Repetida', tone: 'neutral' };
    case 'no_es_licencia':
      return { label: 'No parece licencia', tone: 'danger' };
    case 'otro_vehiculo':
      return esDudaDeLectura(i) ? { label: 'Revisar', tone: 'warning' } : { label: 'Otro vehículo', tone: 'danger' };
    case 'ya_cargado':
      return { label: 'Ya tiene una', tone: 'neutral' };
    default:
      break;
  }
  if (i.esError) return { label: 'Con error', tone: 'danger' };
  if (!ocrHabilitado) return { label: 'OCR apagado', tone: 'neutral' };
  if (ocrCaido(i)) return { label: 'OCR no disponible', tone: 'warning' };
  // «Coincide» solo si el OCR leyó la placa o el VIN y alguno es igual al del trámite; si no leyó nada, sin chip.
  const c = i.licencia?.cotejo;
  if (c && (c.placa.coincide === true || c.vin.coincide === true)) return { label: 'Coincide', tone: 'success' };
  return CHIP_SIN_COTEJO;
}

/** Sin nada que decir del cotejo: la fila no pinta chip. */
export const CHIP_SIN_COTEJO: ChipRevision = { label: '', tone: 'neutral' };

/** La línea que dice qué hacer. Manda el texto del servidor; sin él, el de la tabla del diseño. */
export function textoMotivoLicencia(i: ItemRevision, chip: ChipRevision): string {
  // «Ya tiene una»: lo dice el bloque del conflicto de la fila (una sola vez).
  if (i.motivoCodigo === 'ya_cargado') return '';
  if (chip.label === 'Revisar') return TEXTO_REVISAR_UN_CARACTER;
  if (i.motivo) return i.motivo;
  switch (chip.label) {
    case 'OCR no disponible':
      return TEXTO_OCR_NO_DISPONIBLE_LT;
    case 'OCR apagado':
      return TEXTO_OCR_APAGADO_LT;
    default:
      return '';
  }
}
