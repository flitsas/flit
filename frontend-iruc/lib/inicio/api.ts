import { apiFetch } from "../api";
import { consulta } from "../consulta/api";
import type { RegistroHistorial } from "../consulta/tipos";
import { habilitaciones } from "../habilitaciones/repositorio";

/** Habilitación del cliente (HabilitacionVista de core-iruc): cupo del ciclo por servicio. */
interface HabilitacionApi {
  id?: string;
  tieneEcontrato?: boolean;
  econtratoNombre?: string | null;
  servicio: string;
  servicioNombre: string;
  cupoTotal: number;
  consumido: number;
  tenantId?: string | null;
  cliente?: string | null;
}

/** Fila del reporte del cliente (FilaReporte). El backend limita el alcance a la compañía del token. */
interface ReporteApi {
  filas: { ingreso: number }[];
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
  /** Solo cuando la habilitación tiene econtrato: lo necesario para descargarlo (HU #15182). */
  econtrato?: { habilitacionId: string; nombre: string };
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
  /** Consultas fallidas del mes: quedan registradas, no se cobran. */
  fallidasDelMes: number;
  /** Ingreso (lo que la compañía paga) del mes. */
  gastoDelMes: number;
  /** Día de hoy en YYYY-MM-DD, zona de Colombia. */
  hoy: string;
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
    ...(h.tieneEcontrato && h.id ? { econtrato: { habilitacionId: h.id, nombre: h.econtratoNombre ?? "econtrato.pdf" } } : {}),
  }));
}

async function gastoDesde(desde: string, companiaId?: string): Promise<number> {
  const q = new URLSearchParams({ desde: `${desde}T00:00:00-05:00` });
  if (companiaId) q.set("tenantId", companiaId);
  const reporte = await apiFetch<ReporteApi>(`/reportes?${q.toString()}`);
  return reporte.filas.reduce((suma, f) => suma + f.ingreso, 0);
}

/**
 * Compañías para el selector del Super Admin: las de Identidad con IRUC encendido, más las que ya tienen
 * habilitaciones aunque Identidad no las liste. Si Identidad trae el nombre de un tenant, ese es el que se muestra.
 */
export async function listarCompanias(): Promise<CompaniaInicio[]> {
  const [deIdentidad, servicios] = await Promise.all([
    habilitaciones.clientes().catch(() => [] as CompaniaInicio[]),
    apiFetch<HabilitacionApi[]>("/servicios").catch(() => [] as HabilitacionApi[]),
  ]);
  const porId = new Map<string, string>();
  for (const h of servicios) if (h.tenantId && h.cliente) porId.set(h.tenantId, h.cliente);
  for (const c of deIdentidad) porId.set(c.id, c.nombre);
  return [...porId].map(([id, nombre]) => ({ id, nombre })).sort((a, b) => a.nombre.localeCompare(b.nombre, "es"));
}

/**
 * Carga del inicio contra core-iruc: habilitaciones, historial del mes y reporte. Sin `companiaId` trae todas las
 * compañías (solo lo permite el Super Admin); con él, solo esa compañía.
 */
export async function cargarInicio(companiaId?: string): Promise<DatosInicio> {
  const hoy = diaColombia(new Date());
  const primerDia = `${hoy.slice(0, 8)}01`;
  const [habilitaciones, historial, gastoDelMes] = await Promise.all([
    habilitacionesInicio(companiaId),
    consulta.historial({ desde: primerDia, hasta: hoy, companiaId }),
    gastoDesde(primerDia, companiaId),
  ]);
  const consultasHoy = historial.filter((r) => diaColombia(r.fecha) === hoy).length;
  const fallidasDelMes = historial.filter((r) => r.resultado === "Fallida").length;
  const consultasDelMes = [...historial].sort((a, b) => (a.fecha < b.fecha ? 1 : -1));
  return { habilitaciones, consultasDelMes, consultasHoy, fallidasDelMes, gastoDelMes, hoy };
}
