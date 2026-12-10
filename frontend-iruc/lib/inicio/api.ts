import { apiFetch } from "../api";
import { consulta } from "../consulta/api";
import type { RegistroHistorial } from "../consulta/tipos";

/** Habilitación del cliente (HabilitacionVista de core-iruc): cupo del ciclo por servicio. */
interface HabilitacionApi {
  servicio: string;
  servicioNombre: string;
  cupoTotal: number;
  consumido: number;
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

async function habilitacionesInicio(): Promise<HabilitacionInicio[]> {
  const filas = await apiFetch<HabilitacionApi[]>("/servicios");
  return filas.map((h) => ({ id: h.servicio, nombre: h.servicioNombre, total: h.cupoTotal, usado: h.consumido }));
}

async function gastoDesde(desde: string): Promise<number> {
  const q = new URLSearchParams({ desde: `${desde}T00:00:00-05:00` });
  const reporte = await apiFetch<ReporteApi>(`/reportes?${q.toString()}`);
  return reporte.filas.reduce((suma, f) => suma + f.ingreso, 0);
}

/** Carga del inicio contra core-iruc: habilitaciones, historial del mes y reporte del cliente. */
export async function cargarInicio(): Promise<DatosInicio> {
  const hoy = diaColombia(new Date());
  const primerDia = `${hoy.slice(0, 8)}01`;
  const [habilitaciones, historial, gastoDelMes] = await Promise.all([
    habilitacionesInicio(),
    consulta.historial({ desde: primerDia, hasta: hoy }),
    gastoDesde(primerDia),
  ]);
  const consultasHoy = historial.filter((r) => diaColombia(r.fecha) === hoy).length;
  const fallidasDelMes = historial.filter((r) => r.resultado === "Fallida").length;
  const consultasDelMes = [...historial].sort((a, b) => (a.fecha < b.fecha ? 1 : -1));
  return { habilitaciones, consultasDelMes, consultasHoy, fallidasDelMes, gastoDelMes, hoy };
}
