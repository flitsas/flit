import { crc32, deflateRawSync } from "node:zlib";

/** Tarifarios .xlsx con datos inventados, sin dependencias: celdas de texto en línea y números. */
type Celda = string | number | null | undefined;
type Hoja = { nombre: string; filas: Celda[][] };

const ENCABEZADOS = [
  "CÓDIGO TRÁMITE *", "TRÁMITE", "VARIANTE", "CLASE *", "NOMBRE EN EL DOCUMENTO", "TIPO EN FLIT", "DERECHOS DEL ORGANISMO",
  "DERECHOS MINISTERIO", "DERECHOS RUNT", "CUPL (MINISTERIO + RUNT EN UN COBRO)", "LICENCIA, TARJETA O LÁMINA",
  "ESPECIE VENAL PLACA", "EXPEDICIÓN DE PLACA", "PERMISO PROVISIONAL SIN PLACA", "AUTOADHESIVOS (TAXI)",
  "TARJETA DE OPERACIÓN", "TOTAL *", "SUMA DE CONCEPTOS", "CONTROL", "PÁGINA", "OBSERVACIÓN",
];

export interface FilaExcel {
  codigo: string;
  clase?: string;
  variante?: string;
  tipo?: string;
  organismo?: number | string;
  runt?: number | string;
  total?: number | string | null;
  observacion?: string;
}

export interface CobroExcel {
  concepto: string;
  aplica?: string;
  tramites?: string;
  clase?: string;
  tipo?: string;
  valor?: number | string | null;
  observacion?: string;
}

const xml = (t: string) => t.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
const columna = (i: number): string => (i < 26 ? "" : columna(Math.floor(i / 26) - 1)) + String.fromCharCode(65 + (i % 26));

function hojaXml(filas: Celda[][]): string {
  const cuerpo = filas.map((fila, f) => {
    const celdas = fila.map((v, c) => {
      const ref = `${columna(c)}${f + 1}`;
      if (v === null || v === undefined || v === "") return "";
      return typeof v === "number"
        ? `<c r="${ref}"><v>${v}</v></c>`
        : `<c r="${ref}" t="inlineStr"><is><t xml:space="preserve">${xml(v)}</t></is></c>`;
    });
    return `<row r="${f + 1}">${celdas.join("")}</row>`;
  });
  return `<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>${cuerpo.join("")}</sheetData></worksheet>`;
}

function zip(entradas: [string, string][]): Buffer {
  const locales: Buffer[] = [];
  const centrales: Buffer[] = [];
  let offset = 0;
  for (const [ruta, texto] of entradas) {
    const nombre = Buffer.from(ruta);
    const original = Buffer.from(texto);
    const datos = deflateRawSync(original);
    // Campos comunes a la cabecera local y a la central, desde «versión necesaria» hasta «largo del nombre».
    const comunes = Buffer.alloc(26);
    comunes.writeUInt16LE(20, 0);
    comunes.writeUInt16LE(8, 4);
    comunes.writeUInt16LE(0x21, 8);
    comunes.writeUInt32LE(crc32(original), 10);
    comunes.writeUInt32LE(datos.length, 14);
    comunes.writeUInt32LE(original.length, 18);
    comunes.writeUInt16LE(nombre.length, 22);
    const firma = Buffer.from([0x50, 0x4b, 3, 4]);
    locales.push(firma, comunes, nombre, datos);
    const fin = Buffer.alloc(14);
    fin.writeUInt32LE(offset, 10);
    centrales.push(Buffer.from([0x50, 0x4b, 1, 2, 20, 0]), comunes, fin, nombre);
    offset += 30 + nombre.length + datos.length;
  }
  const central = Buffer.concat(centrales);
  const fin = Buffer.alloc(22);
  fin.writeUInt32LE(0x06054b50, 0);
  fin.writeUInt16LE(entradas.length, 8);
  fin.writeUInt16LE(entradas.length, 10);
  fin.writeUInt32LE(central.length, 12);
  fin.writeUInt32LE(offset, 16);
  return Buffer.concat([...locales, central, fin]);
}

