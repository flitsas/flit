/**
 * Diseño de los documentos PDF: los colores, la escala de tamaños y las piezas comunes (encabezado, antetítulo, título
 * con subrayado, recuadros de datos, tablas, pastillas de estado y pie de página). Todos los generadores dibujan con
 * estas piezas; ninguno escribe un color o un tamaño propio. La tipografía es Poppins 400 y 600, la de la marca.
 */
import fs from "node:fs";
import path from "node:path";
import PDFDocument from "pdfkit";
import { digitoVerificacion } from "./simit";

export type Doc = PDFKit.PDFDocument;

/** Colores por rol. El turquesa decorativo solo se usa en formas, nunca en texto. */
export const COLOR = {
  accion: "#162744",
  texto: "#14233d",
  secundario: "#48556b",
  terciario: "#60708a",
  borde: "#e2e8f3",
  divisor: "#edf1f8",
  cielo: "#e1eafa",
  lineaCielo: "#4c85e6",
  decorativo: "#00dbd5",
  destacado: "#008481",
  aviso: "#a04305",
  avisoSuave: "#f6ece6",
  peligro: "#b13838",
  peligroSuave: "#f7e9e9",
  hundida: "#edf2fa",
  blanco: "#ffffff",
} as const;

/** Escala fija de tamaños, en puntos. */
export const TAM = { micro: 7, caption: 8.5, cuerpo: 10, titulo: 12, encabezado: 20, cifra: 16 } as const;

/** Radios de las formas, en puntos. */
export const RADIO = { celda: 5, recuadro: 10, cabecera: 18 } as const;

export const recurso = (file: string) => {
  const built = path.resolve(import.meta.dirname, "assets", file);
  return fs.existsSync(built) ? built : path.resolve(import.meta.dirname, "..", "server", "assets", file);
};
const LOGO = JSON.parse(fs.readFileSync(recurso("logo.json"), "utf8")) as { ancho: number; alto: number; trazos: string[] };

const fechaHora = new Intl.DateTimeFormat("es-CO", { dateStyle: "long", timeStyle: "short", timeZone: "America/Bogota" });
export const generadoEl = () => fechaHora.format(new Date());
export const nitConDigito = (nit: string) => `${Number(nit).toLocaleString("es-CO")}-${digitoVerificacion(nit)}`;

/** Hoja carta con la tipografía de la marca registrada como "r" (400) y "b" (600). */
export function nuevoDocumento(options: PDFKit.PDFDocumentOptions): Doc {
  const doc = new PDFDocument({ size: "LETTER", bufferPages: true, lang: "es-CO", ...options });
  doc.registerFont("r", recurso("poppins-400.woff"));
  doc.registerFont("b", recurso("poppins-600.woff"));
  doc.font("r").fontSize(TAM.cuerpo).fillColor(COLOR.texto);
  return doc;
}

/** Logo de FLIT en trazos vectoriales. Devuelve el ancho que ocupa. */
export function logoFlit(doc: Doc, x: number, y: number, alto: number, color: string = COLOR.accion) {
  const escala = alto / LOGO.alto;
  doc.save().translate(x, y).scale(escala);
  for (const trazo of LOGO.trazos) doc.path(trazo).fill(color);
  doc.restore();
  return LOGO.ancho * escala;
}

/** Antetítulo en mayúsculas con el color destacado legible. */
export function antetitulo(doc: Doc, texto: string, x: number, y: number, ancho: number) {
  doc.font("b").fontSize(TAM.micro).fillColor(COLOR.destacado).text(texto.toUpperCase(), x, y, { width: ancho, characterSpacing: 1.1 });
}

/** Subrayado corto y redondeado bajo el título, en degradado de línea cielo a cielo. */
export function subrayado(doc: Doc, x: number, y: number) {
  const degradado = doc.linearGradient(x, y, x + 48, y);
  degradado.stop(0, COLOR.lineaCielo).stop(1, COLOR.cielo);
  doc.roundedRect(x, y, 48, 4, 2).fill(degradado);
}

/** Título del documento en el color de acción, con su subrayado. Devuelve la posición vertical siguiente. */
export function titulo(doc: Doc, texto: string, x: number, y: number, ancho: number, tam: number = TAM.encabezado) {
  doc.font("b").fontSize(tam).fillColor(COLOR.accion).text(texto, x, y, { width: ancho, lineGap: 1 });
  const abajo = doc.y + 5;
  subrayado(doc, x, abajo);
  return abajo + 4;
}

