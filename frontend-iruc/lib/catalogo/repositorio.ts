import type { ContratoServicio, PruebaContrato } from "./contrato";
import type { BorradorServicio, EstadoServicio, FiltrosCatalogo, ServicioCatalogo, TipoAutenticacion } from "./tipos";

/** Datos completos de un servicio para precargar la edición. */
export interface DetalleServicio {
  borrador: BorradorServicio;
  estado: EstadoServicio;
  /** Tipo de autenticación del proveedor actual: decide si la edición ofrece cambiar la clave. */
  tipoAutenticacionProveedor?: TipoAutenticacion;
  /** Contrato guardado (o teórico, si el servicio es anterior). */
  contrato?: ContratoServicio;
}

/**
 * Acceso a datos del catálogo. Las pantallas dependen SOLO de esta interfaz: la implementa `api.ts` (core-iruc) y, en
 * pruebas o demostraciones sin backend, `muestra.ts`.
 */
export interface CatalogoRepositorio {
  listar(filtros?: FiltrosCatalogo): Promise<ServicioCatalogo[]>;
  categorias(): Promise<string[]>;
  proveedores(): Promise<string[]>;
  obtener(codigo: string): Promise<DetalleServicio>;
  publicar(borrador: BorradorServicio, pruebaContrato?: string): Promise<ServicioCatalogo>;
  /** `pruebaContrato` es el comprobante de una prueba de esta misma configuración: el contrato queda «probado». */
  actualizar(codigo: string, borrador: BorradorServicio, estado: EstadoServicio, pruebaContrato?: string): Promise<ServicioCatalogo>;
  /** Llama al proveedor con el dato de ejemplo del servidor y devuelve el contrato enmascarado. No guarda nada. */
  probarContrato(codigo: string, borrador: BorradorServicio): Promise<PruebaContrato>;
  eliminar(codigo: string): Promise<void>;
}
