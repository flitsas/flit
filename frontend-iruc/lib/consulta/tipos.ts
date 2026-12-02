/** Consulta rápida e historial del cliente (épica #14780, HU #14858). */
export interface ServicioHabilitado {
  id: string;
  nombre: string;
  /** Ayuda del campo a consultar (placa, documento…). */
  campo: string;
}

export interface Cupo {
  total: number;
  usado: number;
}

export type ResultadoConsulta = "Exitosa" | "Fallida";
export const RESULTADOS_CONSULTA: readonly ResultadoConsulta[] = ["Exitosa", "Fallida"];

/** Un registro del historial. NO tiene campo para el dato consultado: ese dato nunca se guarda ni se muestra. */
export interface RegistroHistorial {
  id: string;
  /** Instante ISO 8601. */
  fecha: string;
  servicioId: string;
  servicio: string;
  usuario: string;
  origen: string;
  resultado: ResultadoConsulta;
}

export interface FiltrosHistorial {
  /** Día inicial YYYY-MM-DD (incluido). */
  desde?: string;
  /** Día final YYYY-MM-DD (incluido). */
  hasta?: string;
  servicioId?: string;
  resultado?: string;
}

export type RespuestaConsulta =
  | { estado: "ok"; resumen: string; cupo: Cupo }
  | { estado: "cupo-agotado"; cupo: Cupo }
  /** El proveedor falló: el cupo reservado se devolvió. */
  | { estado: "fallo-proveedor"; cupo: Cupo };