export type Tono = "ok" | "aviso" | "peligro" | "neutro";
const PASTILLA: Record<Tono, { fondo: string; texto: string }> = {
  ok: { fondo: COLOR.cielo, texto: COLOR.accion },
  aviso: { fondo: COLOR.avisoSuave, texto: COLOR.aviso },
  peligro: { fondo: COLOR.peligroSuave, texto: COLOR.peligro },
  neutro: { fondo: COLOR.hundida, texto: COLOR.secundario },
};
export const anchoPastilla = (doc: Doc, texto: string) => doc.font("b").fontSize(TAM.caption).widthOfString(texto) + 20;

/** Pastilla de estado: fondo suave y texto del color del rol. Devuelve su ancho. */
export function pastilla(doc: Doc, texto: string, x: number, y: number, tono: Tono) {
  const ancho = anchoPastilla(doc, texto), colores = PASTILLA[tono];
  doc.roundedRect(x, y, ancho, 18, 9).fill(colores.fondo);
  doc.font("b").fontSize(TAM.caption).fillColor(colores.texto).text(texto, x + 10, y + 4.2, { lineBreak: false });
  return ancho;
}

export type Recuadro = { label: string; value: string; note?: string; tone?: "ok" | "run" };

/** Datos clave en recuadros cielo de la misma altura: etiqueta pequeña, cifra y nota opcional. */
export function recuadros(doc: Doc, x: number, ancho: number, items: Recuadro[], margenInferior: number) {
  const gap = 10, w = (ancho - gap * (items.length - 1)) / items.length, interior = w - 24;
  // La cifra baja de tamaño hasta caber en una línea; la nota se mide para que nunca se corte.
  const tamCifra = items.map(item => { let tam: number = TAM.cifra; while (tam > TAM.cuerpo && doc.font("b").fontSize(tam).widthOfString(item.value) > interior) tam -= 0.5; return tam; });
  const altoEtiqueta = Math.max(...items.map(item => doc.font("b").fontSize(TAM.micro).heightOfString(item.label.toUpperCase(), { width: interior, characterSpacing: 0.6 })));
  const altoNota = Math.max(0, ...items.map(item => (item.note ? doc.font("r").fontSize(TAM.micro + 0.5).heightOfString(item.note, { width: interior, lineGap: 1 }) : 0)));
  const h = 12 + altoEtiqueta + 6 + TAM.cifra + 6 + (altoNota ? altoNota + 4 : 0) + 10;
  if (doc.y + h + 10 > doc.page.height - margenInferior) doc.addPage();
  const y = doc.y;
  items.forEach((item, index) => {
    const left = x + index * (w + gap);
    doc.roundedRect(left, y, w, h, RADIO.recuadro).fill(COLOR.cielo);
    doc.font("b").fontSize(TAM.micro).fillColor(COLOR.secundario).text(item.label.toUpperCase(), left + 12, y + 12, { width: interior, characterSpacing: 0.6 });
    const yCifra = y + 12 + altoEtiqueta + 6;
    doc.font("b").fontSize(tamCifra[index]).fillColor(item.tone === "ok" ? COLOR.accion : item.tone === "run" ? COLOR.aviso : COLOR.texto)
      .text(item.value, left + 12, yCifra + (TAM.cifra - tamCifra[index]) / 2, { width: interior, lineBreak: false });
    if (item.note) doc.font("r").fontSize(TAM.micro + 0.5).fillColor(COLOR.secundario).text(item.note, left + 12, yCifra + TAM.cifra + 8, { width: interior, lineGap: 1 });
  });
  doc.x = x;
  doc.y = y + h + 12;
}

/** `tono` dibuja la celda como pastilla de estado con el color de su rol. */
export type Columna = { title: string; width: number; right?: boolean; tono?: (valor: string) => Tono | null };

/**
 * Tabla con cabecera hundida que se repite en cada hoja, filas con divisor fino y cifras a la derecha. `width` es la
 * fracción del ancho. La fila se mide antes de dibujarla: si no cabe, pasa entera a la hoja siguiente.
 */
/**
 * Tabla con cabecera hundida y divisor fino. `alFinal` es el alto de lo que debe ir pegado a la última fila (un total):
 * si no cabe con ella, la última fila pasa a la hoja siguiente para que el total nunca quede solo en una hoja.
 */
