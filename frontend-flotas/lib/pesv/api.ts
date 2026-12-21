import { API_PREFIX, apiFetch } from "@/lib/api";
import type { EstadoPaso, NivelPesv, OrigenHallazgo, TipoActividad } from "@/lib/flota/pesv";

const P = "/pesv";
const anioQ = (anio?: number) => (anio ? `?anio=${anio}` : "");

export interface PasoPesv {
  n: number; nombre: string; fase: string; niveles: NivelPesv[]; aplica: boolean; estado: EstadoPaso;
  evidencia: string | null; responsable: string | null; revisado: string | null;
}
export interface MetaPesv { id: string; descripcion: string; indicador: number | null; alcanzada: boolean | null }
export interface ActividadPesv { id: string; paso: number | null; tipo: TipoActividad; descripcion: string; responsable: string | null; programada: string; ejecutada: string | null }
export interface HallazgoPesv { id: string; origen: OrigenHallazgo; descripcion: string; accion: string | null; responsable: string | null; vence: string | null; cerrado: string | null }
export interface TableroPesv {
  anio: number; hoy: string; configurado: boolean; misionalidad: 1 | 2; vehiculos: number; vehiculosFlota: number; vehiculosPropios: number | null;
  conductores: number; colaboradores: number; contratistas: number; cargoLider: string | null; nivel: NivelPesv | null;
  pasos: PasoPesv[]; avance: { cumplidos: number; enCurso: number; aplicables: number };
  metas: MetaPesv[]; actividades: ActividadPesv[]; hallazgos: HallazgoPesv[]; atrasadas: number; hallazgosAbiertos: number; hallazgosVencidos: number;
}
export interface ValorIndicador { periodo: string; valor: number | null; detalle: string }
export interface MedicionManual { periodo: string; numerador: number; denominador: number | null; nota: string | null; valor: number | null }
export interface IndicadorPesv {
  n: number; nombre: string; formula: string; frecuencia: string; niveles: NivelPesv[]; fuente: "sistema" | "manual"; unidad: string; aplica: boolean;
  valores: ValorIndicador[]; manuales: MedicionManual[];
}
export interface InfraccionPesv { codigo: string; descripcion: string | null; n: number; conConductor: number; valor: number }

export const cargarTablero = (anio?: number, signal?: AbortSignal) => apiFetch<TableroPesv>(`${P}/tablero${anioQ(anio)}`, { signal });
export const cargarIndicadoresPesv = (anio?: number, signal?: AbortSignal) => apiFetch<{ anio: number; nivel: NivelPesv | null; indicadores: IndicadorPesv[] }>(`${P}/indicadores${anioQ(anio)}`, { signal });
export const cargarInfracciones = (anio?: number, signal?: AbortSignal) => apiFetch<InfraccionPesv[]>(`${P}/infracciones${anioQ(anio)}`, { signal });

export const guardarConfig = (b: { misionalidad: 1 | 2; conductores: number; colaboradores: number; contratistas: number; vehiculos: number | null; cargoLider: string }) =>
  apiFetch<{ ok: boolean }>(`${P}/config`, { method: "PUT", body: b });
export const guardarPaso = (b: { anio: number; paso: number; estado: EstadoPaso; evidencia: string; responsable: string; revisado: string | null }) =>
  apiFetch<{ ok: boolean }>(`${P}/pasos`, { method: "PUT", body: b });
export const crearMeta = (b: { anio: number; descripcion: string; indicador: number | null }) => apiFetch<{ id: string }>(`${P}/metas`, { method: "POST", body: b });
export const marcarMeta = (id: string, alcanzada: boolean | null) => apiFetch<{ ok: boolean }>(`${P}/metas/${id}`, { method: "PUT", body: { alcanzada } });
export const crearActividad = (b: { anio: number; paso: number | null; tipo: TipoActividad; descripcion: string; responsable: string; programada: string }) =>
  apiFetch<{ id: string }>(`${P}/actividades`, { method: "POST", body: b });
export const ejecutarActividad = (id: string, fecha: string | null) => apiFetch<{ ok: boolean }>(`${P}/actividades/${id}/ejecutar`, { method: "PUT", body: { fecha } });
export const guardarMedicion = (b: { anio: number; indicador: number; periodo: string; numerador: number; denominador: number | null; nota: string }) =>
  apiFetch<{ ok: boolean }>(`${P}/mediciones`, { method: "PUT", body: b });
export const crearHallazgo = (b: { anio: number; origen: OrigenHallazgo; descripcion: string; accion: string; responsable: string; vence: string | null }) =>
  apiFetch<{ id: string }>(`${P}/hallazgos`, { method: "POST", body: b });
export const cerrarHallazgo = (id: string, fecha: string | null) => apiFetch<{ ok: boolean }>(`${P}/hallazgos/${id}/cerrar`, { method: "PUT", body: { fecha } });
export const quitarPesv = (que: "meta" | "actividad" | "hallazgo", id: string) => apiFetch<{ ok: boolean }>(`${P}/${que}/${id}`, { method: "DELETE" });
export const enlaceReportePesvPdf = (anio: number) => `${API_PREFIX}${P}/reporte/${anio}/pdf`;