function libro(hojas: Hoja[]): Buffer {
  const rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
  const cab = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>';
  const tipo = "application/vnd.openxmlformats-officedocument.spreadsheetml";
  return zip([
    ["[Content_Types].xml", `${cab}<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="${tipo}.sheet.main+xml"/>${hojas.map((_, i) => `<Override PartName="/xl/worksheets/sheet${i + 1}.xml" ContentType="${tipo}.worksheet+xml"/>`).join("")}</Types>`],
    ["_rels/.rels", `${cab}<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="${rel}/officeDocument" Target="xl/workbook.xml"/></Relationships>`],
    ["xl/workbook.xml", `${cab}<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="${rel}"><sheets>${hojas.map((h, i) => `<sheet name="${xml(h.nombre)}" sheetId="${i + 1}" r:id="rId${i + 1}"/>`).join("")}</sheets></workbook>`],
    ["xl/_rels/workbook.xml.rels", `${cab}<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">${hojas.map((_, i) => `<Relationship Id="rId${i + 1}" Type="${rel}/worksheet" Target="worksheets/sheet${i + 1}.xml"/>`).join("")}</Relationships>`],
    ...hojas.map((h, i): [string, string] => [`xl/worksheets/sheet${i + 1}.xml`, hojaXml(h.filas)]),
  ]);
}

const NA = "NO APLICA";

function hojaTarifas(titulo: string, filas: FilaExcel[]): Hoja {
  return {
    nombre: "Tarifas",
    filas: [
      [titulo], [], [], ENCABEZADOS,
      ...filas.map((f): Celda[] => {
        const suma = [f.organismo, f.runt].reduce<number>((a, v) => a + (typeof v === "number" ? v : 0), 0);
        const total = f.total === undefined ? suma : f.total;
        return [f.codigo, `Trámite ${f.codigo}`, f.variante, f.clase ?? "CARRO", `${f.codigo} del organismo`, f.tipo,
          f.organismo ?? NA, NA, f.runt ?? NA, NA, NA, NA, NA, NA, NA, NA, total, suma, "", "12", f.observacion];
      }),
    ],
  };
}

const archivo = (name: string, buffer: Buffer) => ({
  name,
  mimeType: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
  buffer,
});

/** Formato de una sola hoja: el código y el año van en el título. */
export function excelUnaHoja(nombre: string, codigoOt: string, anio: number, filas: FilaExcel[]) {
  return archivo(nombre, libro([hojaTarifas(`Tarifas Organismo Prueba ${anio} (código ${codigoOt})`, filas)]));
}

/** Formato de libro: hojas Organismo, Tarifas, Cobros adicionales y Otros servicios. */
export function excelLibro(
  nombre: string, codigoOt: string, anio: number, filas: FilaExcel[], cobros: CobroExcel[], impuesto = "SI",
) {
  return archivo(nombre, libro([
    { nombre: "Organismo", filas: [["Datos del organismo"], [], ["Código del organismo", codigoOt], ["Nombre en FLIT", "Organismo Prueba"], ["Año de las tarifas", anio], ["Cobra impuesto o semaforización", impuesto]] },
    hojaTarifas("Tarifas", filas),
    { nombre: "Cobros adicionales", filas: [["Cobros adicionales"], [], [], ["CONCEPTO", "¿APLICA? *", "TRÁMITES", "CLASE", "TIPO DE VALOR", "VALOR", "OBSERVACIÓN"],
      ...cobros.map((c): Celda[] => [c.concepto, c.aplica ?? "SI", c.tramites ?? "Todos", c.clase ?? "TODAS", c.tipo ?? "Fijo", c.valor, c.observacion])] },
    { nombre: "Otros servicios", filas: [["Otros servicios"], [], [], ["SERVICIO", "VALOR"], ["Fotocopia", 500]] },
  ]));
}
