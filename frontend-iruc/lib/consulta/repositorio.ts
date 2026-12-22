import type { Cupo, DetalleConsulta, FiltrosHistorial, RegistroHistorial, RespuestaConsulta, ResumenPdf, ServicioHabilitado } from "./tipos";

/** `recortado`: había más consultas que el tope que se trae; se muestran las más recientes. */
export type Historial = RegistroHistorial[] & { recortado?: boolean };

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
  historial(filtros?: FiltrosHistorial): Promise<Historial>;
  /** PDF del resumen que se ve en pantalla. No consulta al proveedor, no cobra y no toca el cupo ni el historial. */
  resumenPdf(resumen: ResumenPdf): Promise<Blob>;
  /** Dato consultado y respuesta del proveedor de una consulta del historial. */
  detalle(id: string): Promise<DetalleConsulta>;
}
