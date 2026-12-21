import type { ActividadVivo, AlcanceReporte, RangoReporte, ReportePorUsuario, ResumenReporte } from "./tipos";

/**
 * Acceso a datos de reportes. El alcance ("todas" / "mi-compania") solo existe para probar las dos vistas: la
 * restricción real la aplica el backend según el rol del usuario (HUs #14860 y #14861).
 */
export interface ReportesRepositorio {
  resumen(alcance: AlcanceReporte, rango?: RangoReporte): Promise<ResumenReporte>;
  /** Consumo y gasto por persona. Solo quien ve dinero: para los demás el servidor responde 403 (`ApiError`). */
  porUsuario(rango?: RangoReporte): Promise<ReportePorUsuario>;
  enVivo(alcance: AlcanceReporte): Promise<ActividadVivo>;
}
