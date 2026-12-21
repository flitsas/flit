import { API_PREFIX, apiFetch } from "@/lib/api";
import type { Nivel } from "@/lib/activos/catalogos";
import type { EstadoRecobro, FilaContrato } from "@/lib/flota/contratos";

const C = "/contratos";
const qs = (p: Record<string, string | number | undefined>) => {
  const u = new URLSearchParams();
  for (const [k, v] of Object.entries(p)) if (v !== undefined && v !== "") u.set(k, String(v));
  return u.toString();
};

export interface Cifra { n: number; valor: number }
export interface ResumenContratos {
  contratos: number; vigentes: number; placas: number; fueraDeFlota: number;
  porCobrar: Cifra; cobrado: Cifra; recuperado: Cifra; noAplica: Cifra; sinContrato: Cifra;
}
export interface ContratoFila { id: string; placa: string; referencia: string; desde: string; hasta: string | null; vigente: boolean; comparendos: number; valor: number }
export interface ListaContratos { total: number; porPagina: number; contratos: ContratoFila[] }
export interface ComparendoRecobro { numero: string; placa: string; fecha: string; valor: number; situacion: string; referencia: string | null; estado: string; nota: string | null }
export interface ListaRecobro { total: number; valor: number; porPagina: number; filas: ComparendoRecobro[] }
export interface CumplimientoFila {
  referencia: string; placas: string[]; nivel: Nivel; pendientes: number; valor: number; documentosVencidos: number; impuestoMora: number;
  siniestros12: number; motivos: string[]; porCobrar: Cifra;
}
export interface Cumplimiento { total: number; porPagina: number; cuentas: Record<Nivel, number>; sinContrato: number; filas: CumplimientoFila[] }
export interface Indicadores {
  exposicion: { vehiculos: number; valor: number; base: number };
  recobro: { recuperado: number; cobrado: number; porCobrar: number };
  siniestralidad: { siniestros: number; base: number };
  documentos: { vencidos: number; base: number };
  sinControl: { vehiculos: number; base: number };
  contratosEnCausal: number; contratos: number;
}
export interface ResultadoCargaContratos { nuevos: number; actualizados: number; agregados: number; fueraDeFlota: string[] }

export const cargarResumenContratos = () => apiFetch<ResumenContratos>(`${C}/resumen`);
export const listarContratos = (p: { q?: string; pagina?: number }, signal?: AbortSignal) => apiFetch<ListaContratos>(`${C}/?${qs(p)}`, { signal });
export const listarRecobro = (p: { estado: string; q?: string; pagina?: number }, signal?: AbortSignal) => apiFetch<ListaRecobro>(`${C}/recobro?${qs(p)}`, { signal });
export const cargarCumplimiento = (p: { q?: string; nivel?: string; pagina?: number }, signal?: AbortSignal) => apiFetch<Cumplimiento>(`${C}/cumplimiento?${qs(p)}`, { signal });
export const cargarIndicadores = () => apiFetch<Indicadores>("/activos/indicadores");
export const quitarContrato = (id: string) => apiFetch<{ ok: boolean }>(`${C}/${id}`, { method: "DELETE" });
export const marcarRecobro = (numeros: string[], estado: EstadoRecobro, nota: string) =>
  apiFetch<{ cambiados: number }>(`${C}/recobro/marcar`, { method: "POST", body: { numeros, estado, nota } });
export const marcarRecobroPorFiltro = (estadoActual: string, q: string, estadoDestino: EstadoRecobro, nota: string) =>
  apiFetch<{ cambiados: number }>(`${C}/recobro/marcar-filtro`, { method: "POST", body: { estadoActual, q, estadoDestino, nota } });
export const enlaceExportarRecobro = (estado: string, q?: string) =>
  `${API_PREFIX}${C}/recobro/exportar?${qs({ estado, q })}`;

export async function cargarContratos(filas: FilaContrato[], agregar: boolean): Promise<ResultadoCargaContratos> {
  const total: ResultadoCargaContratos = { nuevos: 0, actualizados: 0, agregados: 0, fueraDeFlota: [] };
  for (let i = 0; i < filas.length; i += 2000) {
    const r = await apiFetch<ResultadoCargaContratos>(`${C}/carga`, { method: "POST", body: { filas: filas.slice(i, i + 2000), agregar } });
    total.nuevos += r.nuevos; total.actualizados += r.actualizados; total.agregados += r.agregados;
    total.fueraDeFlota = [...new Set([...total.fueraDeFlota, ...r.fueraDeFlota])];
  }
  return total;
}
