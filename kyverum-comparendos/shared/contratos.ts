/**
 * Contratos por vehículo y recobro. Un comparendo se atribuye al contrato que estaba vigente para esa placa el día
 * de la infracción. De cada contrato solo se toma la referencia de la empresa y sus fechas: ni nombres ni documentos.
 */
import { PLACA, TITULO_PLACA, fechaDeCelda, limpia } from "./vencimientos";

export const ESTADOS_RECOBRO = ["por_cobrar", "cobrado", "recuperado", "no_aplica"] as const;
export type EstadoRecobro = (typeof ESTADOS_RECOBRO)[number];
/** A qué estado puede pasar cada uno (la misma regla en pantalla y en el servidor). */
export const PASOS_RECOBRO: Record<EstadoRecobro, readonly EstadoRecobro[]> = {
  por_cobrar: ["no_aplica", "cobrado"], cobrado: ["por_cobrar", "recuperado"], recuperado: ["cobrado"], no_aplica: ["por_cobrar"],
};
/** Estados desde los que se puede llegar a `destino`. */
export const origenesDe = (destino: EstadoRecobro) => ESTADOS_RECOBRO.filter(estado => PASOS_RECOBRO[estado].includes(destino));
export const RECOBRO: Record<EstadoRecobro | "sin_contrato", string> = {
  por_cobrar: "Por cobrar", cobrado: "Cobrado al cliente", recuperado: "Recuperado", no_aplica: "No se cobra", sin_contrato: "Sin contrato en la fecha",
};

export type FilaContrato = { placa: string; referencia: string; desde: string; hasta: string | null };
const REFERENCIA = /^[A-Za-z0-9][A-Za-z0-9 ._/-]{0,39}$/;
/** La referencia tal como se guarda: sin espacios de más y sin el «.0» que deja una hoja de cálculo en los números. */
export function referenciaDeCelda(raw: string): string | null {
  const text = raw.trim().replace(/\s+/g, " ").replace(/^(\d+)\.0+$/, "$1");
  return REFERENCIA.test(text) ? text : null;
}

/**
 * Lee una tabla (filas de celdas de texto) y saca placa, referencia del contrato, inicio y fin. Las columnas se
 * reconocen por su título: sin fila de títulos o sin columna de contrato no se carga nada, porque adivinar por
 * posición podría tomar la cédula o el nombre del cliente como número de contrato. Las demás columnas no se leen.
 */
export type ContratosLeidos = {
  filas: FilaContrato[]; columnas: { referencia: string | null; desde: string | null; hasta: string | null }; conTitulos: boolean;
  /** Sin número de contrato o sin fecha de inicio. */
  incompletas: number;
  /** Con la fecha de fin anterior a la de inicio. */
  finAntes: number;
  /** Filas con una placa y un contrato que ya venían antes en el archivo: cuenta la última. */
  repetidas: number;
};
export function contratosDeTabla(tabla: string[][]): ContratosLeidos {
  const titulos = tabla.slice(0, 15).findIndex(row => row.some(cell => TITULO_PLACA.test(limpia(cell))));
  const cabecera = titulos >= 0 ? tabla[titulos].map(limpia) : [];
  const esFecha = /FECHA|INICI|DESDE|APERTURA|DESEMBOLSO|ENTREGA|FIN\b|FINAL|HASTA|TERMIN|VENC|CANCEL/;
  const buscar = (patron: RegExp, excluye: RegExp) => cabecera.findIndex(text => patron.test(text) && !excluye.test(text));
  const cPlaca = cabecera.findIndex(text => /PLACA/.test(text));
  const cRef = buscar(/CONTRATO|OBLIGACION|OPERACION|LEASING|CREDITO|REFERENCIA/, new RegExp(`${esFecha.source}|ESTADO|TIPO|VALOR|SALDO|CANON|PLAZO|NOMBRE|TITULAR|LOCATARIO|CLIENTE|CEDULA|IDENTIFICACION|DOCUMENTO|NIT`));
  const cDesde = buscar(/INICI|DESDE|APERTURA|DESEMBOLSO|ENTREGA/, /SOAT|SEGURO|TECNO|RTM|POLIZA/);
  const cHasta = buscar(/FIN\b|FINAL|HASTA|TERMIN|VENC|CANCEL/, /SOAT|SEGURO|TECNO|RTM|POLIZA/);
  const porClave = new Map<string, FilaContrato>();
  let incompletas = 0, finAntes = 0, repetidas = 0;
  for (const row of tabla.slice(titulos + 1)) {
    const celdas = row.map(cell => limpia(cell).replace(/[\s-]/g, ""));
    const iPlaca = cPlaca >= 0 && PLACA.test(celdas[cPlaca] ?? "") ? cPlaca : celdas.findIndex(cell => PLACA.test(cell));
    if (iPlaca < 0) continue;
    if (titulos < 0 || cRef < 0) { incompletas += 1; continue; }
    const referencia = referenciaDeCelda(row[cRef] ?? "");
    const desde = cDesde >= 0 ? fechaDeCelda(row[cDesde] ?? "") : null;
    const hasta = cHasta >= 0 ? fechaDeCelda(row[cHasta] ?? "") : null;
    if (!referencia || !desde) { incompletas += 1; continue; }
    if (hasta !== null && hasta < desde) { finAntes += 1; continue; }
    const clave = `${celdas[iPlaca]}|${referencia}`;
    if (porClave.has(clave)) repetidas += 1;
    porClave.set(clave, { placa: celdas[iPlaca], referencia, desde, hasta });
  }
  const titulo = (index: number) => (index >= 0 && titulos >= 0 ? tabla[titulos][index].trim() : null);
  return {
    filas: [...porClave.values()], incompletas, finAntes, repetidas,
    columnas: { referencia: titulo(cRef), desde: titulo(cDesde), hasta: titulo(cHasta) }, conTitulos: titulos >= 0,
  };
}

/**
 * Archivo de ejemplo de la carga de contratos: los títulos que la plataforma reconoce y dos filas de muestra. Las
 * placas son ficticias a la vista (AAA000, ZZZ999) para que nadie las confunda con un vehículo de la flota.
 */
export const EJEMPLO_CONTRATOS: string[][] = [
  ["Placa", "No. Contrato", "Fecha inicio", "Fecha terminación"],
  ["AAA000", "EJEMPLO-1", "01/02/2025", "31/01/2028"],
  ["ZZZ999", "EJEMPLO-2", "15/03/2026", ""],
];
/** El ejemplo como CSV separado por punto y coma, que Excel en español abre en columnas. */
export const ejemploContratosCsv = () => `﻿${EJEMPLO_CONTRATOS.map(fila => fila.join(";")).join("\r\n")}\r\n`;
