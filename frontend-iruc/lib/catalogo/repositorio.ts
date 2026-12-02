import type { BorradorServicio, FiltrosCatalogo, ServicioCatalogo } from "./tipos";

/**
 * Acceso a datos del catálogo. Las pantallas dependen SOLO de esta interfaz.
 * Hoy la implementa `catalogoDeMuestra` (datos ficticios en memoria); cuando core-iruc publique el endpoint se
 * reemplaza por un cliente HTTP contra `/api/v1/...` sin tocar los componentes (ver README).
 */
export interface CatalogoRepositorio {
  listar(filtros?: FiltrosCatalogo): Promise<ServicioCatalogo[]>;
  categorias(): Promise<string[]>;
  proveedores(): Promise<string[]>;
  publicar(borrador: BorradorServicio): Promise<ServicioCatalogo>;
}
