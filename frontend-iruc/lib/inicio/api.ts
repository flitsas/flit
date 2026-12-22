import { apiFetch } from "../api";
import { consulta } from "../consulta/api";
import type { RegistroHistorial } from "../consulta/tipos";
import { habilitaciones } from "../habilitaciones/repositorio";

/** Habilitación del cliente (HabilitacionVista de core-iruc): cupo del ciclo por servicio. */
interface HabilitacionApi {
  servicio: string;
  servicioNombre: string;
  cupoTotal: number;
  consumido: number;
  tenantId?: string | null;
  cliente?: string | null;
}

/** Fila del reporte del cliente (FilaReporte). El backend limita el alcance a la compañía del token. */
interface ReporteApi {
  filas: FilaMes[];
}

/** Fila del reporte (servicio por compañía). El costo y el margen solo llegan al Super Admin; para el cliente son null. */
export interface FilaMes {
  tenantId: string;
  cliente: string;
  servicio: string;
  consultas: number;
  exitosas: number;
  fallidas: number;
  ingreso: number;
  costo: number | null;
  margen: number | null;
}

/** Totales de un tramo de reporte (para comparar con el mes pasado). */
export interface TotalesTramo {
  consultas: number;
  exitosas: number;
  fallidas: number;
  ingreso: number;
}

/** Opciones de carga: lo que solo se pide cuando la persona lo puede ver. */
export interface OpcionesInicio {
  /** Pide el mismo tramo del mes pasado (solo quien ve dinero). */
  mesAnterior?: boolean;
  /** Pide quién consultó en los últimos 14 días (solo el Super Admin). */
  actividadReciente?: boolean;
  /**
   * Periodo elegido (días YYYY-MM-DD). Sin él se usa el mes en curso, hasta hoy. La comparación (`mesAnterior`) pasa a ser
   * el periodo inmediatamente anterior de la misma duración.
   */
  rango?: { desde: string; hasta: string };
}

export interface HabilitacionInicio {
  id: string;
  nombre: string;
  total: number;
  usado: number;
  /** Compañía dueña del cupo. Solo llega al Super Admin cuando ve todas las compañías. */
  cliente?: string;
  /** Tenant de la compañía dueña del cupo; sirve para mostrar su nombre oficial. */
  companiaId?: string;
}

/** Compañía con IRUC encendido, para el selector del Super Admin. */
export interface CompaniaInicio {
  id: string;
  nombre: string;
}

/** Todo lo que muestra el inicio, ya resuelto. El día se toma en zona de Colombia (UTC-5, sin horario de verano). */
export interface DatosInicio {
  /** Cupo por servicio habilitado, tal como lo da core-iruc. */
  habilitaciones: HabilitacionInicio[];
  /** Consultas del mes (desde el día 1 hasta hoy), la más reciente primero. */
  consultasDelMes: RegistroHistorial[];
  /** Consultas de hoy. */
  consultasHoy: number;
  /** Consultas fallidas de hoy, aunque el periodo elegido no incluya hoy. */
  fallidasHoy?: number;
  /** Consultas fallidas del mes: quedan registradas, no se cobran. */
  fallidasDelMes: number;
  /** Ingreso (lo que la compañía paga) del mes. */
  gastoDelMes: number;
  /** El historial del periodo superó el tope que se trae: `consultasDelMes` trae solo las más recientes (las cifras ya no dependen de él). */
  recortado?: boolean;
  /** Día de hoy en YYYY-MM-DD, zona de Colombia. */
  hoy: string;
  /** Reporte del mes por servicio y compañía (la misma llamada que da el gasto). */
  filasMes?: FilaMes[];
  /** Mismo tramo del mes pasado (día 1 hasta el mismo día del mes); null si no se pidió o no se pudo leer. */
  mesAnterior?: TotalesTramo | null;
  /** Compañías (tenantId) que consultaron en los últimos 14 días; null si no se pidió o no se pudo leer. */
  activasUltimos14?: string[] | null;
}

const ZONA = "America/Bogota";

