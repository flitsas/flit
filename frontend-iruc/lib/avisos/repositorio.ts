import type { PlantillaAviso } from "./tipos";

/**
 * Acceso a la plantilla de avisos. `umbral` es 80 o 100 (porcentaje del cupo). Hoy lo implementa `api.ts` (core-iruc)
 * y `muestra.ts` (datos de prueba en memoria).
 */
export interface AvisosRepositorio {
  obtener(umbral?: number): Promise<PlantillaAviso>;
  guardar(plantilla: PlantillaAviso, umbral?: number): Promise<PlantillaAviso>;
}
