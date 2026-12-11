// Reportería para el gerente (Epic #14971): tipos del contrato (records de ServicioReportes.Gerente.cs, en camelCase) y
// utilidades puras de las pantallas. Escalas (aclaración del contrato, 11-12): Hallazgo.cifra con unidad «porcentaje» va en
// 0–100 y con signo en la tendencia; ParteCartera.porcentaje y todas las tasas van en 0–1.
import { diaColombia } from "@/lib/format/date";
import { finDeMes, hrefBandeja, type PlacaValor } from "@/lib/reportes";

export type { PlacaValor };

/** A dónde lleva una cifra: la bandeja filtrada (`destino = "bandeja"`) o una pestaña de Reportes (`ruta`). */
export interface EnlaceReporte {
  destino: string;
  ruta: string;
  query: Record<string, string>;
}

export type TipoHallazgo = "cobroCoactivo" | "plazosProximoMes" | "autoridadPrincipal" | "concentracion" | "evitables" | "tendencia";

export interface Hallazgo {
  tipo: TipoHallazgo | string;
  gravedad: "alerta" | "info" | string;
  cifra: number;
  unidad: "cantidad" | "porcentaje" | string;
  titulo: string;
  detalle: string;
  valor: number | null;
  enlace: EnlaceReporte | null;
}

export interface ParteCartera {
  cantidad: number;
  valor: number;
  /** 0–1 sobre los pendientes; null si no hay pendientes. */
  porcentaje: number | null;
  enlace: EnlaceReporte | null;
}

export interface CarteraGerente {
  pendientes: number;
  vehiculos: number;
  camara: ParteCartera;
  evitables: ParteCartera;
  coactivo: ParteCartera;
  promedioPorVehiculo: number | null;
  datosAl: string | null;
}

export interface MesInfraccion {
  periodo: string;
  cantidad: number;
  valor: number;
}

export interface CifraGerente {
  cantidad: number;
  valor: number | null;
}

export interface InfraccionCostosa {
  codigo: string;
  descripcion: string;
  cantidad: number;
  valor: number | null;
}

/** 7 filas (lunes a domingo) × 8 franjas de 3 horas (0, 3, …, 21). */
export interface HoraDia {
  celdas: number[][];
  sinHora: number;
}

export interface OperacionGerente {
  infraccionesCostosas: InfraccionCostosa[];
  /** 0–1: la parte de la deuda que suma el 10 % de los vehículos con más deuda. */
  concentracionValor: number | null;
  sinNotificacion: CifraGerente;
  horaDia: HoraDia;
}

export interface TipologiaAlegada {
  codigo: string;
  nombre: string;
  enviados: number;
  valor: number;
  favorables: number;
  desfavorables: number;
  tasaExito: number | null;
}

export interface TerminoOrganismo {
  clave: string;
  respondidos: number;
  aTiempo: number;
}

export interface DpGerente {
  respondidos: number;
  aTiempo: number;
  porOrganismo: TerminoOrganismo[];
  tipologias: TipologiaAlegada[];
  edad: { promedioDias: number | null; tramos: { tramo: string; cantidad: number }[] };
}

export interface VehiculosGerente {
  placas: PlacaValor[];
  total: number;
  pagina: number;
}

export interface ComparendoFicha {
  id: string;
  numero: string;
  organismo: string | null;
  codigo: string | null;
  fechaImposicion: string | null;
  estadoLegal: string;
  tieneDp: boolean;
  activo: boolean;
  valor: number | null;
}

export interface FichaPlaca {
  placa: string;
  pendientes: { cantidad: number; valor: number };
  resueltos: number;
  conDp: number;
  favorables: number;
  coactivo: { cantidad: number; valor: number };
  organismos: number;
  primera: string | null;
  ultima: string | null;
  comparendos: ComparendoFicha[];
  pagina: number;
  total: number;
}

export interface ConductorReincidente {
  ref: string;
  tipoDocumento: string | null;
  documentoEnmascarado: string;
  nombreCorto: string;
  cantidad: number;
  valor: number;
  codigoFrecuente: string | null;
}

export interface ConductoresGerente {
  sinConductor: number;
  conductores: ConductorReincidente[];
}

/** El alcance de la pantalla que viaja con los enlaces: la empresa del SuperAdmin y, si hay uno, el NIT elegido. */
export interface AlcanceEnlace {
  empresa?: string | null;
  nit?: string | null;
}

/**
 * El enlace de una cifra del gerente. A la bandeja: su query tal cual, más la empresa del SuperAdmin, el NIT elegido si la
 * query no lo trae y `origen=reportes`. A una pestaña: la ruta con su query y la empresa.
 */
export function hrefEnlace(e: EnlaceReporte, alcance: AlcanceEnlace = {}): string {
  if (e.destino === "bandeja") {
    const q = { ...e.query };
    if (alcance.nit && !q.nits) q.nits = alcance.nit;
    return hrefBandeja(q, { empresa: alcance.empresa, origen: "reportes" });
  }
  const q = new URLSearchParams(e.query);
  if (alcance.empresa && !q.has("empresa")) q.set("empresa", alcance.empresa);
  if (alcance.nit && !q.has("nit")) q.set("nit", alcance.nit);
  const s = q.toString();
  return s ? `${e.ruta}?${s}` : e.ruta;
}

