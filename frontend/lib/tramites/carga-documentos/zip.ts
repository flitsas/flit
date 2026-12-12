import { formatearTamano } from './archivos';

/**
 * Épica #14676 · HU 5.3 — pestaña «Zip con plantilla»: validación previa en el navegador, error tipado de
 * la API de carga y textos cortos para el usuario. La decisión final del formato la toma el servidor.
 */

/** Error de la API de carga: conserva el código estable (`error` del ProblemDetails) y el status. */
export class ErrorCargaDocumentos extends Error {
  constructor(
    public readonly status: number,
    public readonly codigo: string | null,
    message: string,
    /** Solo 409 `lote_activo`. */
    public readonly loteActivoId?: string,
  ) {
    super(message);
    this.name = 'ErrorCargaDocumentos';
  }
}

/** Lo que queda tras subir el zip: listo para «Analizar documentos» (HU 5.4). */
export interface ZipListo {
  loteId: string;
  nombre: string;
  tamanoBytes: number;
  /** Archivos del lote tras la subida. */
  totalArchivos: number;
  /** Archivos del zip asignados a una carpeta de trámite. */
  asignados: number;
  /** Entradas del zip que el servidor descartó (formato, ruta insegura…). */
  rechazados: number;
}

export interface ResultadoSubidaZip {
  archivos: { instanceId: string | null }[];
  rechazados: { nombre: string; codigo: string; motivo: string }[];
  totalArchivos: number;
}

export interface LoteCreado {
  id: string;
  maxZipMb: number | null;
}

export const TEXTO_PLANTILLA_FALLA = 'No se pudo generar la plantilla. Inténtalo de nuevo.';
export const TEXTO_PLANTILLA_SIN_ELEGIBLES =
  'Ninguno de estos trámites admite cargar documentos ahora. Revisa su estado.';
export const TEXTO_ZIP_NO_SE_ABRE = 'No pudimos abrir el zip. Genera uno nuevo con la plantilla y súbelo de nuevo.';
export const TEXTO_ZIP_SIN_CARPETAS =
  'No encontramos carpetas con un ID de trámite. Descarga la plantilla y usa sus carpetas.';
export const TEXTO_ZIP_RED = 'No se pudo subir el zip. Revisa tu conexión e inténtalo de nuevo.';
export const TEXTO_LOTE_ACTIVO = 'Ya tienes una carga en curso. Termínala antes de empezar otra.';

export const textoZipNoEs = (nombre: string) =>
  `${nombre} no es un zip. Sube el archivo .zip que armaste con la plantilla.`;
export const textoZipPesa = (limiteMb: number) =>
  `El zip pesa más de ${limiteMb} MB. Divídelo en dos y súbelos en dos cargas.`;
export const textoZipVacio = () => 'El zip está vacío. Genera uno nuevo con la plantilla y súbelo de nuevo.';

/** Validación previa: extensión, vacío y tamaño contra el límite vigente (MB). `null` = válido. */
export function validarZip(file: File, limiteMb: number): string | null {
  if (!file.name.toLowerCase().endsWith('.zip')) return textoZipNoEs(file.name);
  if (file.size === 0) return textoZipVacio();
  if (file.size > limiteMb * 1024 * 1024) return textoZipPesa(limiteMb);
  return null;
}

/** Texto para el usuario ante un fallo de la descarga de la plantilla. */
export function mensajeErrorPlantilla(e: unknown): string {
  if (e instanceof ErrorCargaDocumentos && e.codigo === 'sin_tramites_elegibles') return TEXTO_PLANTILLA_SIN_ELEGIBLES;
  return TEXTO_PLANTILLA_FALLA;
}

/** Texto para el usuario ante un fallo al crear el lote o subir el zip. `limiteMb`: el vigente. */
export function mensajeErrorSubidaZip(e: unknown, limiteMb: number): string {
  if (!(e instanceof ErrorCargaDocumentos)) return TEXTO_ZIP_RED;
  switch (e.codigo) {
    case 'lote_activo':
      return TEXTO_LOTE_ACTIVO;
    case 'archivo_muy_grande':
      return textoZipPesa(limiteMb);
    case 'zip_excede_descomprimido':
    case 'excede_tope_total':
      return 'El contenido del zip es demasiado grande. Divídelo en dos y súbelos en dos cargas.';
    case 'excede_tope_archivos':
      return 'El zip trae demasiados archivos. Divídelo en dos y súbelos en dos cargas.';
    case 'sin_carpetas_con_id':
      return TEXTO_ZIP_SIN_CARPETAS;
    case 'zip_invalido':
    case 'formato_no_admitido':
    case 'archivo_vacio':
    case 'archivo_requerido':
      return TEXTO_ZIP_NO_SE_ABRE;
  }
  if (e.status === 413) return textoZipPesa(limiteMb);
  if (e.status === 0 || e.status >= 500) return TEXTO_ZIP_RED;
  return e.status === 409 ? TEXTO_LOTE_ACTIVO : TEXTO_ZIP_NO_SE_ABRE;
}

/** «nombre.zip · 2,4 MB». */
export const resumenZip = (nombre: string, bytes: number) => `${nombre} · ${formatearTamano(bytes)}`;

/** Arma el `ZipListo` o falla con «sin carpetas con ID» si ningún archivo quedó asignado a un trámite. */
export function zipListoDesdeRespuesta(loteId: string, file: File, r: ResultadoSubidaZip): ZipListo {
  const asignados = r.archivos.filter((a) => a.instanceId).length;
  if (asignados === 0) throw new ErrorCargaDocumentos(422, 'sin_carpetas_con_id', TEXTO_ZIP_SIN_CARPETAS);
  return {
    loteId,
    nombre: file.name,
    tamanoBytes: file.size,
    totalArchivos: r.totalArchivos,
    asignados,
    rechazados: r.rechazados.length,
  };
}

/** Nombre de la carpeta de la plantilla, igual que el servidor: `ID_PLACA`, solo A-Z, 0-9 y guion; sin placa, `ID_SINPLACA`. */
export function nombreCarpetaPlantilla(id: string, placa: string | null): string {
  const limpio = (v: string) => v.toUpperCase().replace(/[^A-Z0-9-]/g, '');
  const p = placa ? limpio(placa) : '';
  return `${limpio(id)}_${p || 'SINPLACA'}`;
}

/** Árbol de ejemplo de la plantilla con las primeras carpetas reales de la selección. */
export function arbolPlantilla(tramites: readonly { referenceNumber: string; placa: string | null }[]): string {
  const muestra = tramites.slice(0, 3);
  const lineas = ['plantilla-carga.zip'];
  muestra.forEach((t, i) => {
    const ultimo = i === muestra.length - 1 && tramites.length === muestra.length;
    lineas.push(`${ultimo ? '└─' : '├─'} ${nombreCarpetaPlantilla(t.referenceNumber, t.placa)}/`);
    lineas.push(`${ultimo ? '   ' : '│  '} └─ faltantes.txt`);
  });
  if (tramites.length > muestra.length) lineas.push(`└─ … y ${tramites.length - muestra.length} carpetas más`);
  return lineas.join('\n');
}
