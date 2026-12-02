import type { PlantillaAviso } from "./tipos";

/** Acceso a la plantilla de avisos. Hoy lo implementa `muestra.ts` (en memoria); luego, un cliente de `/api/v1/...`. */
export interface AvisosRepositorio {
  obtener(): Promise<PlantillaAviso>;
  guardar(plantilla: PlantillaAviso): Promise<PlantillaAviso>;
}
