/**
 * Lectura de los archivos con los datos del activo, los mantenimientos y los siniestros. Portada de Kyverum
 * (shared/activos.ts); la validación definitiva la repite el servidor. Nunca se leen columnas de personas.
 */
import { PLACA } from "@/lib/flota/placas";
import { fechaDeCelda, limpia, TITULO_PLACA } from "@/lib/flota/vencimientos";
import { RECLAMOS, TIPOS_MANTENIMIENTO, type TipoSiniestro } from "./catalogos";

/** Un valor en pesos escrito en una celda: «$1.250.000», «1,250,000», «1250000.50». null si no es un número. */
export function valorDeCelda(raw: string): number | null {
  const t = raw.trim().replace(/^\$\s*/, "").replace(/\s/g, "");
  if (!t) return null;
  let numero = t;
  if (/^\d{1,3}(\.\d{3})+(,\d+)?$/.test(t)) numero = t.replace(/\./g, "").replace(",", ".");
  else if (/^\d{1,3}(,\d{3})+(\.\d+)?$/.test(t)) numero = t.replace(/,/g, "");
  else if (!/^\d+([.,]\d+)?$/.test(t)) return null;
  else numero = t.replace(",", ".");
  const n = Number(numero);
  return Number.isFinite(n) && n >= 0 && n <= 99_999_999_999 ? n : null;
}


/** VIN o número de chasis de 17 caracteres (sin I, O ni Q). */
export const VIN = /^[A-HJ-NPR-Z0-9]{17}$/;
/** Un entero de kilometraje: «45.300», «45300 km», «45,300». */
export function kilometrajeDeCelda(raw: string): number | null {
  const texto = raw.trim().replace(/\s*(KM|KMS|KILOMETROS?)\.?$/i, "");
  if (!/^\d{1,3}([.,\s]?\d{3})*$|^\d+$/.test(texto)) return null;
  const n = Number(texto.replace(/[.,\s]/g, ""));
  return Number.isInteger(n) && n >= 0 && n <= 5_000_000 ? n : null;
}
const texto = (raw: string, max: number) => { const t = raw.trim().replace(/\s+/g, " "); return t ? t.slice(0, max) : null; };

type Cabecera = { fila: number; columnas: string[] };
function cabeceraDe(tabla: string[][]): Cabecera | null {
  const fila = tabla.slice(0, 15).findIndex(row => row.some(cell => TITULO_PLACA.test(limpia(cell))));
  return fila < 0 ? null : { fila, columnas: tabla[fila].map(limpia) };
}
const indice = (cab: Cabecera, patron: RegExp, excluye: RegExp = /^$/) => cab.columnas.findIndex(text => patron.test(text) && !excluye.test(text));
const placaDe = (raw: string) => { const placa = limpia(raw).replace(/[\s-]/g, ""); return PLACA.test(placa) ? placa : null; };

export type FilaActivo = { placa: string; marca: string | null; linea: string | null; vin: string | null; entregado: string | null; valor: number | null; kilometraje: number | null };
/** Datos del activo por placa: marca, línea, VIN o chasis, fecha de entrega, valor y kilometraje. */
export function activosDeTabla(tabla: string[][]) {
  const cab = cabeceraDe(tabla);
  const filas = new Map<string, FilaActivo>();
  let incompletas = 0, vinInvalidos = 0;
  const titulos = { marca: -1, linea: -1, vin: -1, entregado: -1, valor: -1, kilometraje: -1 };
  if (cab) {
    const cPlaca = indice(cab, /PLACA/);
    titulos.marca = indice(cab, /^MARCA/);
    titulos.linea = indice(cab, /^(LINEA|REFERENCIA|MODELO COMERCIAL)/);
    titulos.vin = indice(cab, /\bVIN\b|CHASIS|SERIE|BASTIDOR/, /MOTOR/);
    titulos.entregado = indice(cab, /ENTREGA|INICIO|ACTIVACION|DESEMBOLSO/, /SOAT|TECNO|RTM|LICENCIA/);
    titulos.valor = indice(cab, /VALOR|COSTO|PRECIO/, /CUOTA|CANON|IMPUESTO|MULTA|SOAT/);
    titulos.kilometraje = indice(cab, /KILOMETR|ODOMETR|\bKM\b/);
    for (const row of tabla.slice(cab.fila + 1)) {
      const placa = cPlaca >= 0 ? placaDe(row[cPlaca] ?? "") : null;
      if (!placa) { if (row.some(cell => cell.trim())) incompletas += 1; continue; }
      const celda = (i: number) => (i >= 0 ? row[i] ?? "" : "");
      const vinCrudo = limpia(celda(titulos.vin)).replace(/[\s-]/g, "");
      const vin = VIN.test(vinCrudo) ? vinCrudo : null;
      if (vinCrudo && !vin) vinInvalidos += 1;
      const fila: FilaActivo = {
        placa, marca: texto(celda(titulos.marca), 40), linea: texto(celda(titulos.linea), 60), vin,
        entregado: fechaDeCelda(celda(titulos.entregado)), valor: valorDeCelda(celda(titulos.valor)), kilometraje: kilometrajeDeCelda(celda(titulos.kilometraje)),
      };
      if (!fila.marca && !fila.linea && !fila.vin && !fila.entregado && fila.valor === null && fila.kilometraje === null) { incompletas += 1; continue; }
      filas.set(placa, fila);
    }
  }
  const titulo = (i: number) => (cab && i >= 0 ? tabla[cab.fila][i].trim() : null);
  return {
    filas: [...filas.values()], incompletas, vinInvalidos, conTitulos: Boolean(cab),
    columnas: { marca: titulo(titulos.marca), linea: titulo(titulos.linea), vin: titulo(titulos.vin), entregado: titulo(titulos.entregado), valor: titulo(titulos.valor), kilometraje: titulo(titulos.kilometraje) },
  };
}

