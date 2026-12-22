/** Consulta rápida e historial del cliente (épica #14780, HU #14858). */
export interface ServicioHabilitado {
  id: string;
  nombre: string;
  /** Etiqueta del dato que pide el servicio (p. ej. «Cédula del conductor»). */
  campo: string;
}

export interface Cupo {
  total: number;
  usado: number;
}

export type ResultadoConsulta = "Exitosa" | "Fallida";
export const RESULTADOS_CONSULTA: readonly ResultadoConsulta[] = ["Exitosa", "Fallida"];

/** Un registro del historial. El dato consultado no va aquí: se ve en el detalle de la consulta. */
export interface RegistroHistorial {
  id: string;
  /** Instante ISO 8601. */
  fecha: string;
  servicioId: string;
  servicio: string;
  /** Identificador de quien consultó (usuario de FLIT). */
  usuario: string;
  /** Nombre visible de quien consultó; vacío si no se conoce. */
  nombreUsuario?: string;
  origen: string;
  /** Origen ya legible que manda el servidor («Portal web»); si falta se traduce `origen`. */
  desde?: string;
  /** Placa consultada; vacía si el servicio no usa placa. */
  placa?: string;
  /** Pesos cobrados por la consulta. Ausente si quien mira no ve dinero. */
  precioCobrado?: number;
  resultado: ResultadoConsulta;
  /** Código del motivo de una consulta fallida; null/ausente si fue exitosa. */
  motivo?: string;
  /** Motivo en español de una fallida («Sin motivo registrado» si es antigua); ausente si fue exitosa. */
  motivoTexto?: string;
  /** Compañía que hizo la consulta; el Super Admin la ve en todos los reportes. */
  companiaId?: string;
  compania?: string;
}

/** Detalle de una consulta: lo que se consultó y lo que respondió el proveedor. Los campos de contenido son nulos si la consulta es anterior a guardarlo. */
export interface DetalleConsulta extends RegistroHistorial {
  precioCobrado: number;
  /** Dato consultado. */
  dato: string | null;
  /** Datos mostrados al cliente (texto JSON). */
  datos: string | null;
  /** Respuesta completa del proveedor (texto). */
  respuesta: string | null;
}

export interface FiltrosHistorial {
  /** Día inicial YYYY-MM-DD (incluido). */
  desde?: string;
  /** Día final YYYY-MM-DD (incluido). */
  hasta?: string;
  servicioId?: string;
  resultado?: string;
  /** Solo Super Admin: limita el historial a una compañía (tenant). Sin él, trae todas. */
  companiaId?: string;
}

export type RespuestaConsulta =
  | { estado: "ok"; resumen: string; datos: string | null; cupo: Cupo }
  | { estado: "cupo-agotado"; cupo: Cupo }
  /** El proveedor falló: el cupo reservado se devolvió. */
  | { estado: "fallo-proveedor"; cupo: Cupo };

/** Lo que se imprime en el PDF del resumen: lo mismo que se ve en pantalla, sin volver a consultar al proveedor. */
export interface ResumenPdf {
  servicio: string;
  /** Fecha ya formateada (DD/MM/YYYY HH:mm). */
  fecha: string;
  filas: { etiqueta: string; valor: string }[];
}
