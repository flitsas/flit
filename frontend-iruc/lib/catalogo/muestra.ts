import type { CatalogoRepositorio } from "./repositorio";
import type { BorradorServicio, FiltrosCatalogo, ServicioCatalogo } from "./tipos";

/** Datos de muestra FICTICIOS: sin personas, credenciales ni proveedores reales. */
const CATEGORIAS = ["Consulta vehicular", "Validación de identidad", "Historial de pagos", "Notificaciones"];
const PROVEEDORES = ["Proveedor Alfa", "Proveedor Beta", "Proveedor Gamma"];

export function semillaDeMuestra(): ServicioCatalogo[] {
  return [
    { id: "srv-001", nombre: "Consulta de ficha técnica", categoria: "Consulta vehicular", proveedor: "Proveedor Alfa", estado: "Activo" },
    { id: "srv-002", nombre: "Consulta de gravámenes", categoria: "Consulta vehicular", proveedor: "Proveedor Beta", estado: "Prueba" },
    { id: "srv-003", nombre: "Validación de documento", categoria: "Validación de identidad", proveedor: "Proveedor Gamma", estado: "Activo" },
    { id: "srv-004", nombre: "Validación biométrica", categoria: "Validación de identidad", proveedor: "Proveedor Alfa", estado: "Inactivo" },
    { id: "srv-005", nombre: "Estado de cuenta", categoria: "Historial de pagos", proveedor: "Proveedor Beta", estado: "Activo" },
    { id: "srv-006", nombre: "Aviso por correo", categoria: "Notificaciones", proveedor: "Proveedor Gamma", estado: "Prueba" },
  ];
}

/** Implementación en memoria. `retardoMs` simula la red; en pruebas va en 0. */
export function crearCatalogoDeMuestra(inicial: ServicioCatalogo[] = semillaDeMuestra(), retardoMs = 150): CatalogoRepositorio {
  const servicios = [...inicial];
  const espera = () => new Promise<void>((r) => setTimeout(r, retardoMs));
  return {
    async listar(filtros: FiltrosCatalogo = {}) {
      await espera();
      return servicios.filter(
        (s) => (!filtros.categoria || s.categoria === filtros.categoria) && (!filtros.estado || s.estado === filtros.estado),
      );
    },
    async categorias() {
      await espera();
      return CATEGORIAS;
    },
    async proveedores() {
      await espera();
      return PROVEEDORES;
    },
    async publicar(b: BorradorServicio) {
      await espera();
      // La credencial no se guarda en la muestra: el backend real la cifrará.
      const nuevo: ServicioCatalogo = {
        id: `srv-${String(servicios.length + 1).padStart(3, "0")}`,
        nombre: b.nombre.trim(),
        categoria: b.categoria,
        proveedor: b.proveedor,
        estado: "Prueba",
      };
      servicios.push(nuevo);
      return nuevo;
    },
  };
}

/** Instancia única del módulo (vive mientras dure la pestaña). */
export const catalogo: CatalogoRepositorio = crearCatalogoDeMuestra();
