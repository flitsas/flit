import { apiFetch } from "@/lib/api";
import type { FilaVencimiento } from "./vencimientos";
import type { PilarComparendos, PilarImpuesto, RespuestaExposicion } from "./pilares";

export type ClaveVencimiento = "vencido" | "por_vencer" | "vigente" | "sin_dato";
export type FiltroDocumentos = "" | "vencidos" | "por_vencer" | "sin_dato";

export interface ResumenFlota {
  vehiculos: number;
  vencidos: number;
  porVencer: number;
  sinDato: number;
  conSoat: number;
  conRtm: number;
  ultimaCarga: string | null;
  avisoDias: number;
}

export interface EstadoDocumento {
  clave: ClaveVencimiento;
  dias: number | null;
}

export interface VehiculoFlota {
  id: string;
  placa: string;
  origen: string;
  soatVence: string | null;
  rtmVence: string | null;
  soat: EstadoDocumento;
  rtm: EstadoDocumento;
  documentosAt: string | null;
  documentosOrigen: string | null;
  /** Solo con los pilares encendidos en el servidor; sin ellos la fila es la de siempre. */
  comparendos?: PilarComparendos | null;
  impuesto?: PilarImpuesto | null;
}

export interface ListadoFlota {
  total: number;
  hoy: string;
  avisoDias: number;
  /** El servidor tiene encendidos los pilares de comparendos e impuesto. */
  pilares?: boolean;
  filas: VehiculoFlota[];
}

export interface ResultadoAlta {
  recibidas: number;
  nuevas: number;
  descartes: string[];
  repetidas: number;
}

export interface ResultadoCarga {
  recibidas: number;
  actualizados: number;
  agregados: number;
  fuera: number;
}

export const cargarResumen = () => apiFetch<ResumenFlota>("/flota/resumen");

/** Cifras de comparendos e impuesto de toda la flota; llega aparte para no demorar la tabla. */
export const cargarExposicion = (signal?: AbortSignal) => apiFetch<RespuestaExposicion>("/flota/exposicion", { signal });

export function listarVehiculos(p: { q?: string; doc?: FiltroDocumentos; pagina?: number; tamano?: number }, signal?: AbortSignal) {
  const qs = new URLSearchParams();
  if (p.q) qs.set("q", p.q);
  if (p.doc) qs.set("doc", p.doc);
  qs.set("pagina", String(p.pagina ?? 1));
  qs.set("tamano", String(p.tamano ?? 50));
  return apiFetch<ListadoFlota>(`/flota/vehiculos?${qs}`, { signal });
}

export const agregarPlacas = (placas: string[]) => apiFetch<ResultadoAlta>("/flota/vehiculos", { method: "POST", body: { placas: placas.join(" ") } });

export const quitarVehiculo = (id: string) => apiFetch<{ ok: boolean; placa: string }>(`/flota/vehiculos/${id}`, { method: "DELETE" });

export const editarVencimientos = (id: string, soat: string | null, rtm: string | null) =>
  apiFetch<{ ok: boolean }>(`/flota/vehiculos/${id}/vencimientos`, { method: "PUT", body: { soat, rtm } });

export const cargarVencimientos = (filas: FilaVencimiento[], agregar: boolean) =>
  apiFetch<ResultadoCarga>("/flota/vencimientos", { method: "POST", body: { filas, agregar } });

/** Hasta 2.000 filas por solicitud: se parte y se suman los resultados. */
export async function cargarVencimientosEnLotes(filas: FilaVencimiento[], agregar: boolean, lote = 2000): Promise<ResultadoCarga> {
  const total: ResultadoCarga = { recibidas: 0, actualizados: 0, agregados: 0, fuera: 0 };
  for (let i = 0; i < filas.length; i += lote) {
    const r = await cargarVencimientos(filas.slice(i, i + lote), agregar);
    total.recibidas += r.recibidas;
    total.actualizados += r.actualizados;
    total.agregados += r.agregados;
    total.fuera += r.fuera;
  }
  return total;
}

export interface ResultadoVerificacion { ok: number; sinDatos: number; errores: number; actualizados: number; fueraDeFlota: number }
/** Verifica en el RUNT (por core-consultas) el SOAT y la revisión de hasta 100 placas. */
export const verificarDocumentos = (placas: string[]) => apiFetch<ResultadoVerificacion>("/flota/verificar", { method: "POST", body: { placas } });
