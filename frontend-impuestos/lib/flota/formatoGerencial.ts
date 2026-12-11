import { MONTO_SIN_DATO } from "@/lib/estadisticas/formato";

// Formato del reporte gerencial (HU #14960, D-14): montos en millones con 1 decimal en tarjetas y gráficos («$93,8 M»;
// las tablas muestran el monto completo con formatoMonto) y porcentajes con 1 decimal («93,8 %»). Un null es «Sin dato».

const UN_DECIMAL = new Intl.NumberFormat("es-CO", { minimumFractionDigits: 1, maximumFractionDigits: 1 });
const ENTERO = new Intl.NumberFormat("es-CO", { maximumFractionDigits: 0 });

const valido = (v: number | null | undefined): v is number => typeof v === "number" && Number.isFinite(v);

/** «$93,8 M» a partir de pesos. */
export function formatoMillones(pesos: number | null | undefined): string {
  return valido(pesos) ? `$${UN_DECIMAL.format(pesos / 1_000_000)} M` : MONTO_SIN_DATO;
}

/** «93,8 %» a partir de un valor en escala 0-100. */
export function formatoPorcentaje(valor: number | null | undefined): string {
  return valido(valor) ? `${UN_DECIMAL.format(valor)} %` : MONTO_SIN_DATO;
}

/** «+10,0 %» / «-4,0 %»: variación con signo. */
export function formatoVariacion(valor: number | null | undefined): string {
  return valido(valor) ? `${valor > 0 ? "+" : ""}${UN_DECIMAL.format(valor)} %` : MONTO_SIN_DATO;
}

/** Entero es-CO («1.200»); null es «Sin dato». */
export function formatoCantidad(valor: number | null | undefined): string {
  return valido(valor) ? ENTERO.format(valor) : MONTO_SIN_DATO;
}

const MESES = ["Ene", "Feb", "Mar", "Abr", "May", "Jun", "Jul", "Ago", "Sep", "Oct", "Nov", "Dic"];

/** «2026-02» → «Feb 2026». */
export function rotuloMes(mes: string): string {
  const m = /^(\d{4})-(\d{2})$/.exec(mes);
  return m ? `${MESES[Number(m[2]) - 1] ?? m[2]} ${m[1]}` : mes;
}

/** «1 vehículo» / «12 vehículos». */
export const vehiculos = (n: number | null | undefined) => (valido(n) ? `${ENTERO.format(n)} ${n === 1 ? "vehículo" : "vehículos"}` : MONTO_SIN_DATO);
