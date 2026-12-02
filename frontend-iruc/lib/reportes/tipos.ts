/** Reportes de IRUC (épica #14780, HUs #14860 · #14861 · #14862). */
export type AlcanceReporte = "todas" | "mi-compania";

export interface FilaCompania {
  id: string;
  nombre: string;
  consultas: number;
  /** Pesos cobrados a la compañía. */
  ingreso: number;
  /** Ingreso menos costo del proveedor. `null` cuando el alcance no lo incluye (el cliente no ve el margen). */
  margen: number | null;
}

export interface FilaServicio {
  id: string;
  nombre: string;
  consultas: number;
}

export interface ResumenReporte {
  companias: FilaCompania[];
  servicios: FilaServicio[];
}

export interface ActividadVivo {
  /** Instante (ms desde epoch) en que el servidor generó la lectura. */
  generado: number;
  consultasUltimaHora: number;
  fallosUltimaHora: number;
  porServicio: FilaServicio[];
}
