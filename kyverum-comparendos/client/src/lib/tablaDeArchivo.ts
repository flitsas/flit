/** Lee un archivo de la empresa (Excel .xlsx, CSV o texto) como una tabla de celdas de texto. Todo en el navegador. */
import { TOPE_ARCHIVO, decodificar, esLibro, xmlDeLibro } from "./placasDeArchivo";

const entidades = (text: string) => text.replace(/&lt;/g, "<").replace(/&gt;/g, ">").replace(/&quot;/g, '"').replace(/&apos;/g, "'").replace(/&#(\d+);/g, (_, code) => String.fromCodePoint(Number(code))).replace(/&amp;/g, "&");
/** «AB12» → índice de la columna AB, empezando en cero. */
const columna = (ref: string) => [...(/^[A-Z]+/.exec(ref)?.[0] ?? "A")].reduce((n, letra) => n * 26 + letra.charCodeAt(0) - 64, 0) - 1;

function delLibro(compartidos: string, hoja: string): string[][] {
  const textos = [...compartidos.matchAll(/<si>([\s\S]*?)<\/si>/g)].map(match => entidades([...match[1].matchAll(/<t(?:\s[^>]*)?>([^<]*)<\/t>/g)].map(t => t[1]).join("")));
  const filas: string[][] = [];
  for (const fila of hoja.matchAll(/<row[^>]*>([\s\S]*?)<\/row>/g)) {
    const celdas: string[] = [];
    for (const celda of fila[1].matchAll(/<c\s([^>]*?)(?:\/>|>([\s\S]*?)<\/c>)/g)) {
      const atributos = celda[1], dentro = celda[2] ?? "";
      const indice = columna(/r="([A-Z]+)\d+"/.exec(atributos)?.[1] ?? "A");
      const valor = /<v>([^<]*)<\/v>/.exec(dentro)?.[1] ?? "";
      const tipo = /t="(\w+)"/.exec(atributos)?.[1];
      const texto = tipo === "s" ? textos[Number(valor)] ?? "" : tipo === "inlineStr" ? entidades([...dentro.matchAll(/<t(?:\s[^>]*)?>([^<]*)<\/t>/g)].map(t => t[1]).join("")) : entidades(valor);
      if (indice >= 0 && indice < 200) celdas[indice] = texto;
    }
    filas.push(Array.from(celdas, value => value ?? ""));
  }
  return filas;
}

/** Parte un renglón de CSV respetando las comillas: «"Bogotá, D.C."» es una sola celda y «""» es una comilla. */
function partir(line: string, separador: string): string[] {
  const celdas: string[] = [];
  let actual = "", entre = false;
  for (let i = 0; i < line.length; i += 1) {
    const c = line[i];
    if (entre) {
      if (c === '"' && line[i + 1] === '"') { actual += '"'; i += 1; } else if (c === '"') entre = false; else actual += c;
    } else if (c === '"' && actual.trim() === "") { entre = true; actual = ""; } else if (c === separador) { celdas.push(actual.trim()); actual = ""; } else actual += c;
  }
  celdas.push(actual.trim());
  return celdas;
}

export function delTexto(text: string): string[][] {
  const lineas = text.replace(/^\uFEFF/, "").split(/\r?\n/).filter(line => line.trim());
  // El separador es el que más aparece en las primeras líneas, sin contar lo que va entre comillas.
  const muestra = lineas.slice(0, 10).join("\n").replace(/"[^"]*"/g, "");
  const separador = [";", "\t", ",", "|"].map(item => ({ item, n: muestra.split(item).length })).sort((x, y) => y.n - x.n)[0].item;
  return lineas.map(line => partir(line, separador));
}

const PLACA_SUELTA = /^[A-Z]{3}[\s-]?[0-9]{2}[A-Z0-9]?$|^[A-Z][0-9]{4,5}$|^[A-Z]{2}[0-9]{4}$/;
/** Cuántas celdas de una tabla parecen placas: sirve para elegir, entre varias hojas, la que tiene los datos. */
const placasEn = (tabla: string[][]) => tabla.reduce((n, fila) => n + fila.filter(celda => PLACA_SUELTA.test(celda.trim().toUpperCase())).length, 0);

export async function tablaDeArchivo(file: File): Promise<string[][]> {
  if (file.size > TOPE_ARCHIVO) throw new Error("El archivo pesa más de 12 MB. Divídelo o deja solo las columnas necesarias.");
  const buffer = await file.arrayBuffer();
  if (esLibro(buffer)) {
    const { compartidos, hojas } = await xmlDeLibro(buffer);
    // Se usa la hoja con más placas: es la que tiene los datos aunque otra tenga más renglones de notas.
    return hojas.map(hoja => delLibro(compartidos, hoja)).sort((x, y) => placasEn(y) - placasEn(x) || y.length - x.length)[0];
  }
  if (/\.xls$/i.test(file.name)) throw new Error("Guarda el libro como .xlsx o como CSV y vuelve a cargarlo.");
  return delTexto(decodificar(buffer));
}