/** Día YYYY-MM-DD de un instante, en la zona de Colombia. */
export function diaColombia(instante: Date | string): string {
  const d = typeof instante === "string" ? new Date(instante) : instante;
  return d.toLocaleDateString("en-CA", { timeZone: ZONA });
}

async function habilitacionesInicio(companiaId?: string): Promise<HabilitacionInicio[]> {
  const q = companiaId ? `?${new URLSearchParams({ tenantId: companiaId }).toString()}` : "";
  const filas = await apiFetch<HabilitacionApi[]>(`/servicios${q}`);
  return filas.map((h) => ({
    id: h.servicio,
    nombre: h.servicioNombre,
    total: h.cupoTotal,
    usado: h.consumido,
    cliente: h.cliente ?? undefined,
    companiaId: h.tenantId ?? undefined,
  }));
}

/** Filas del reporte de un tramo; el servidor limita el alcance al rol del token. */
async function filasDesde(desde: string, hasta: string | undefined, companiaId?: string): Promise<FilaMes[]> {
  const q = new URLSearchParams({ desde: `${desde}T00:00:00-05:00` });
  if (hasta) q.set("hasta", `${hasta}T23:59:59.999-05:00`);
  if (companiaId) q.set("tenantId", companiaId);
  const reporte = await apiFetch<ReporteApi>(`/reportes?${q.toString()}`);
  // Para quien no ve dinero el servidor manda ingreso null: se lee como 0 y la pantalla no lo muestra.
  return (reporte.filas ?? []).map((f) => ({ ...f, ingreso: f.ingreso ?? 0 }));
}

const p2 = (n: number) => String(n).padStart(2, "0");

