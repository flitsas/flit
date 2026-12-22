import { apiFetch } from "@/lib/api";
import type { EstadoActivo, Nivel, OrigenSiniestro, Reclamo, TipoMantenimiento, TipoSiniestro } from "./catalogos";
import type { FilaActivo, FilaMantenimiento, FilaSiniestro } from "./lectura";
import type { EstadoDocumento } from "@/lib/flota/api";
import type { PilarComparendos, PilarImpuesto } from "@/lib/flota/pilares";

const A = "/activos";

export interface Motivo { clave: string; nivel: "alto" | "medio"; texto: string }
export interface MotivoRanking { clave: string; texto: string; nivel: string; vehiculos: number }
export interface Costo12m { total: number; siniestrosNeto: number; mantenimiento: number; comparendos?: number; impuesto?: number }
export interface ResumenActivos {
  total: number; propios?: number; administrados?: number; alto: number; medio: number; bajo: number;
  porEstado: Record<EstadoActivo, number>; porMotivo: Record<string, number>;
  motivos?: MotivoRanking[];
  costo12m?: Costo12m;
}
export interface ActivoFila { id: string; placa: string; marca: string | null; linea: string | null; estado: EstadoActivo; esActivoPropio?: boolean; nivel: Nivel; motivos: Motivo[]; costo12m?: number }
export interface ListadoActivos { total: number; filas: ActivoFila[] }

export interface ConciliacionFila {
  id: string; placa: string; marca: string | null; linea: string | null;
  estado: EstadoActivo; nota: string | null; desde: string | null; otroPropietario: boolean;
}
export interface ListadoConciliacion {
  conteos: { porConciliar: number; porAclarar: number; fuera: number };
  filas: ConciliacionFila[];
}

export interface SiniestroFila {
  id: string; placa: string; ocurrido: string; municipio: string | null; tipo: TipoSiniestro; heridos: number; fallecidos: number;
  laboral: boolean | null; conductor: string | null; directo: number | null; indirecto: number | null; indemnizado: number | null;
  reclamo: Reclamo; origen: OrigenSiniestro; nota: string | null;
}
export interface MantenimientoFila {
  id: string; placa: string; fecha: string; kilometraje: number | null; tipo: TipoMantenimiento; descripcion: string | null; taller: string | null; costo: number | null; origen: string;
}
export interface Lectura { leido: string; kilometraje: number; origen: string }

export interface Ficha {
  id: string; placa: string; marca: string | null; linea: string | null; vin: string | null; entregado: string | null; valor: number | null;
  estado: { clave: EstadoActivo; nota: string | null; desde: string | null; en: string | null };
  otroPropietario: boolean; soatVence: string | null; rtmVence: string | null; rtmAplicaDesde?: string | null; soat: EstadoDocumento; rtm: EstadoDocumento;
  riesgo: { nivel: Nivel; motivos: Motivo[] }; kilometraje: number | null; kmMes?: number | null;
  costo12m?: Costo12m;
  comparendos?: PilarComparendos | null;
  impuesto?: PilarImpuesto | null;
  siniestros: SiniestroFila[]; mantenimientos: MantenimientoFila[]; lecturas: Lectura[];
}
export interface ListaSiniestros {
  total: number; porPagina: number;
  ultimoAnio: { siniestros: number; graves: number; heridos: number; fallecidos: number; costo: number; indemnizado: number; enTramite: number; vehiculos: number };
  filas: SiniestroFila[];
}
export interface ListaMantenimientos {
  total: number; porPagina: number;
  ultimoAnio: { preventivos: number; correctivos: number; costo: number; vehiculos: number; flota: number };
  filas: MantenimientoFila[];
}
export interface ResultadoCargaActivos { recibidas: number; actualizados: number; fueraDeFlota: number; kmDescartados: number }
export interface ResultadoCargaHoja { nuevos: number; yaEstaban: number; fueraDeFlota: number }

const qs = (p: Record<string, string | number | undefined>) => {
  const u = new URLSearchParams();
  for (const [k, v] of Object.entries(p)) if (v !== undefined && v !== "") u.set(k, String(v));
  return u.toString();
};

export const cargarResumenActivos = (grupo?: string, signal?: AbortSignal) => apiFetch<ResumenActivos>(`${A}/resumen${grupo ? `?grupo=${encodeURIComponent(grupo)}` : ""}`, { signal });
export const listarActivos = (p: { q?: string; nivel?: string; estado?: string; motivo?: string; grupo?: string; pagina?: number; tamano?: number }, signal?: AbortSignal) =>
  apiFetch<ListadoActivos>(`${A}/vehiculos?${qs(p)}`, { signal });
export const cargarFicha = (placa: string, signal?: AbortSignal) => apiFetch<Ficha>(`${A}/vehiculos/${encodeURIComponent(placa)}`, { signal });
export const guardarDatos = (placa: string, d: { marca: string; linea: string; vin: string; entregado: string | null; valor: number | null }) =>
  apiFetch<{ ok: boolean }>(`${A}/vehiculos/${placa}`, { method: "PUT", body: d });
export const cambiarEstado = (placa: string, d: { estado: EstadoActivo; nota: string; desde: string | null }) =>
  apiFetch<{ ok: boolean }>(`${A}/vehiculos/${placa}/estado`, { method: "PUT", body: d });
export const listarConciliacion = (p: { filtro?: string; q?: string }, signal?: AbortSignal) =>
  apiFetch<ListadoConciliacion>(`${A}/conciliacion?${qs(p)}`, { signal });