export function tabla(doc: Doc, x: number, total: number, columns: Columna[], rows: string[][], margenInferior: number, alFinal = 0) {
  const xs: number[] = [];
  let acc = x;
  for (const column of columns) { xs.push(acc); acc += column.width * total; }
  const limite = () => doc.page.height - margenInferior;
  const header = () => {
    doc.font("b").fontSize(TAM.micro);
    const alto = Math.max(20, ...columns.map(column => doc.heightOfString(column.title.toUpperCase(), { width: column.width * total - 12, characterSpacing: 0.5 }) + 12));
    const y = doc.y;
    doc.roundedRect(x, y, total, alto, RADIO.celda).fill(COLOR.hundida);
    columns.forEach((column, index) => {
      doc.font("b").fontSize(TAM.micro).fillColor(COLOR.secundario).text(column.title.toUpperCase(), xs[index] + 6, y + 6.5, { width: column.width * total - 12, align: column.right ? "right" : "left", characterSpacing: 0.5 });
    });
    doc.y = y + alto;
  };
  if (doc.y + 60 > limite()) doc.addPage();
  header();
  rows.forEach((row, posicion) => {
    const heights = row.map((cell, index) => doc.font(index === 0 ? "b" : "r").fontSize(TAM.caption).heightOfString(cell || " ", { width: columns[index].width * total - 12 }));
    const h = Math.max(18, Math.max(...heights) + 9);
    const reserva = posicion === rows.length - 1 ? alFinal : 0;
    if (doc.y + h + reserva > limite()) { doc.addPage(); header(); }
    const y = doc.y;
    row.forEach((cell, index) => {
      const tono = cell ? columns[index].tono?.(cell) : null;
      if (tono) { pastilla(doc, cell, xs[index] + 6, y + (h - 18) / 2, tono); return; }
      doc.font(index === 0 ? "b" : "r").fontSize(TAM.caption).fillColor(index === 0 || columns[index].right ? COLOR.texto : COLOR.secundario)
        .text(cell, xs[index] + 6, y + 5, { width: columns[index].width * total - 12, align: columns[index].right ? "right" : "left" });
    });
    doc.moveTo(x, y + h).lineTo(x + total, y + h).lineWidth(0.6).strokeColor(COLOR.divisor).stroke();
    doc.y = y + h;
  });
  doc.x = x;
}

/** Texto de un renglón que baja de tamaño hasta caber en el ancho, sin cortarse. */
function renglon(doc: Doc, texto: string, x: number, y: number, ancho: number, font: "r" | "b", color: string, align: "left" | "right" = "left") {
  let tam: number = TAM.micro;
  while (tam > 5.5 && doc.font(font).fontSize(tam).widthOfString(texto) > ancho) tam -= 0.25;
  doc.font(font).fontSize(tam).fillColor(color).text(texto, x, y, { width: ancho, align, lineBreak: false });
}

export type Pie = { documento: string; empresa?: { nombre: string; nit: string } | null; logo: boolean };

/**
 * Pie de cada hoja con los datos de la empresa, el documento, la fecha de generación y la paginación. Se escribe al
 * final, cuando ya se sabe cuántas hojas hay. `antes` dibuja lo que la hoja lleve arriba (membrete o encabezado).
 */
export function pie(doc: Doc, x: number, ancho: number, datos: Pie, antes?: (hoja: number) => void) {
  const generado = generadoEl();
  const range = doc.bufferedPageRange();
  for (let index = 0; index < range.count; index += 1) {
    doc.switchToPage(range.start + index);
    const bottom = doc.page.margins.bottom;
    doc.page.margins.bottom = 0; // para escribir en el margen sin que se abra otra hoja
    antes?.(index);
    const y = doc.page.height - 50;
    doc.moveTo(x, y).lineTo(x + ancho, y).lineWidth(0.6).strokeColor(COLOR.borde).stroke();
    const izquierda = datos.logo ? x + logoFlit(doc, x, y + 9, 11) + 12 : x;
    const util = x + ancho - 90 - izquierda;
    const empresa = datos.empresa ? `${datos.empresa.nombre} · NIT ${nitConDigito(datos.empresa.nit)}` : "FLIT · Seguimiento de comparendos";
    renglon(doc, empresa, izquierda, y + 8, util, "b", COLOR.secundario);
    renglon(doc, `${datos.documento} · Generado el ${generado}`, izquierda, y + 18, util, "r", COLOR.secundario);
    renglon(doc, `Página ${index + 1} de ${range.count}`, x + ancho - 86, y + 8, 86, "b", COLOR.secundario, "right");
    doc.page.margins.bottom = bottom;
  }
}

