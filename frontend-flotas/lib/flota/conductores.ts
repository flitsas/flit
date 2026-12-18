/**
 * Conductores y licencias. No se guardan nombres ni documentos de personas: cada conductor se identifica con el código interno que le
 * da la empresa (por ejemplo «C-014»), y la empresa sabe en su propio sistema quién es. Portado de Kyverum (shared/conductores.ts);
 * espejo de Validacion.EsCodigoInterno y ConductoresEndpoints.cs en core-flotas.
 */
import { PLACA } from "./placas";
import { TITULO_PLACA, fechaDeCelda, limpia } from "./vencimientos";

/** Código interno: sin espacios (un nombre los tiene), con al menos un número y sin parecer un documento de identidad. */
export const CODIGO_CONDUCTOR = /^[A-Za-z0-9][A-Za-z0-9._-]{0,19}$/;
export function codigoDeCelda(raw: string): string | null {
  const text = raw.trim().replace(/^(\d+)\.0+$/, "$1").toUpperCase();
  if (!CODIGO_CONDUCTOR.test(text) || !/\d/.test(text)) return null;
  // Cinco o más cifras seguidas (con o sin separadores) pueden ser una cédula: no se guarda.
  if (/\d{5,}/.test(text.replace(/[.\-_]/g, ""))) return null;
  return text;
}
export const CATEGORIAS = ["A1", "A2", "B1", "B2", "B3", "C1", "C2", "C3"] as const;
export function categoriaDeCelda(raw: string): string | null {
  const text = limpia(raw).replace(/\s+/g, "");
  return (CATEGORIAS as readonly string[]).includes(text) ? text : null;
}

export type FilaAsignacion = { placa: string; conductor: string; desde: string; hasta: string | null };
export type FilaLicencia = { conductor: string; categoria: string | null; vence: string | null };

/**
 * Lee una tabla con placa, código del conductor y fechas de la asignación; si trae la licencia (categoría y vencimiento), también.
 * Las columnas se reconocen solo por su título. Una celda de conductor que no es un código interno (un nombre, una cédula) no se
 * carga y se cuenta en `descartadas` para avisarle a quien carga.
 */
export function conductoresDeTabla(tabla: string[][]) {
  const titulos = tabla.slice(0, 15).findIndex((row) => row.some((cell) => TITULO_PLACA.test(limpia(cell)) || /^(CODIGO|CONDUCTOR)/.test(limpia(cell))));
  const cabecera = titulos >= 0 ? tabla[titulos].map(limpia) : [];
  const busca = (patron: RegExp, excluye: RegExp) => cabecera.findIndex((text) => patron.test(text) && !excluye.test(text));
  const cPlaca = cabecera.findIndex((text) => /PLACA/.test(text));
  const cCodigo = busca(/CONDUCTOR|CODIGO|OPERADOR|CHOFER|EMPLEADO|INTERNO/, /NOMBRE|APELLIDO|CEDULA|IDENTIFICACION|DOCUMENTO|NIT|TELEFONO|CELULAR|CORREO|LICENCIA|FECHA|CATEGORIA|PLACA/);
  const cDesde = busca(/INICI|DESDE|ASIGNA|ENTREGA/, /LICENCIA|SOAT|TECNO|RTM/);
  const cHasta = busca(/FIN\b|FINAL|HASTA|TERMIN|DEVOLU|RETIRO/, /LICENCIA|SOAT|TECNO|RTM/);
  const cVence = cabecera.findIndex((text) => /LICENCIA/.test(text) && /VENC|VIGEN|HASTA/.test(text));
  const cCategoria = cabecera.findIndex((text) => /CATEGORIA/.test(text));
  const asignaciones = new Map<string, FilaAsignacion>();
  const licencias = new Map<string, FilaLicencia>();
  let incompletas = 0, descartadas = 0, finAntes = 0;
  for (const row of tabla.slice(titulos + 1)) {
    if (titulos < 0 || cCodigo < 0) break;
    const crudo = (row[cCodigo] ?? "").trim();
    if (!crudo) continue;
    const conductor = codigoDeCelda(crudo);
    if (!conductor) { descartadas += 1; continue; }
    const vence = cVence >= 0 ? fechaDeCelda(row[cVence] ?? "") : null;
    const categoria = cCategoria >= 0 ? categoriaDeCelda(row[cCategoria] ?? "") : null;
    if (vence || categoria) licencias.set(conductor, { conductor, categoria: categoria ?? licencias.get(conductor)?.categoria ?? null, vence: vence ?? licencias.get(conductor)?.vence ?? null });
    const placa = cPlaca >= 0 ? limpia(row[cPlaca] ?? "").replace(/[\s-]/g, "") : "";
    if (!placa && !vence && !categoria) { incompletas += 1; continue; }
    if (!placa) continue;
    const desde = cDesde >= 0 ? fechaDeCelda(row[cDesde] ?? "") : null;
    const hasta = cHasta >= 0 ? fechaDeCelda(row[cHasta] ?? "") : null;
    if (!PLACA.test(placa) || !desde) { incompletas += 1; continue; }
    // Una fecha de fin anterior a la de inicio tiene su propio aviso: la fila está completa pero las fechas no cuadran.
    if (hasta !== null && hasta < desde) { finAntes += 1; continue; }
    asignaciones.set(`${placa}|${conductor}|${desde}`, { placa, conductor, desde, hasta });
  }
  const titulo = (index: number) => (index >= 0 && titulos >= 0 ? tabla[titulos][index].trim() : null);
  return {
    asignaciones: [...asignaciones.values()], licencias: [...licencias.values()], incompletas, descartadas, finAntes, conTitulos: titulos >= 0,
    columnas: {
      conductor: titulo(cCodigo),
      placa: titulo(cPlaca),
      desde: titulo(cDesde),
      hasta: titulo(cHasta),
      licencia: titulo(cVence),
      vence: titulo(cVence),
      categoria: titulo(cCategoria),
    },
  };
}