/** Texto de la acción de un enlace: lleva a comparendos (la bandeja) o a otra parte de Reportes. */
export function accionEnlace(e: EnlaceReporte): string {
  return e.destino === "bandeja" ? "Ver esos comparendos" : "Ver en Reportes";
}

const decimal = (n: number) => String(Math.round(n * 10) / 10).replace(".", ",");

/** La cifra grande de un hallazgo: «137», «23 %» o, en la tendencia, «+24 %» / «−12 %». */
export function cifraHallazgo(h: Pick<Hallazgo, "cifra" | "unidad" | "tipo">): string {
  if (h.unidad === "porcentaje") {
    const signo = h.tipo === "tendencia" && h.cifra > 0 ? "+" : h.cifra < 0 ? "−" : "";
    return `${signo}${decimal(Math.abs(h.cifra))} %`;
  }
  return h.cifra.toLocaleString("es-CO");
}

/** Porcentaje 0–1 como «71 %» (sin decimales si es entero, uno si no); null → «—». */
export function porcentajeCorto(p: number | null | undefined): string {
  if (p === null || p === undefined) return "—";
  return `${decimal(p * 100)} %`;
}

/** «2026-12» si el periodo es el mes de hoy en Colombia: ese mes todavía no cierra. */
export function esMesEnCurso(periodo: string, hoy: string = diaColombia()): boolean {
  return periodo === hoy.slice(0, 7);
}

/**
 * El último mes cerrado al corte del periodo, sin pasar de hoy: el mismo `MesCerrado` del backend. Con hasta = 30-nov es
 * noviembre; con hasta = 15-nov, octubre; con hoy = 11-dic, noviembre. Devuelve «aaaa-mm».
 */
export function mesCerrado(hoy: string, hasta?: string | null): string {
  const corte = hasta && hasta < hoy ? hasta : hoy;
  const d = new Date(`${corte}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + 1);
  const m = new Date(Date.UTC(d.getUTCFullYear(), d.getUTCMonth() - 1, 1));
  return `${m.getUTCFullYear()}-${String(m.getUTCMonth() + 1).padStart(2, "0")}`;
}

/**
 * La lectura bajo la serie por fecha de infracción: el último mes CERRADO (al corte min(hasta, hoy)) contra el promedio de
 * los tres anteriores, como el hallazgo «tendencia» de la API (REX: comparar el mes en curso, con pocos días, decía «65 %
 * menos»). Solo describe; la alerta (±20 % con al menos 30) la decide la API. null si no hay cuatro meses cerrados.
 */
export function lecturaTendencia(
  meses: MesInfraccion[],
  nombre: (periodo: string) => string,
  hoy: string = diaColombia(),
  hasta?: string | null,
): string | null {
  const cerrado = mesCerrado(hoy, hasta);
  const cerrados = meses.filter((m) => m.periodo <= cerrado);
  if (cerrados.length < 4) return null;
  const ultimo = cerrados[cerrados.length - 1];
  const previos = cerrados.slice(-4, -1);
  const promedio = previos.reduce((s, m) => s + m.cantidad, 0) / 3;
  const n = (x: number) => Math.round(x).toLocaleString("es-CO");
  const base = `${nombre(ultimo.periodo)}: ${n(ultimo.cantidad)} ${ultimo.cantidad === 1 ? "infracción" : "infracciones"}`;
  if (promedio === 0) return `${base}; en los tres meses anteriores no hubo.`;
  const exacto = ((ultimo.cantidad - promedio) / promedio) * 100;
  const como = exacto === 0 ? "igual que" : `${textoCambio(Math.abs(exacto))} ${exacto > 0 ? "más" : "menos"} que`;
  return `${base}, ${como} el promedio de los tres meses anteriores (${n(promedio)}).`;
}

/**
 * «24 %», o con un decimal cuando redondear mentiría: 99,5 no es «100 % menos» ni 0,4 es «igual» (revisión visual). El
 * decimal se trunca hacia abajo para no llegar a 100 (99,96 → «99,9 %»); bajo 0,1, «menos de 0,1 %».
 */
export function textoCambio(abs: number): string {
  const entero = Math.round(abs);
  if ((entero === 100 || entero === 0) && abs !== entero) {
    const uno = Math.floor(abs * 10) / 10;
    return uno === 0 ? "menos de 0,1 %" : `${String(uno).replace(".", ",")} %`;
  }
  return `${entero} %`;
}

/** Un mes de la serie por fecha de infracción en la bandeja: lo impuesto ese mes, pagado o no (la serie cuenta todo). */
export function hrefMesInfraccion(periodo: string, alcance: AlcanceEnlace = {}): string {
  const q: Record<string, string> = { imposicionDesde: `${periodo}-01`, imposicionHasta: finDeMes(periodo), activos: "todos" };
  if (alcance.nit) q.nits = alcance.nit;
  return hrefBandeja(q, { empresa: alcance.empresa, origen: "reportes" });
}
