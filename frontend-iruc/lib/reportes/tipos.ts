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
  /** Rango que aplicó el servidor (ISO), si lo informa. */
  desde?: string;
  hasta?: string;
}

/** Filtro del resumen: días calendario (YYYY-MM-DD, hora de Colombia). Sin fechas el servidor entrega los últimos 30 días. */
export interface RangoReporte {
  desde?: string;
  hasta?: string;
  /** Solo Super Admin: limita a una compañía. */
  tenantId?: string;
}

/** Consumo de una persona (o integración) de la compañía. */
export interface FilaUsuario {
  usuario: string;
  nombreUsuario?: string | null;
  consultas: number;
  exitosas: number;
  fallidas: number;
  /** Pesos cobrados en el periodo. */
  gasto: number;
}

export interface ReportePorUsuario {
  generadoEn?: string;
  desde?: string;
  hasta?: string;
  filas: FilaUsuario[];
  totales?: { consultas: number; exitosas: number; fallidas: number; gasto: number };
  /** El servidor cortó la lista: hay más personas de las que se muestran. */
  truncado?: boolean;
}

export interface ActividadVivo {
  /** Instante (ms desde epoch) en que el servidor generó la lectura. */
  generado: number;
  consultasUltimaHora: number;
  exitosasUltimaHora: number;
  fallosUltimaHora: number;
  porServicio: FilaServicio[];
}
