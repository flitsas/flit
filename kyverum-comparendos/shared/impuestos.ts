/**
 * Impuesto vehicular. Lee de una tabla (archivo de la empresa) las vigencias del impuesto por placa: año, valor,
 * estado y fecha de vencimiento. Las columnas se reconocen por su título; sin fila de títulos no se carga nada. No se
 * toma ningún dato del propietario. Es el mismo criterio de contratos y vencimientos.
 */
import { PLACA, TITULO_PLACA, fechaDeCelda, limpia } from "./vencimientos";

export const ESTADOS_IMPUESTO = ["al_dia", "en_mora", "en_cobro"] as const;
export type EstadoImpuesto = (typeof ESTADOS_IMPUESTO)[number];
export const ESTADO_IMPUESTO: Record<EstadoImpuesto, string> = { al_dia: "Al día", en_mora: "En mora", en_cobro: "En cobro coactivo" };

export type FilaImpuesto = { placa: string; vigencia: number; valor: number | null; estado: EstadoImpuesto; vence: string | null };

const ANIO_ACTUAL = new Date().getUTCFullYear();
/** Un año de vigencia válido (1990 … año siguiente). Acepta «2024», «2024.0» o un «AAAA-...» del que toma el año. */
export function vigenciaDeCelda(raw: string): number | null {
  const texto = raw.trim().replace(/\.0+$/, "");
  const anio = /^\d{4}$/.test(texto) ? Number(texto) : /^(\d{4})-\d/.test(texto) ? Number(texto.slice(0, 4)) : NaN;
  return Number.isInteger(anio) && anio >= 1990 && anio <= ANIO_ACTUAL + 1 ? anio : null;
}

/**
 * Un valor en pesos: «$ 1.234.567», «1,234,567» o «1234567». Los centavos («1.234.567,50» o «1234567.5») se redondean
 * al peso: un separador seguido de una o dos cifras al final es decimal; de tres, es de miles. `null` si no es un
 * número positivo razonable.
 */
export function valorDeCelda(raw: string): number | null {
  const texto = raw.trim();
  if (!/\d/.test(texto) || /[A-Za-z]/.test(texto.replace(/^\s*\$?\s*/, ""))) return null;
  const centavos = /[.,](\d{1,2})$/.exec(texto);
  const entero = centavos ? texto.slice(0, centavos.index) : texto;
  const pesos = Number(entero.replace(/[$\s.,]/g, "").replace(/^0+(?=\d)/, "") || "0");
  const n = centavos ? Math.round(pesos + Number(`0.${centavos[1]}`)) : pesos;
  return Number.isFinite(n) && n >= 0 && n < 1e10 ? n : null;
}

function estadoDeCelda(raw: string): EstadoImpuesto | null {
  const t = limpia(raw);
  if (/COACTIV|EMBARG|EJECU/.test(t)) return "en_cobro";
  // «No pagado», «sin cancelar» y «por cancelar» son deuda; «cancelado» es pagado (uso colombiano).
  if (/\bNO (PAGAD|CANCELAD)|\bSIN (PAGAR|CANCELAR)|\bPOR (PAGAR|CANCELAR)/.test(t)) return "en_mora";
  if (/AL DIA|PAGAD|CANCELAD|PAZ Y SALVO|SIN DEUDA/.test(t)) return "al_dia";
  if (/MORA|PENDIENTE|DEBE|ADEUDA|VENCID/.test(t)) return "en_mora";
  return null;
}

export function impuestosDeTabla(tabla: string[][]) {
  const titulos = tabla.slice(0, 15).findIndex(row => row.some(cell => TITULO_PLACA.test(limpia(cell))));
  const cabecera = titulos >= 0 ? tabla[titulos].map(limpia) : [];
  const buscar = (patron: RegExp, excluye?: RegExp) => cabecera.findIndex(text => patron.test(text) && (!excluye || !excluye.test(text)));
  const cPlaca = cabecera.findIndex(text => /PLACA/.test(text));
  const cVigencia = buscar(/VIGENCIA|ANIO|AÑO|PERIODO|GRAVABLE/, /PLACA|VALOR|PAGO/);
  const cValor = buscar(/VALOR|TOTAL|IMPUESTO|DEUDA|SALDO|LIQUIDA/, /FECHA|PLACA|PAGAD|VIGENCIA/);
  const cEstado = buscar(/ESTADO|SITUACION|CONDICION/, /VEHICULO|CUENTA/);
  const cVence = buscar(/VENC|LIMITE|PLAZO|PAGAR HASTA/, /SOAT|TECNO|RTM|LICENCIA/);
  const porClave = new Map<string, FilaImpuesto>();
  let incompletas = 0;
  for (const row of tabla.slice(titulos + 1)) {
    if (titulos < 0 || cVigencia < 0) break;
    const placa = cPlaca >= 0 ? limpia(row[cPlaca] ?? "").replace(/[\s-]/g, "") : "";
    const vigencia = vigenciaDeCelda(row[cVigencia] ?? "");
    if (!placa && vigencia === null) continue;
    if (!PLACA.test(placa) || vigencia === null) { incompletas += 1; continue; }
    const valor = cValor >= 0 ? valorDeCelda(row[cValor] ?? "") : null;
    const estado = (cEstado >= 0 ? estadoDeCelda(row[cEstado] ?? "") : null) ?? (valor === 0 ? "al_dia" : "en_mora");
    const vence = cVence >= 0 ? fechaDeCelda(row[cVence] ?? "") : null;
    porClave.set(`${placa}|${vigencia}`, { placa, vigencia, valor, estado, vence });
  }
  const titulo = (index: number) => (index >= 0 && titulos >= 0 ? tabla[titulos][index].trim() : null);
  return {
    filas: [...porClave.values()], incompletas, conTitulos: titulos >= 0,
    columnas: { vigencia: titulo(cVigencia), valor: titulo(cValor), estado: titulo(cEstado), vence: titulo(cVence) },
  };
}

/** Una vigencia tal como la entrega un portal: estado y saldo, y si se pagó, cuándo, cuánto, con qué formulario y avalúo. */
export type VigenciaPortal = {
  vigencia: number;
  valor: number | null;
  estado: EstadoImpuesto;
  vence: string | null;
  fechaPago?: string | null;
  valorPagado?: number | null;
  avaluo?: number | null;
  formulario?: string | null;
  proceso?: string | null;
};
