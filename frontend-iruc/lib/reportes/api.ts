import { apiFetch } from "../api";
import type { ReportesRepositorio } from "./repositorio";
import type { ActividadVivo, FilaCompania, FilaServicio, ResumenReporte } from "./tipos";

/** Reporte de core-iruc (Reporte / FilaReporte / TotalesReporte). El alcance lo decide el backend por el rol. */
interface FilaApi {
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
interface ReporteApi {
  generadoEn: string;
  filas: FilaApi[];
  totales: { consultas: number; exitosas: number; fallidas: number };
}

/** El alcance («todas» / «mi-compania») no se envía: core-iruc restringe por el rol del token (HU #14860 y #14861). */
function agrupar(filas: FilaApi[]): ResumenReporte {
  const porCompania = new Map<string, FilaCompania>();
  const porServicio = new Map<string, FilaServicio>();
  for (const f of filas) {
    const c = porCompania.get(f.tenantId) ?? { id: f.tenantId, nombre: f.cliente, consultas: 0, exitosas: 0, fallidas: 0, ingreso: 0, margen: null };
    c.consultas += f.consultas;
    c.exitosas += f.exitosas;
    c.fallidas += f.fallidas;
    c.ingreso += f.ingreso;
    if (f.margen !== null) c.margen = (c.margen ?? 0) + f.margen;
    porCompania.set(f.tenantId, c);

    const s = porServicio.get(f.servicio) ?? { id: f.servicio, nombre: f.servicio, consultas: 0, exitosas: 0, fallidas: 0, ingreso: 0 };
    s.consultas += f.consultas;
    s.exitosas += f.exitosas;
    s.fallidas += f.fallidas;
    s.ingreso += f.ingreso;
    porServicio.set(f.servicio, s);
  }
  return { companias: [...porCompania.values()], servicios: [...porServicio.values()] };
}

/**
 * Reportes contra GET /api/v1/iruc/reportes. Sin endpoint propio de «en vivo»: la lectura viva usa el mismo reporte
 * acotado a la última hora (desde/hasta), así que la pantalla se alimenta de consultas reales.
 */
export const reportes: ReportesRepositorio = {
  async resumen(): Promise<ResumenReporte> {
    const reporte = await apiFetch<ReporteApi>("/reportes");
    return agrupar(reporte.filas);
  },

  async enVivo(): Promise<ActividadVivo> {
    const hasta = new Date();
    const desde = new Date(hasta.getTime() - 60 * 60 * 1000);
    const q = new URLSearchParams({ desde: desde.toISOString(), hasta: hasta.toISOString() });
    const reporte = await apiFetch<ReporteApi>(`/reportes?${q.toString()}`);
    return {
      generado: Date.parse(reporte.generadoEn),
      consultasUltimaHora: reporte.totales.consultas,
      exitosasUltimaHora: reporte.totales.exitosas,
      fallosUltimaHora: reporte.totales.fallidas,
      porServicio: agrupar(reporte.filas).servicios,
    };
  },
};
