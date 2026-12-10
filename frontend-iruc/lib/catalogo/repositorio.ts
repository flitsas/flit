import type { BorradorServicio, EstadoServicio, FiltrosCatalogo, ServicioCatalogo, TipoAutenticacion } from "./tipos";

/** Datos completos de un servicio para precargar la edición. */
export interface DetalleServicio {
  borrador: BorradorServicio;
  estado: EstadoServicio;
  /** Tipo de autenticación del proveedor actual: decide si la edición ofrece cambiar la clave. */
  tipoAutenticacionProveedor?: TipoAutenticacion;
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
  publicar(borrador: BorradorServicio): Promise<ServicioCatalogo>;
  actualizar(codigo: string, borrador: BorradorServicio, estado: EstadoServicio): Promise<ServicioCatalogo>;
  eliminar(codigo: string): Promise<void>;
}
