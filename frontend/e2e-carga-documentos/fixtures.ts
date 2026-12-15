import { crc32, deflateRawSync } from 'node:zlib';
import { mkdirSync, writeFileSync, existsSync, statSync } from 'node:fs';
import { join } from 'node:path';

/**
 * Fixtures SIN datos reales: PDFs mínimos generados con texto de relleno, zips armados a mano y archivos grandes
 * generados al vuelo (ceros). Nada sale de un expediente real.
 */

export const CARPETA_FIXTURES = join('test-results', 'carga-documentos-fixtures');

/** PDF mínimo válido de una página; `texto` lo hace distinto byte a byte (cada archivo del lote es único). */
export function pdfMinimo(texto: string): Buffer {
  const seguro = texto.replace(/[()\\]/g, ' ');
  const flujo = `BT /F1 12 Tf 72 720 Td (${seguro}) Tj ET`;
  const objetos = [
    '<< /Type /Catalog /Pages 2 0 R >>',
    '<< /Type /Pages /Kids [3 0 R] /Count 1 >>',
    '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>',
    `<< /Length ${flujo.length} >>\nstream\n${flujo}\nendstream`,
    '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>',
  ];
  let cuerpo = '%PDF-1.4\n';
  const posiciones: number[] = [];
  objetos.forEach((o, i) => {
    posiciones.push(cuerpo.length);
    cuerpo += `${i + 1} 0 obj\n${o}\nendobj\n`;
  });
  const xref = cuerpo.length;
  cuerpo += `xref\n0 ${objetos.length + 1}\n0000000000 65535 f \n`;
  for (const p of posiciones) cuerpo += `${String(p).padStart(10, '0')} 00000 n \n`;
  cuerpo += `trailer\n<< /Size ${objetos.length + 1} /Root 1 0 R >>\nstartxref\n${xref}\n%%EOF\n`;
  return Buffer.from(cuerpo, 'latin1');
}

export interface EntradaZip {
  /** Ruta tal cual va en el zip (permite `../` y rutas absolutas para el zip hostil). */
  ruta: string;
  datos: Buffer;
  /** Tamaño declarado distinto del real: solo para la bomba (el contenido ya viene comprimido). */
  comprimido?: { datos: Buffer; tamanoOriginal: number; crc: number };
}

/** Escritor de zip mínimo (stored/deflate) sin dependencias: lo usan los fixtures y el zip hostil. */
export function construirZip(entradas: EntradaZip[]): Buffer {
  const locales: Buffer[] = [];
  const centrales: Buffer[] = [];
  let offset = 0;
  for (const e of entradas) {
    const nombre = Buffer.from(e.ruta, 'utf8');
    const comp = e.comprimido
      ? { metodo: 8, datos: e.comprimido.datos, original: e.comprimido.tamanoOriginal, crc: e.comprimido.crc }
      : { metodo: 8, datos: deflateRawSync(e.datos), original: e.datos.length, crc: crc32(e.datos) };
    const local = Buffer.alloc(30);
    local.writeUInt32LE(0x04034b50, 0);
    local.writeUInt16LE(20, 4);
    local.writeUInt16LE(0x0800, 6); // nombre UTF-8
    local.writeUInt16LE(comp.metodo, 8);
    local.writeUInt16LE(0, 10);
    local.writeUInt16LE(0x21, 12);
    local.writeUInt32LE(comp.crc >>> 0, 14);
    local.writeUInt32LE(comp.datos.length, 18);
    local.writeUInt32LE(comp.original, 22);
    local.writeUInt16LE(nombre.length, 26);
    local.writeUInt16LE(0, 28);
    locales.push(local, nombre, comp.datos);
    const central = Buffer.alloc(46);
    central.writeUInt32LE(0x02014b50, 0);
    central.writeUInt16LE(20, 4);
    central.writeUInt16LE(20, 6);
    central.writeUInt16LE(0x0800, 8);
    central.writeUInt16LE(comp.metodo, 10);
    central.writeUInt16LE(0, 12);
    central.writeUInt16LE(0x21, 14);
    central.writeUInt32LE(comp.crc >>> 0, 16);
    central.writeUInt32LE(comp.datos.length, 20);
    central.writeUInt32LE(comp.original, 24);
    central.writeUInt16LE(nombre.length, 28);
    central.writeUInt32LE(offset, 42);
    centrales.push(central, nombre);
    offset += 30 + nombre.length + comp.datos.length;
  }
  const dirCentral = Buffer.concat(centrales);
  const fin = Buffer.alloc(22);
  fin.writeUInt32LE(0x06054b50, 0);
  fin.writeUInt16LE(entradas.length, 8);
  fin.writeUInt16LE(entradas.length, 10);
  fin.writeUInt32LE(dirCentral.length, 12);
  fin.writeUInt32LE(offset, 16);
  return Buffer.concat([...locales, dirCentral, fin]);
}

