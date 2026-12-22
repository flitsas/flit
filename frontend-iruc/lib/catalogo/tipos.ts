/** Tipos del catálogo de servicios de IRUC (épica #14780). */
export type EstadoServicio = "Activo" | "Prueba" | "Inactivo";
export const ESTADOS_SERVICIO: readonly EstadoServicio[] = ["Activo", "Prueba", "Inactivo"];


export interface ServicioCatalogo {
  id: string;
  /** Código único (inmutable): identifica el servicio en la API. */
  codigo: string;
  nombre: string;
  categoria: string;
  proveedor: string;
  estado: EstadoServicio;
}

/** Lo que se puede cambiar de un servicio existente. El código y el proveedor no cambian. */
export interface FiltrosCatalogo {
  /** Categoría exacta; vacío = todas. */
  categoria?: string;
  /** Estado exacto; vacío = todos. */
  estado?: string;
}

/** De dónde sale el valor que se envía a la API externa: lo escribe el usuario que consulta, o es fijo. */
export type OrigenParametro = "usuario" | "fijo";
/** Dónde va el parámetro en la petición: en la URL (?placa=) o en el cuerpo JSON. */
export type UbicacionParametro = "url" | "cuerpo";

/** Un parámetro que IRUC envía a la API externa. `nombre` es el que espera el proveedor (p. ej. `placa`). */
export interface ParametroConsulta {
  nombre: string;
  origen: OrigenParametro;
  /** Cómo se muestra al usuario que consulta (p. ej. «Placa»). Solo aplica si el origen es «usuario». */
  etiqueta: string;
  /** Valor que siempre se envía. Solo aplica si el origen es «fijo». */
  valorFijo: string;
  ubicacion: UbicacionParametro;
}

/** Lo que captura el wizard de alta. La credencial solo viaja hacia el backend; nunca se lee de vuelta. */
export type MetodoHttp = "GET" | "POST";

/** Campo de la respuesta del proveedor que IRUC muestra: ruta en su JSON (p. ej. vehiculo.placa) y nombre en IRUC. */
export interface CampoRespuesta {
  campoProveedor: string;
  campoIruc: string;
}

/** Qué ve quien consulta: solo los datos elegidos o toda la respuesta del proveedor. */
export type VistaDatos = "elegidos" | "todo";

/** Valor del selector de proveedor que significa «registrar un proveedor nuevo» (solo en el alta). */
export const PROVEEDOR_NUEVO = "__nuevo__";

/** Cómo se autentica el proveedor. Define si el alta pide llave y cómo se llama. */
export type TipoAutenticacion = "Ninguna" | "ApiKey" | "Bearer" | "Basic";

export const TIPOS_AUTENTICACION: { value: TipoAutenticacion; label: string }[] = [
  { value: "Bearer", label: "Token de acceso" },
  { value: "ApiKey", label: "Clave de acceso" },
  { value: "Basic", label: "Usuario y clave" },
  { value: "Ninguna", label: "No pide clave" },
];

/** Solo los tipos con autenticación piden llave. */
export function requiereLlave(tipo: TipoAutenticacion): boolean {
  return tipo !== "Ninguna";
}

/** Etiqueta del campo de la llave según el tipo. Sin autenticación no hay campo. */
export function etiquetaLlave(tipo: TipoAutenticacion): string {
  if (tipo === "Bearer") return "Token de acceso";
  if (tipo === "ApiKey") return "Clave de acceso";
  return "Usuario:clave";
}

export interface ProveedorNuevoBorrador {
  nombre: string;
  urlBase: string;
  tipoAutenticacion: TipoAutenticacion;
  /** Solo se envía al guardar; FLIT la guarda cifrada en FLIT Consultas, nunca en IRUC. */
  credencial: string;
}

export const PROVEEDOR_NUEVO_VACIO: ProveedorNuevoBorrador = { nombre: "", urlBase: "", tipoAutenticacion: "Ninguna", credencial: "" };

export interface BorradorServicio {
  nombre: string;
  categoria: string;
  proveedor: string;
  /** Datos del proveedor nuevo; solo se usan cuando `proveedor` es PROVEEDOR_NUEVO. */
  proveedorNuevo?: ProveedorNuevoBorrador;
  /** Solo en edición: clave nueva del proveedor actual. Vacía = se conserva la que ya está guardada. */
  claveProveedor?: string;
  url: string;
  metodo: MetodoHttp | "";
  parametros: ParametroConsulta[];
  mapeo: CampoRespuesta[];
  /** Sin valor = todavía no se ha elegido (alta). Con «todo» el mapeo no se envía. */
  vistaDatos?: VistaDatos;
}

export const BORRADOR_VACIO: BorradorServicio = {
  nombre: "",
  categoria: "",
  proveedor: "",
  url: "",
  metodo: "",
  parametros: [],
  mapeo: [],
};