export type FilaMantenimiento = { placa: string; fecha: string; tipo: (typeof TIPOS_MANTENIMIENTO)[number]; kilometraje: number | null; descripcion: string | null; taller: string | null; costo: number | null };
/** «Preventivo», «Mantenimiento programado», «Correctivo», «Reparación». */
export function tipoMantenimientoDe(raw: string): FilaMantenimiento["tipo"] | null {
  const t = limpia(raw);
  if (/PREVENT|PROGRAMAD|RUTINA|REVISION DE \d|CAMBIO DE ACEITE|SINCRONIZ/.test(t)) return "preventivo";
  if (/CORRECT|REPARA|DANO|AVERIA|FALLA|SINIESTRO|COLISION/.test(t)) return "correctivo";
  return null;
}
/** Mantenimientos por placa y fecha. El tipo sale de su columna o, si no la hay, de la descripción del trabajo. */
export function mantenimientosDeTabla(tabla: string[][]) {
  const cab = cabeceraDe(tabla);
  const filas = new Map<string, FilaMantenimiento>();
  let incompletas = 0, sinTipo = 0;
  const t = { fecha: -1, tipo: -1, kilometraje: -1, descripcion: -1, taller: -1, costo: -1 };
  if (cab) {
    const cPlaca = indice(cab, /PLACA/);
    t.fecha = indice(cab, /FECHA/, /SOAT|TECNO|RTM|PROXIM|SIGUIENTE/);
    t.tipo = indice(cab, /^TIPO|CLASE DE MANT|CLASIFICACION/);
    t.kilometraje = indice(cab, /KILOMETR|ODOMETR|\bKM\b/, /PROXIM|SIGUIENTE/);
    t.descripcion = indice(cab, /DESCRIPCION|TRABAJO|SERVICIO|ACTIVIDAD|DETALLE|OBSERVACION/);
    t.taller = indice(cab, /TALLER|PROVEEDOR|CONCESIONARIO/);
    t.costo = indice(cab, /COSTO|VALOR|TOTAL/);
    for (const row of tabla.slice(cab.fila + 1)) {
      if (!row.some(cell => cell.trim())) continue;
      const celda = (i: number) => (i >= 0 ? row[i] ?? "" : "");
      const placa = cPlaca >= 0 ? placaDe(row[cPlaca] ?? "") : null;
      const fecha = fechaDeCelda(celda(t.fecha));
      if (!placa || !fecha) { incompletas += 1; continue; }
      const descripcion = texto(celda(t.descripcion), 300);
      const tipo = tipoMantenimientoDe(celda(t.tipo)) ?? tipoMantenimientoDe(descripcion ?? "");
      if (!tipo) { sinTipo += 1; continue; }
      const fila: FilaMantenimiento = { placa, fecha, tipo, kilometraje: kilometrajeDeCelda(celda(t.kilometraje)), descripcion, taller: texto(celda(t.taller), 80), costo: valorDeCelda(celda(t.costo)) };
      filas.set(`${placa}|${fecha}|${tipo}|${descripcion ?? ""}`, fila);
    }
  }
  const titulo = (i: number) => (cab && i >= 0 ? tabla[cab.fila][i].trim() : null);
  return { filas: [...filas.values()], incompletas, sinTipo, conTitulos: Boolean(cab), columnas: { fecha: titulo(t.fecha), tipo: titulo(t.tipo), kilometraje: titulo(t.kilometraje), costo: titulo(t.costo) } };
}