/** Zip de la plantilla: una carpeta `ID_placa/` por trámite con sus archivos. */
export function zipPorCarpetas(carpetas: Record<string, Record<string, Buffer>>): Buffer {
  const entradas: EntradaZip[] = [];
  for (const [carpeta, archivos] of Object.entries(carpetas)) {
    for (const [nombre, datos] of Object.entries(archivos)) entradas.push({ ruta: `${carpeta}/${nombre}`, datos });
  }
  return construirZip(entradas);
}

/** Zip-slip: rutas que escapan de la carpeta, absolutas y con letra de unidad. */
export function zipSlip(): Buffer {
  const pdf = pdfMinimo('zip-slip');
  return construirZip([
    { ruta: '../../evil.pdf', datos: pdf },
    { ruta: '..\\..\\evil2.pdf', datos: pdf },
    { ruta: '/etc/evil3.pdf', datos: pdf },
    { ruta: 'C:/Windows/evil4.pdf', datos: pdf },
  ]);
}

/** Zip dentro de zip. */
export function zipAnidado(): Buffer {
  const interno = construirZip([{ ruta: 'FT1-0000001_AAA111/impronta.pdf', datos: pdfMinimo('anidado') }]);
  return construirZip([{ ruta: 'paquete.zip', datos: interno }]);
}

/** Bomba de descompresión: unos cientos de KB que declaran `mb` MB de ceros (más que el tope total del lote). */
export async function zipBomba(mb = 900): Promise<Buffer> {
  const { createDeflateRaw } = await import('node:zlib');
  const bloque = Buffer.alloc(1024 * 1024);
  const trozos: Buffer[] = [];
  const def = createDeflateRaw();
  def.on('data', (t: Buffer) => trozos.push(t));
  const fin = new Promise<void>((ok) => def.on('end', () => ok()));
  let crc = 0;
  for (let i = 0; i < mb; i++) {
    crc = crc32(bloque, crc);
    if (!def.write(bloque)) await new Promise<void>((ok) => def.once('drain', () => ok()));
  }
  def.end();
  await fin;
  return construirZip([
    {
      ruta: 'FT1-0000001_AAA111/impronta.pdf',
      datos: Buffer.alloc(0),
      comprimido: { datos: Buffer.concat(trozos), tamanoOriginal: mb * 1024 * 1024, crc },
    },
  ]);
}

/**
 * Escribe `contenido` en la carpeta de fixtures y devuelve la ruta. SIEMPRE reescribe (el zip lleva los ids de los trámites de
 * ESTA corrida); solo se reutiliza un archivo enorme ya generado si se da su `tamanoEsperado`.
 */
export function escribirFixture(nombre: string, contenido: Buffer | (() => Buffer), tamanoEsperado?: number): string {
  mkdirSync(CARPETA_FIXTURES, { recursive: true });
  const ruta = join(CARPETA_FIXTURES, nombre);
  if (!(tamanoEsperado !== undefined && existsSync(ruta) && statSync(ruta).size === tamanoEsperado)) {
    writeFileSync(ruta, typeof contenido === 'function' ? contenido() : contenido);
  }
  return ruta;
}

/** PDF válido de más de `mb` MB (relleno con un comentario de ceros tras %%EOF: sigue siendo un PDF válido). */
export function pdfGrande(mb: number): Buffer {
  const base = pdfMinimo(`grande ${mb} MB`);
  return Buffer.concat([base, Buffer.from('\n%'), Buffer.alloc(mb * 1024 * 1024 + 1024, 0x20)]);
}
