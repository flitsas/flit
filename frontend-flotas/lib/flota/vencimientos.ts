import { PLACA } from "./placas";

/** Vencimientos de los documentos de un vehículo: cuántos días faltan y en qué estado queda cada uno. Portado de Kyverum (shared/vencimientos.ts); espejo de Vencimientos.cs en core-flotas. */
export const AVISO_DIAS = 30;
export type EstadoVencimiento = { clave: "vencido" | "por_vencer" | "vigente" | "sin_dato" | "no_aplica_aun"; dias: number | null };

export function estadoVencimiento(vence: string | null, hoy: string): EstadoVencimiento {
  if (!vence) return { clave: "sin_dato", dias: null };
  const dias = Math.round((Date.parse(`${vence}T00:00:00Z`) - Date.parse(`${hoy}T00:00:00Z`)) / 86_400_000);
  return { clave: dias < 0 ? "vencido" : dias <= AVISO_DIAS ? "por_vencer" : "vigente", dias };
}

/** Texto corto del estado: «Venció hace 3 días», «Vence hoy», «Vence en 12 días», «No aplica aún». */
export function textoVencimiento(estado: EstadoVencimiento): string {
  if (estado.clave === "no_aplica_aun") {
    return estado.dias && estado.dias > 0 ? `No aplica aún (${estado.dias.toLocaleString("es-CO")} d)` : "No aplica aún";
  }
  if (estado.dias === null) return "Sin dato";
  if (estado.dias < 0) return estado.dias === -1 ? "Venció ayer" : `Venció hace ${Math.abs(estado.dias).toLocaleString("es-CO")} días`;
  if (estado.dias === 0) return "Vence hoy";
  return estado.dias === 1 ? "Vence mañana" : `Vence en ${estado.dias.toLocaleString("es-CO")} días`;
}

/** Texto sin tildes, en mayúsculas y recortado, para reconocer títulos de columna. */
export const limpia = (text: string) => text.normalize("NFD").replace(/[̀-ͯ]/g, "").toUpperCase().trim();
/** Una celda de títulos que nombra la placa: «Placa», «N° placa», «Placa del vehículo». */
export const TITULO_PLACA = /^(NUMERO DE |NRO\.? |N° |NO\.? )?PLACAS?( |$)/;
const MESES = ["ENE", "FEB", "MAR", "ABR", "MAY", "JUN", "JUL", "AGO", "SEP", "OCT", "NOV", "DIC"];
/** Una fecha escrita por una persona o exportada de una hoja de cálculo, a AAAA-MM-DD; null si no es una fecha. */
export function fechaDeCelda(raw: string): string | null {
  const text = raw.trim();
  if (!text) return null;
  let y = 0, m = 0, d = 0;
  const iso = /^(\d{4})[-/.](\d{1,2})[-/.](\d{1,2})(?:[T ].*)?$/.exec(text);
  const latina = /^(\d{1,2})[-/.](\d{1,2})[-/.](\d{4}|\d{2})(?:[T ].*)?$/.exec(text);
  const conMes = /^(\d{1,2})[-/. ]+(?:DE )?([A-Z]{3})[A-Z]*\.?[-/. ]+(?:DE )?(\d{4}|\d{2})$/.exec(limpia(text));
  // Un año de dos cifras es del siglo XX desde el 70: «01/01/99» es 1999, no 2099.
  const siglo = (anio: number) => (anio < 100 ? anio + (anio >= 70 ? 1900 : 2000) : anio);
  if (iso) { y = Number(iso[1]); m = Number(iso[2]); d = Number(iso[3]); }
  else if (latina) {
    d = Number(latina[1]); m = Number(latina[2]); y = siglo(Number(latina[3]));
    // «12/31/2026» solo puede ser mes/día: se acepta cuando no hay duda.
    if (m > 12 && d <= 12) [d, m] = [m, d];
  } else if (conMes && MESES.includes(conMes[2])) { d = Number(conMes[1]); m = MESES.indexOf(conMes[2]) + 1; y = siglo(Number(conMes[3])); }
  else if (/^\d{5}(?:\.\d+)?$/.test(text)) {
    // Número de serie de una hoja de cálculo: días desde el 30 de diciembre de 1899.
    const serie = Math.floor(Number(text));
    if (serie < 36_000 || serie > 73_000) return null;
    return new Date(Date.UTC(1899, 11, 30) + serie * 86_400_000).toISOString().slice(0, 10);
  } else return null;
  if (y < 2000 || y > 2100 || m < 1 || m > 12 || d < 1 || d > 31) return null;
  const fecha = new Date(Date.UTC(y, m - 1, d));
  return fecha.getUTCMonth() === m - 1 && fecha.getUTCDate() === d ? fecha.toISOString().slice(0, 10) : null;
}