/** Día YYYY-MM-DD movido `n` días (negativo = atrás). Aritmética en UTC: no depende de la zona del navegador. */
export function moverDia(dia: string, n: number): string {
  const d = new Date(`${dia}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + n);
  return `${d.getUTCFullYear()}-${p2(d.getUTCMonth() + 1)}-${p2(d.getUTCDate())}`;
}

/** Mismo tramo del mes pasado: del día 1 al mismo día del mes (o el último, si el mes pasado fue más corto). */
export function tramoMesAnterior(hoy: string): { desde: string; hasta: string } {
  const [a, m, d] = hoy.split("-").map(Number);
  const pa = m === 1 ? a - 1 : a;
  const pm = m === 1 ? 12 : m - 1;
  const ultimo = new Date(Date.UTC(pa, pm, 0)).getUTCDate();
  return { desde: `${pa}-${p2(pm)}-01`, hasta: `${pa}-${p2(pm)}-${p2(Math.min(d, ultimo))}` };
}

/** Días (incluidos los dos extremos) entre dos días YYYY-MM-DD. */
export function diasEntre(desde: string, hasta: string): number {
  return Math.round((Date.parse(`${hasta}T00:00:00Z`) - Date.parse(`${desde}T00:00:00Z`)) / 86_400_000) + 1;
}

/** Periodo inmediatamente anterior y de la misma duración (para comparar un rango elegido). */
export function tramoAnteriorDe(desde: string, hasta: string): { desde: string; hasta: string } {
  const n = diasEntre(desde, hasta);
  const finAnterior = moverDia(desde, -1);
  return { desde: moverDia(finAnterior, -(n - 1)), hasta: finAnterior };
}

export function sumarFilas(filas: FilaMes[]): TotalesTramo {
  return filas.reduce(
    (t, f) => ({
      consultas: t.consultas + f.consultas,
      exitosas: t.exitosas + f.exitosas,
      fallidas: t.fallidas + f.fallidas,
      ingreso: t.ingreso + f.ingreso,
    }),
    { consultas: 0, exitosas: 0, fallidas: 0, ingreso: 0 },
  );
}

/**
 * Compañías para el selector del Super Admin: las de Identidad con IRUC encendido, más las que ya tienen
 * habilitaciones aunque Identidad no las liste. Si Identidad trae el nombre de un tenant, ese es el que se muestra.
 */
export async function listarCompanias(): Promise<CompaniaInicio[]> {
  const [deIdentidad, servicios] = await Promise.all([habilitaciones.clientes().catch(() => [] as CompaniaInicio[]), apiFetch<HabilitacionApi[]>("/servicios").catch(() => [] as HabilitacionApi[])]);
  const porId = new Map<string, string>();
  for (const h of servicios) if (h.tenantId && h.cliente) porId.set(h.tenantId, h.cliente);
  for (const c of deIdentidad) porId.set(c.id, c.nombre);
  return [...porId].map(([id, nombre]) => ({ id, nombre })).sort((a, b) => a.nombre.localeCompare(b.nombre, "es"));
}

/**
 * Carga del inicio contra core-iruc: habilitaciones, historial del mes y reporte. Sin `companiaId` trae todas las
 * compañías (solo lo permite el Super Admin); con él, solo esa compañía. Las llamadas extra (mes pasado, actividad
 * reciente) solo se hacen si se piden, y si fallan el inicio carga igual sin ese dato.
 */
export async function cargarInicio(companiaId?: string, opciones: OpcionesInicio = {}): Promise<DatosInicio> {
  const hoy = diaColombia(new Date());
  const { rango } = opciones;
  const primerDia = rango?.desde ?? `${hoy.slice(0, 8)}01`;
  const ultimoDia = rango?.hasta ?? hoy;
  const tramo = rango ? tramoAnteriorDe(rango.desde, rango.hasta) : tramoMesAnterior(hoy);
  // Si el periodo no llega hasta hoy, lo de hoy se pide aparte para que «Consultas hoy» y «Fallos hoy» sigan siendo ciertos.
  const incluyeHoy = ultimoDia >= hoy && primerDia <= hoy;
  // «Hoy» sale del reporte (exacto, sin tope de páginas); solo si falla se calcula con el historial.
  const hoyExacto = filasDesde(hoy, hoy, companiaId)
    .then(sumarFilas)
    .then((t) => ({ consultas: t.consultas, fallidas: t.fallidas }))
    .catch(() =>
      incluyeHoy
        ? null
        : consulta
            .historial({ desde: hoy, hasta: hoy, companiaId })
            .then((r) => ({ consultas: r.length, fallidas: r.filter((x) => x.resultado === "Fallida").length }))
            .catch(() => null),
    );
  const [habilitaciones, historial, filasMes, mesAnterior, activas, deHoy] = await Promise.all([
    habilitacionesInicio(companiaId),
    consulta.historial({ desde: primerDia, hasta: ultimoDia, companiaId }),
    filasDesde(primerDia, rango ? rango.hasta : undefined, companiaId),
    opciones.mesAnterior
      ? filasDesde(tramo.desde, tramo.hasta, companiaId)
          .then(sumarFilas)
          .catch(() => null)
      : Promise.resolve(null),
    opciones.actividadReciente
      ? filasDesde(moverDia(hoy, -13), undefined, companiaId)
          .then((f) => [...new Set(f.filter((x) => x.consultas > 0).map((x) => x.tenantId))])
          .catch(() => null)
      : Promise.resolve(null),
    hoyExacto,
  ]);
  const gastoDelMes = filasMes.reduce((suma, f) => suma + f.ingreso, 0);
  const delHistorial = historial.filter((r) => diaColombia(r.fecha) === hoy);
  const consultasHoy = deHoy?.consultas ?? (incluyeHoy ? delHistorial.length : 0);
  const fallidasHoy = deHoy?.fallidas ?? (incluyeHoy ? delHistorial.filter((r) => r.resultado === "Fallida").length : 0);
  // Las fallidas del periodo salen del reporte (exacto); el historial puede venir recortado.
  const fallidasDelMes = sumarFilas(filasMes).fallidas;
  const consultasDelMes = [...historial].sort((a, b) => (a.fecha < b.fecha ? 1 : -1));
  return {
    habilitaciones,
    consultasDelMes,
    consultasHoy,
    fallidasHoy,
    fallidasDelMes,
    gastoDelMes,
    recortado: historial.recortado ? true : undefined,
    hoy,
    filasMes,
    mesAnterior,
    activasUltimos14: activas,
  };
}
