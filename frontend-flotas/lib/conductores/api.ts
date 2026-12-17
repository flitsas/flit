import { apiFetch } from "@/lib/api";
import type { FilaAsignacion, FilaLicencia } from "@/lib/flota/conductores";

const C = "/conductores";
const qs = (p: Record<string, string | number | undefined>) => {
  const u = new URLSearchParams();
  for (const [k, v] of Object.entries(p)) if (v !== undefined && v !== "") u.set(k, String(v));
  return u.toString();
};

export interface ResumenConductores {
  conductores: number; vencidas: number; porVencer: number; sinLicencia: number; asignados: number;
  atribuidos: number; atribuidosPendientes: number; sinConductor: number; avisoDias: number;
}
export type EstadoLicencia = "sin_dato" | "vencida" | "por_vencer" | "vigente";
export interface ConductorFila {
  codigo: string; categoria: string | null; vence: string | null; estado: EstadoLicencia; placas: string[];
  total: number; pendientes: number; valor: number; ultimo: string | null; masFrecuente: string | null;
}
export interface ListaConductores { total: number; porPagina: number; filas: ConductorFila[] }
export interface ComparendoConductor { numero: string; placa: string; fecha: string; codigo: string | null; descripcion: string | null; situacion: string; valor: number; pendiente: boolean }
export interface ResultadoCargaConductores { conductoresNuevos: number; licencias: number; asignaciones: number }

export const cargarResumenConductores = () => apiFetch<ResumenConductores>(`${C}/resumen`);
export const listarConductores = (p: { q?: string; ver?: string; pagina?: number }, signal?: AbortSignal) => apiFetch<ListaConductores>(`${C}/?${qs(p)}`, { signal });
export const comparendosDe = (codigo: string) => apiFetch<ComparendoConductor[]>(`${C}/${encodeURIComponent(codigo)}/comparendos`);
export const retirarConductor = (codigo: string) => apiFetch<{ ok: boolean }>(`${C}/${encodeURIComponent(codigo)}`, { method: "DELETE" });

export async function cargarConductores(asignaciones: FilaAsignacion[], licencias: FilaLicencia[]): Promise<ResultadoCargaConductores> {
  const total: ResultadoCargaConductores = { conductoresNuevos: 0, licencias: 0, asignaciones: 0 };
  const tandas = Math.max(Math.ceil(asignaciones.length / 2000), Math.ceil(licencias.length / 2000), 1);
  for (let i = 0; i < tandas; i++) {
    const r = await apiFetch<ResultadoCargaConductores>(`${C}/carga`, {
      method: "POST", body: { asignaciones: asignaciones.slice(i * 2000, (i + 1) * 2000), licencias: licencias.slice(i * 2000, (i + 1) * 2000) },
    });
    total.conductoresNuevos += r.conductoresNuevos; total.licencias += r.licencias; total.asignaciones += r.asignaciones;
  }
  return total;
}