export type FilaVencimiento = { placa: string; soat: string | null; rtm: string | null };

/**
 * Lee una tabla (filas de celdas de texto) y saca placa, vencimiento del seguro obligatorio y de la revisión
 * técnico-mecánica. Si hay fila de títulos, las columnas se reconocen por su nombre; si no, se toma la primera
 * fecha de cada fila como seguro y la segunda como revisión.
 */
export type VencimientosLeidos = {
  filas: FilaVencimiento[]; columnas: { soat: string | null; rtm: string | null }; sinFecha: number;
  /** Celdas de fecha con algo escrito que no es una fecha real (31/02/2027, «pendiente»): se descartan y se avisa. */
  fechasInvalidas: number;
  /** Placas que vienen en más de una fila: cuenta la última fecha de cada documento. */
  repetidas: number;
};
export function vencimientosDeTabla(tabla: string[][]): VencimientosLeidos {
  const titulos = tabla.slice(0, 15).findIndex(row => row.some(cell => TITULO_PLACA.test(limpia(cell))));
  const cabecera = titulos >= 0 ? tabla[titulos].map(limpia) : [];
  const columna = (patron: RegExp) => {
    const candidatas = cabecera.map((text, index) => ({ text, index })).filter(item => patron.test(item.text) && !/INICI|EXPEDI|DESDE|NUMERO|POLIZA|ASEGURADORA|CDA|CERTIFICADO N/.test(item.text));
    return (candidatas.find(item => /VENC|HASTA|FIN|VIGEN/.test(item.text)) ?? candidatas.at(-1))?.index ?? -1;
  };
  const cSoat = columna(/SOAT|SEGURO OBLIG/), cRtm = columna(/TECNO|\bRTM\b|R\.T\.M|REVISION|MECANIC/);
  const cPlaca = cabecera.findIndex(text => /PLACA/.test(text));
  const porPlaca = new Map<string, FilaVencimiento>();
  let sinFecha = 0, fechasInvalidas = 0;
  const repetidas = new Set<string>();
  for (const row of tabla.slice(titulos + 1)) {
    const celdas = row.map(cell => limpia(cell).replace(/[\s-]/g, ""));
    const placa = cPlaca >= 0 && PLACA.test(celdas[cPlaca] ?? "") ? celdas[cPlaca] : celdas.find(cell => PLACA.test(cell));
    if (!placa) continue;
    let soat: string | null = null, rtm: string | null = null;
    if (cSoat >= 0 || cRtm >= 0) {
      soat = cSoat >= 0 ? fechaDeCelda(row[cSoat] ?? "") : null;
      rtm = cRtm >= 0 ? fechaDeCelda(row[cRtm] ?? "") : null;
      if (cSoat >= 0 && !soat && (row[cSoat] ?? "").trim()) fechasInvalidas += 1;
      if (cRtm >= 0 && !rtm && (row[cRtm] ?? "").trim()) fechasInvalidas += 1;
    } else {
      const fechas = row.map(fechaDeCelda).filter((value): value is string => value !== null);
      soat = fechas[0] ?? null; rtm = fechas[1] ?? null;
    }
    if (!soat && !rtm) { sinFecha += 1; continue; }
    const previa = porPlaca.get(placa);
    if (previa) repetidas.add(placa);
    porPlaca.set(placa, { placa, soat: soat ?? previa?.soat ?? null, rtm: rtm ?? previa?.rtm ?? null });
  }
  return {
    filas: [...porPlaca.values()], sinFecha, fechasInvalidas, repetidas: repetidas.size,
    columnas: { soat: cSoat >= 0 ? tabla[titulos][cSoat].trim() : titulos >= 0 ? null : "primera fecha de cada fila", rtm: cRtm >= 0 ? tabla[titulos][cRtm].trim() : titulos >= 0 ? null : "segunda fecha de cada fila" },
  };
}
