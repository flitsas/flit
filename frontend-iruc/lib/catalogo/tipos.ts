/** Tipos del catálogo de servicios de IRUC (épica #14780). */
export type EstadoServicio = "Activo" | "Prueba" | "Inactivo";
export const ESTADOS_SERVICIO: readonly EstadoServicio[] = ["Activo", "Prueba", "Inactivo"];

export type MetodoHttp = "GET" | "POST";

export interface ServicioCatalogo {
  id: string;
  nombre: string;
  categoria: string;
  proveedor: string;
  estado: EstadoServicio;
}

export interface FiltrosCatalogo {
  /** Categoría exacta; vacío = todas. */
  categoria?: string;
  /** Estado exacto; vacío = todos. */
  estado?: string;
}

/** Lo que captura el wizard de alta. La credencial solo viaja hacia el backend; nunca se lee de vuelta. */
export interface BorradorServicio {
  nombre: string;
  categoria: string;
  descripcion: string;
  proveedor: string;
  credencial: string;
  url: string;
  metodo: MetodoHttp | "";
  campoOrigen: string;
  campoDestino: string;
}

export const BORRADOR_VACIO: BorradorServicio = {
  nombre: "",
  categoria: "",
  descripcion: "",
  proveedor: "",
  credencial: "",
  url: "",
  metodo: "",
  campoOrigen: "",
  campoDestino: "",
};