/** Encabezado de una carta sin membrete: el nombre y el NIT de la empresa que la suscribe, con un divisor fino. */
export function encabezadoEmpresa(doc: Doc, x: number, ancho: number, empresa: { nombre: string; nit: string }) {
  doc.font("b").fontSize(TAM.caption + 1).fillColor(COLOR.accion).text(empresa.nombre.toUpperCase(), x, 34, { width: ancho, characterSpacing: 0.4, lineBreak: false });
  doc.font("r").fontSize(TAM.micro + 0.5).fillColor(COLOR.secundario).text(`NIT ${nitConDigito(empresa.nit)}`, x, 47, { width: ancho, lineBreak: false });
  doc.moveTo(x, 62).lineTo(x + ancho, 62).lineWidth(0.6).strokeColor(COLOR.borde).stroke();
}

/** Margen superior de una carta: debajo del membrete de la empresa o de su encabezado de nombre y NIT. */
export const MARGEN_CARTA = 64;
export const margenCarta = (conMembrete: boolean) => (conMembrete ? MARGEN_CARTA + 46 : MARGEN_CARTA + 16);

/**
 * Piezas de redacción de una carta formal: párrafo justificado, título de capítulo, lista numerada y bloque de cifras
 * clave. El diseño ordena y jerarquiza; el texto que reciben no se modifica.
 */
export function redaccion(doc: Doc, x: number, w: number) {
  const room = (height: number) => { if (doc.y + height > doc.page.height - doc.page.margins.bottom) doc.addPage(); };
  const para = (text: string, gap = 8) => { doc.font("r").fontSize(TAM.cuerpo).fillColor(COLOR.texto).text(text, x, doc.y, { width: w, align: "justify", lineGap: 2.5 }); doc.moveDown(gap / 12); };
  const heading = (text: string) => {
    room(70);
    doc.moveDown(0.6);
    doc.font("b").fontSize(TAM.cuerpo + 0.5).fillColor(COLOR.accion).text(text.toUpperCase(), x, doc.y, { width: w, characterSpacing: 0.5 });
    const y = doc.y + 3;
    doc.moveTo(x, y).lineTo(x + w, y).lineWidth(0.6).strokeColor(COLOR.divisor).stroke();
    doc.y = y + 7;
  };
  const numbered = (items: string[]) => {
    items.forEach((text, index) => {
      room(40);
      const y = doc.y;
      doc.font("b").fontSize(TAM.cuerpo).fillColor(COLOR.accion).text(`${index + 1}.`, x, y, { width: 22 });
      doc.font("r").fillColor(COLOR.texto).text(text, x + 22, y, { width: w - 22, align: "justify", lineGap: 2.5 });
      doc.moveDown(0.45);
    });
  };
  /** Bloque de apertura: antetítulo, título con subrayado y los datos clave en un recuadro cielo. */
  const apertura = (ante: string, nombre: string, datos: [string, string][]) => {
    let y = doc.page.margins.top;
    antetitulo(doc, ante, x, y, w);
    y = titulo(doc, nombre, x, doc.y + 3, w, TAM.titulo + 4) + 12;
    const col = w / datos.length;
    doc.font("b").fontSize(TAM.caption);
    const alto = 14 + TAM.micro + 4 + Math.max(...datos.map(([, valor]) => doc.heightOfString(valor, { width: col - 24 }))) + 12;
    doc.roundedRect(x, y, w, alto, RADIO.recuadro).fill(COLOR.cielo);
    datos.forEach(([etiqueta, valor], index) => {
      const left = x + index * col + 14;
      if (index > 0) doc.moveTo(x + index * col, y + 10).lineTo(x + index * col, y + alto - 10).lineWidth(0.6).strokeColor(COLOR.blanco).stroke();
      doc.font("b").fontSize(TAM.micro).fillColor(COLOR.secundario).text(etiqueta.toUpperCase(), left, y + 12, { width: col - 24, characterSpacing: 0.6, lineBreak: false });
      doc.font("b").fontSize(TAM.caption).fillColor(COLOR.accion).text(valor, left, y + 12 + TAM.micro + 5, { width: col - 24 });
    });
    doc.x = x;
    doc.y = y + alto + 20;
  };
  /** Línea y datos de quien firma. */
  const lineaFirma = () => { doc.moveTo(x, doc.y).lineTo(x + 230, doc.y).lineWidth(0.7).strokeColor(COLOR.texto).stroke(); doc.moveDown(0.4); };
  return { room, para, heading, numbered, apertura, lineaFirma };
}