export const conciliarLote = (d: { placas: string[]; estado: EstadoActivo; nota: string; desde: string | null }) =>
  apiFetch<{ ok: boolean; actualizados: number; estado: EstadoActivo }>(`${A}/conciliacion`, { method: "PUT", body: d });

/** Hasta 2.000 filas por solicitud: se parte y se suman los resultados. */
async function enLotes<F, R extends object>(filas: F[], enviar: (lote: F[]) => Promise<R>, lote = 2000): Promise<R> {
  const total: Record<string, number> = {};
  for (let i = 0; i < filas.length; i += lote) {
    const r = (await enviar(filas.slice(i, i + lote))) as Record<string, number>;
    for (const [k, v] of Object.entries(r)) total[k] = (total[k] ?? 0) + v;
  }
  return total as R;
}
export const cargarDatosActivos = (filas: FilaActivo[]) =>
  enLotes(filas, (f) => apiFetch<ResultadoCargaActivos>(`${A}/datos`, { method: "POST", body: { filas: f } }));
export const cargarSiniestros = (filas: FilaSiniestro[], origen: OrigenSiniestro) =>
  enLotes(filas, (f) => apiFetch<ResultadoCargaHoja>(`${A}/siniestros/carga`, { method: "POST", body: { filas: f, origen } }));
export const cargarMantenimientos = (filas: FilaMantenimiento[]) =>
  enLotes(filas, (f) => apiFetch<ResultadoCargaHoja>(`${A}/mantenimientos/carga`, { method: "POST", body: { filas: f } }));

export const listarSiniestros = (p: { q?: string; tipo?: string; pagina?: number }, signal?: AbortSignal) =>
  apiFetch<ListaSiniestros>(`${A}/siniestros?${qs(p)}`, { signal });
export const listarMantenimientos = (p: { q?: string; tipo?: string; pagina?: number }, signal?: AbortSignal) =>
  apiFetch<ListaMantenimientos>(`${A}/mantenimientos?${qs(p)}`, { signal });

export interface SiniestroEntrada {
  placa: string; ocurrido: string; tipo: TipoSiniestro; heridos: number; fallecidos: number; municipio: string; conductor: string;
  costoDirecto: number | null; indemnizado: number | null; reclamo: Reclamo; origen: OrigenSiniestro; nota: string;
}
export const registrarSiniestro = (d: SiniestroEntrada) => apiFetch<{ id: string }>(`${A}/siniestros`, { method: "POST", body: d });
export const corregirSiniestro = (id: string, d: SiniestroEntrada) => apiFetch<{ id: string }>(`${A}/siniestros/${id}`, { method: "PUT", body: d });
export const quitarSiniestro = (id: string) => apiFetch<{ ok: boolean }>(`${A}/siniestros/${id}`, { method: "DELETE" });
export interface MantenimientoEntrada { placa: string; fecha: string; tipo: TipoMantenimiento; kilometraje: number | null; descripcion: string; taller: string; costo: number | null }
export const registrarMantenimiento = (d: MantenimientoEntrada) => apiFetch<{ id: string }>(`${A}/mantenimientos`, { method: "POST", body: d });
export const corregirMantenimiento = (id: string, d: MantenimientoEntrada) => apiFetch<{ id: string }>(`${A}/mantenimientos/${id}`, { method: "PUT", body: d });
export const quitarMantenimiento = (id: string) => apiFetch<{ ok: boolean }>(`${A}/mantenimientos/${id}`, { method: "DELETE" });
export const registrarLectura = (d: { placa: string; leido: string; kilometraje: number }) => apiFetch<{ ok: boolean }>(`${A}/lecturas`, { method: "POST", body: d });

export interface CambioVehiculo { campo: string; antes: string | null; ahora: string | null }
export interface ResultadoRevalidacion { placa: string; fuente: string; resultado: string; huboCambios: boolean; cambios: CambioVehiculo[]; actualizadoEn: string }
export interface EventoHistorial { id: string; accion: string; detalle: string; fecha: string }
export interface DatosTecnicosRunt {
  marca: string | null;
  linea: string | null;
  vin: string | null;
  modelo: string | null;
  claseVehiculo: string | null;
  tipoServicio: string | null;
  cilindraje: string | null;
  combustible: string | null;
  organismoTransito: string | null;
  fechaMatricula: string | null;
  noChasis: string | null;
  color: string | null;
  prendas: string | null;
  tieneGravamenes: string | null;
  blindado: string | null;
  nivelBlindaje: string | null;
  estadoVehiculo: string | null;
}
export interface RespuestaRuntTecnicos { placa: string; disponible: boolean; tecnicos: DatosTecnicosRunt | null; consultadoEn: string | null }

export const revalidarVehiculo = (placa: string) =>
  apiFetch<ResultadoRevalidacion>(`${A}/vehiculos/${encodeURIComponent(placa)}/revalidar`, { method: "POST" });
export const cargarRuntTecnicos = (placa: string, signal?: AbortSignal) =>
  apiFetch<RespuestaRuntTecnicos>(`${A}/vehiculos/${encodeURIComponent(placa)}/runt`, { signal });
export const cargarHistorialVehiculo = (placa: string, signal?: AbortSignal) =>
  apiFetch<{ placa: string; eventos: EventoHistorial[] }>(`${A}/vehiculos/${encodeURIComponent(placa)}/historial`, { signal });
export const enlaceFicha360Pdf = (placa: string) => `/api/v1/flotas/activos/vehiculos/${encodeURIComponent(placa)}/ficha-360.pdf`;
