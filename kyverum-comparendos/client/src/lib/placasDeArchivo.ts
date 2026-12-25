/**
 * Saca las placas de un archivo de la empresa: texto, CSV o un libro de Excel (.xlsx). El archivo se lee en el
 * navegador y a la plataforma solo viajan las placas.
 */
import { placasDeTexto } from "@shared/placas";

const TOPE_BYTES = 12 * 1024 * 1024;

/** Texto del archivo: UTF-8, UTF-16 con su marca, o la codificación de Excel en Windows si no es UTF-8 válido. */
export function decodificar(buffer: ArrayBuffer): string {
  const bytes = new Uint8Array(buffer);
  if (bytes[0] === 0xff && bytes[1] === 0xfe) return new TextDecoder("utf-16le").decode(bytes);
  if (bytes[0] === 0xfe && bytes[1] === 0xff) return new TextDecoder("utf-16be").decode(bytes);
  try { return new TextDecoder("utf-8", { fatal: true }).decode(bytes); } catch { return new TextDecoder("windows-1252").decode(bytes); }
}

const delTexto = placasDeTexto;

/** Descomprime una entrada de un archivo zip. */
async function inflar(bytes: Uint8Array): Promise<string> {
  const stream = new Blob([bytes as BlobPart]).stream().pipeThrough(new DecompressionStream("deflate-raw"));
  return new Response(stream).text();
}

/** Un .xlsx es un zip de XML: devuelve el texto de los textos compartidos y de cada hoja. */
export async function xmlDeLibro(buffer: ArrayBuffer): Promise<{ compartidos: string; hojas: string[] }> {
  const data = new Uint8Array(buffer), view = new DataView(buffer);
  // El índice del zip está al final: se busca su marca de cierre.
  let fin = -1;
  for (let i = data.length - 22; i >= Math.max(0, data.length - 66_000); i -= 1) if (view.getUint32(i, true) === 0x06054b50) { fin = i; break; }
  if (fin < 0) throw new Error("El archivo no es un libro de Excel válido.");
  const entradas = view.getUint16(fin + 10, true);
  let cursor = view.getUint32(fin + 16, true);
  let compartidos = "";
  const hojas: { nombre: string; xml: string }[] = [];
  for (let n = 0; n < entradas && cursor + 46 <= data.length; n += 1) {
    if (view.getUint32(cursor, true) !== 0x02014b50) break;
    const metodo = view.getUint16(cursor + 10, true), comprimido = view.getUint32(cursor + 20, true);
    const largoNombre = view.getUint16(cursor + 28, true), largoExtra = view.getUint16(cursor + 30, true), largoNota = view.getUint16(cursor + 32, true);
    const local = view.getUint32(cursor + 42, true);
    const nombre = new TextDecoder().decode(data.subarray(cursor + 46, cursor + 46 + largoNombre));
    cursor += 46 + largoNombre + largoExtra + largoNota;
    if (!/^xl\/(sharedStrings\.xml|worksheets\/[^/]+\.xml)$/.test(nombre)) continue;
    const inicio = local + 30 + view.getUint16(local + 26, true) + view.getUint16(local + 28, true);
    const cuerpo = data.subarray(inicio, inicio + comprimido);
    const xml = metodo === 0 ? new TextDecoder().decode(cuerpo) : await inflar(cuerpo);
    if (nombre.endsWith("sharedStrings.xml")) compartidos = xml; else hojas.push({ nombre, xml });
  }
  if (hojas.length === 0) throw new Error("El libro no tiene hojas que se puedan leer.");
  return { compartidos, hojas: hojas.sort((x, y) => x.nombre.localeCompare(y.nombre, undefined, { numeric: true })).map(item => item.xml) };
}

export const esLibro = (buffer: ArrayBuffer) => buffer.byteLength > 4 && new DataView(buffer).getUint32(0, true) === 0x04034b50;
export const TOPE_ARCHIVO = TOPE_BYTES;

async function delLibro(buffer: ArrayBuffer): Promise<string[]> {
  const { compartidos, hojas } = await xmlDeLibro(buffer);
  // Solo el contenido de las celdas: textos compartidos, textos en línea y valores.
  const celdas = [compartidos, ...hojas].flatMap(xml => [...xml.matchAll(/<(?:t|v)(?:\s[^>]*)?>([^<]*)<\/(?:t|v)>/g)].map(match => match[1]));
  return delTexto(celdas.join("\n"));
}

export async function placasDeArchivo(file: File): Promise<string[]> {
  if (file.size > TOPE_BYTES) throw new Error("El archivo pesa más de 12 MB. Divídelo o deja solo la columna de placas.");
  const buffer = await file.arrayBuffer();
  if (esLibro(buffer)) return delLibro(buffer);
  if (/\.xls$/i.test(file.name)) throw new Error("Guarda el libro como .xlsx o como CSV y vuelve a cargarlo.");
  return delTexto(decodificar(buffer));
}
