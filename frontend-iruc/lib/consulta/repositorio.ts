import type { Cupo, DetalleConsulta, FiltrosHistorial, RegistroHistorial, RespuestaConsulta, ServicioHabilitado } from "./tipos";

/**
 * Acceso a datos de la consulta rápida y el historial. Hoy lo implementa `muestra.ts` (en memoria); cuando core-iruc
 * publique los endpoints se reemplaza por un cliente de `/api/v1/...` sin tocar los componentes.
 */
export interface ConsultaRepositorio {
  /** Solo servicios habilitados: los pausados no aparecen. */
  servicios(): Promise<ServicioHabilitado[]>;
  /** Modo prueba del Super Admin: servicios activos del catálogo (sin habilitación ni cupo). */
  serviciosDePrueba(): Promise<ServicioHabilitado[]>;
  cupo(): Promise<Cupo>;
  consultar(servicioId: string, dato: string): Promise<RespuestaConsulta>;
  historial(filtros?: FiltrosHistorial): Promise<RegistroHistorial[]>;
  /** Dato consultado y respuesta del proveedor de una consulta del historial. */
  detalle(id: string): Promise<DetalleConsulta>;
}
