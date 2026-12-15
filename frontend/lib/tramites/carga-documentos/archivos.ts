/**
 * Épica #14676 · HU 5.2 — validación en el navegador de los archivos que se sueltan en la fila de un
 * trámite. Es una ayuda de UX (rechazo al instante con texto claro); la decisión final del formato la
 * toma el servidor por los primeros bytes del archivo.
 */

/** Extensiones admitidas (el contrato: PDF, JPG, PNG o WEBP). */
export const EXTENSIONES_ADMITIDAS: readonly string[] = ['pdf', 'jpg', 'jpeg', 'png', 'webp'];
const MIMES_ADMITIDOS: ReadonlySet<string> = new Set([
  'application/pdf',
  'image/jpeg',
  'image/png',
  'image/webp',
]);

/** Valor del atributo `accept` del selector de archivos. */
export const ACCEPT_ARCHIVOS = '.pdf,.jpg,.jpeg,.png,.webp,application/pdf,image/jpeg,image/png,image/webp';

export interface ResultadoClasificacion {
  aceptados: File[];
  /** Un texto por archivo rechazado, listo para mostrarse. */
  errores: string[];
}

function extensionDe(nombre: string): string {
  const i = nombre.lastIndexOf('.');
  return i < 0 ? '' : nombre.slice(i + 1).toLowerCase();
}

function formatoAdmitido(f: File): boolean {
  const ext = extensionDe(f.name);
  if (ext) return EXTENSIONES_ADMITIDAS.includes(ext);
  return MIMES_ADMITIDOS.has(f.type.toLowerCase());
}

const claveArchivo = (f: File) => `${f.name.toLowerCase()}|${f.size}`;

/** Separa lo que se puede agregar a la fila de lo que se rechaza, con el texto de cada rechazo. */
export function clasificarArchivos(
  nuevos: readonly File[],
  yaEnFila: readonly File[],
  maxMb: number,
): ResultadoClasificacion {
  const aceptados: File[] = [];
  const errores: string[] = [];
  const vistos = new Set(yaEnFila.map(claveArchivo));
  const maxBytes = maxMb * 1024 * 1024;

  for (const f of nuevos) {
    if (!formatoAdmitido(f)) {
      errores.push(`${f.name}: formato no admitido. Usa PDF, JPG, PNG o WEBP.`);
    } else if (f.size === 0) {
      errores.push(`${f.name}: el archivo está vacío. Elige otro.`);
    } else if (f.size > maxBytes) {
      errores.push(`${f.name}: pesa más de ${maxMb} MB. Reduce el archivo y vuélvelo a subir.`);
    } else if (vistos.has(claveArchivo(f))) {
      errores.push(`${f.name}: ya está en este trámite.`);
    } else {
      vistos.add(claveArchivo(f));
      aceptados.push(f);
    }
  }
  return { aceptados, errores };
}

/** «850 KB», «2,4 MB». */
export function formatearTamano(bytes: number): string {
  if (bytes < 1024 * 1024) return `${Math.max(1, Math.round(bytes / 1024))} KB`;
  return `${(bytes / (1024 * 1024)).toLocaleString('es-CO', { maximumFractionDigits: 1 })} MB`;
}

export type ArchivosPorTramite = Readonly<Record<string, readonly File[]>>;

/** Cuántos archivos hay en total entre todas las filas. */
export function totalArchivos(porTramite: ArchivosPorTramite): number {
  let n = 0;
  for (const k of Object.keys(porTramite)) n += porTramite[k].length;
  return n;
}