export type FilaSiniestro = { placa: string; ocurrido: string; tipo: TipoSiniestro; heridos: number; fallecidos: number; municipio: string | null; costoDirecto: number | null; indemnizado: number | null; reclamo: (typeof RECLAMOS)[number] };
/** El nivel del siniestro a partir de su descripción o de cuántos heridos y fallecidos dejó. */
export function tipoSiniestroDe(raw: string, heridos: number, fallecidos: number): TipoSiniestro | null {
  const t = limpia(raw);
  if (fallecidos > 0 || /MUERT|FALLEC|FATAL|HOMICIDIO/.test(t)) return "fatalidad";
  if (/HURTO|ROBO|SUSTRAC/.test(t)) return "hurto";
  if (/GRAVE/.test(t)) return "heridos_graves";
  if (heridos > 0 || /HERID|LESION|LESIONAD/.test(t)) return "heridos_leves";
  if (/DANO|DANOS|CHOQUE|COLISION|VOLCAMIENTO|ATROPELL|CAIDA|PERDIDA PARCIAL|PERDIDA TOTAL/.test(t)) return "solo_danos";
  return null;
}
const enteroDe = (raw: string) => { const n = Number(raw.trim().replace(/\.0+$/, "")); return Number.isInteger(n) && n >= 0 && n <= 500 ? n : 0; };
function reclamoDe(raw: string): FilaSiniestro["reclamo"] {
  const t = limpia(raw);
  if (/NEGAD|OBJETAD|RECHAZ|DESIST/.test(t)) return "negado";
  if (/PAGAD|INDEMNIZAD|CERRAD|LIQUIDAD/.test(t)) return "pagado";
  if (/TRAMITE|ABIERT|RECLAM|PENDIENTE|EN ESTUDIO|AVISAD/.test(t)) return "en_tramite";
  return "sin_reclamo";
}
/**
 * Siniestros por placa y fecha, como los entrega una aseguradora. Nunca se leen columnas de personas: aunque el archivo
 * traiga nombres o documentos de conductores o lesionados, solo se toman los números.
 */
export function siniestrosDeTabla(tabla: string[][]) {
  const cab = cabeceraDe(tabla);
  const filas = new Map<string, FilaSiniestro>();
  let incompletas = 0, sinTipo = 0;
  if (cab) {
    const cPlaca = indice(cab, /PLACA/);
    const cFecha = indice(cab, /FECHA/, /AVISO|PAGO|RECLAM|RADICA|CIERRE/);
    const cTipo = indice(cab, /TIPO|CLASE|GRAVEDAD|COBERTURA|AMPARO|CAUSA|DESCRIPCION/);
    const cHeridos = indice(cab, /HERID|LESIONAD/);
    const cFallecidos = indice(cab, /FALLECID|MUERT|VICTIMAS? FATAL/);
    const cMunicipio = indice(cab, /MUNICIPIO|CIUDAD|LUGAR/);
    const cCosto = indice(cab, /COSTO|VALOR (DEL )?(SINIESTRO|DANO|RECLAM)|PERDIDA|ESTIMAD/, /PAGAD|INDEMNIZ/);
    const cIndemnizado = indice(cab, /PAGAD|INDEMNIZ/);
    const cReclamo = indice(cab, /ESTADO/);
    for (const row of tabla.slice(cab.fila + 1)) {
      if (!row.some(cell => cell.trim())) continue;
      const celda = (i: number) => (i >= 0 ? row[i] ?? "" : "");
      const placa = cPlaca >= 0 ? placaDe(row[cPlaca] ?? "") : null;
      const ocurrido = fechaDeCelda(celda(cFecha));
      if (!placa || !ocurrido) { incompletas += 1; continue; }
      const heridos = enteroDe(celda(cHeridos)), fallecidos = enteroDe(celda(cFallecidos));
      const tipo = tipoSiniestroDe(celda(cTipo), heridos, fallecidos);
      if (!tipo) { sinTipo += 1; continue; }
      filas.set(`${placa}|${ocurrido}|${tipo}`, { placa, ocurrido, tipo, heridos, fallecidos, municipio: texto(celda(cMunicipio), 80), costoDirecto: valorDeCelda(celda(cCosto)), indemnizado: valorDeCelda(celda(cIndemnizado)), reclamo: reclamoDe(celda(cReclamo)) });
    }
  }
  return { filas: [...filas.values()], incompletas, sinTipo, conTitulos: Boolean(cab) };
}

