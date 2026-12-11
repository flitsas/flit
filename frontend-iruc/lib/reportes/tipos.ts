/** Reportes de IRUC (épica #14780, HUs #14860 · #14861 · #14862). */
export type AlcanceReporte = "todas" | "mi-compania";

/** Conteos y dinero que comparten compañías y servicios. */
export interface TotalesFila {
  consultas: number;
  exitosas: number;
  fallidas: number;
  /** Pesos cobrados a la compañía. */
  ingreso: number;
}

export interface FilaCompania extends TotalesFila {
  id: string;
  nombre: string;
  /** Ingreso menos costo del proveedor. `null` cuando el alcance no lo incluye (el cliente no ve el margen). */
  margen: number | null;
}

export interface FilaServicio extends TotalesFila {
  id: string;
  nombre: string;
}

export interface ResumenReporte {
  companias: FilaCompania[];
  servicios: FilaServicio[];
}

export interface ActividadVivo {
  /** Instante (ms desde epoch) en que el servidor generó la lectura. */
  generado: number;
  consultasUltimaHora: number;
  exitosasUltimaHora: number;
  fallosUltimaHora: number;
  porServicio: FilaServicio[];
}
