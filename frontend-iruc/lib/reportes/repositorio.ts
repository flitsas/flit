import type { ActividadVivo, AlcanceReporte, ResumenReporte } from "./tipos";

/**
 * Acceso a datos de reportes. El alcance ("todas" / "mi-compania") solo existe para probar las dos vistas: la
 * restricción real la aplica el backend según el rol del usuario (HUs #14860 y #14861).
 */
export interface ReportesRepositorio {
  resumen(alcance: AlcanceReporte): Promise<ResumenReporte>;
  enVivo(alcance: AlcanceReporte): Promise<ActividadVivo>;
}
