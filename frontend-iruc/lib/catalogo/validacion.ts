import { MAXIMO_CAMPOS, RUTA_CAMPO } from "./campos";
import { PROVEEDOR_NUEVO, PROVEEDOR_NUEVO_VACIO, etiquetaLlave, type BorradorServicio, type CampoRespuesta, type ParametroConsulta, type ProveedorNuevoBorrador, type TipoAutenticacion } from "./tipos";

/** Alta en 3 pasos: Servicio (datos y proveedor), Conexión (endpoint, método y parámetros) y Mapeo (campos de la respuesta). */
export const PASOS = ["Servicio", "Conexión", "Mapeo"] as const;

export type ErroresPaso = Partial<Record<keyof BorradorServicio | "proveedorNuevoNombre" | "proveedorNuevoUrl" | "proveedorNuevoCredencial", string>>;

const vacio = (v: string) => v.trim() === "";
const OBLIGATORIO = "Este campo es obligatorio.";
const URL_HTTP = /^https?:\/\/[^\s/@]+(\/\S*)?$/i;
const URL_HTTPS = /^https:\/\/[^\s/@]+(\/\S*)?$/i;

/** Cada parámetro necesita un nombre único y su dato: la etiqueta si lo escribe el usuario, o el valor si es fijo. */
export function validarParametros(parametros: ParametroConsulta[]): string | undefined {
  if (parametros.length === 0) return "Agrega al menos un dato que se envíe al proveedor.";
  const nombres = parametros.map((p) => p.nombre.trim().toLowerCase());
  if (parametros.some((p) => vacio(p.nombre))) return "Cada dato necesita el nombre que pide el proveedor.";
  if (new Set(nombres).size !== nombres.length) return "No repitas el nombre de un parámetro.";
  if (parametros.some((p) => (p.origen === "usuario" ? vacio(p.etiqueta) : vacio(p.valorFijo))))
    return "Completa el dato de cada parámetro: la etiqueta para el usuario o el valor fijo.";
  return undefined;
}

/** Cada campo del mapeo tiene la ruta que devuelve el proveedor y su nombre en IRUC. Una fila a medias no se guarda. */
export function validarMapeo(mapeo: CampoRespuesta[]): string | undefined {
  const filas = mapeo.filter((c) => !vacio(c.campoProveedor) || !vacio(c.campoIruc));
  if (filas.some((c) => vacio(c.campoProveedor) || vacio(c.campoIruc)))
    return "Cada dato necesita su nombre en la respuesta y cómo se muestra al usuario.";
  if (filas.length > MAXIMO_CAMPOS) return `Elija como máximo ${MAXIMO_CAMPOS} datos.`;
  if (filas.some((c) => !RUTA_CAMPO.test(c.campoProveedor.trim())))
    return "El dato del proveedor solo puede tener letras, números, guion bajo, guion y puntos entre niveles (p. ej. vehiculo.placa).";
  const nombres = filas.map((c) => c.campoIruc.trim().toLowerCase());
  if (new Set(nombres).size !== nombres.length) return "No repitas el nombre con el que se muestra un campo.";
  return undefined;
}

/** Datos de un proveedor nuevo. La llave es obligatoria solo si el tipo de autenticación la necesita. */
export function validarProveedorNuevo(p: ProveedorNuevoBorrador): ErroresPaso {
  const e: ErroresPaso = {};
  if (vacio(p.nombre)) e.proveedorNuevoNombre = "Escribe el nombre del proveedor.";
  if (vacio(p.urlBase)) e.proveedorNuevoUrl = OBLIGATORIO;
  else if (!URL_HTTPS.test(p.urlBase.trim())) e.proveedorNuevoUrl = "La dirección del proveedor debe empezar por https://.";
  const llave = p.credencial.trim();
  if (p.tipoAutenticacion === "Ninguna") {
    if (llave) e.proveedorNuevoCredencial = "Si el proveedor no pide clave, deja este campo vacío.";
  } else if (!llave) {
    e.proveedorNuevoCredencial = `Escribe la ${etiquetaLlave(p.tipoAutenticacion).toLowerCase()}.`;
  } else if (llave.length < 8) {
    e.proveedorNuevoCredencial = "La clave parece muy corta. Revísala.";
  } else if (p.tipoAutenticacion === "Basic" && !llave.includes(":")) {
    e.proveedorNuevoCredencial = "Escribe el usuario y la clave separados por dos puntos (usuario:clave).";
  }
  return e;
}

/** Valida un paso (0-based). Devuelve los errores por campo; vacío = puede avanzar. */
/** Clave nueva de un proveedor existente (solo edición). Vacía no cambia nada. */
function validarClaveActual(clave: string | undefined, tipo: TipoAutenticacion | undefined): ErroresPaso {
  const e: ErroresPaso = {};
  const c = clave?.trim() ?? "";
  if (!c || !tipo) return e;
  if (tipo === "Ninguna") e.claveProveedor = "Este proveedor no pide clave. Deja el campo vacío.";
  else if (c.length < 8) e.claveProveedor = "La clave parece muy corta. Revísala.";
  else if (tipo === "Basic" && !c.includes(":")) e.claveProveedor = "Escribe el usuario y la clave separados por dos puntos (usuario:clave).";
  return e;
}

export function validarPaso(paso: number, b: BorradorServicio, tipoProveedorActual?: TipoAutenticacion): ErroresPaso {
  const e: ErroresPaso = {};
  if (paso === 0) {
    if (vacio(b.nombre)) e.nombre = OBLIGATORIO;
    if (vacio(b.categoria)) e.categoria = "Escribe una categoría.";
    if (vacio(b.proveedor)) e.proveedor = "Elige un proveedor.";
    else if (b.proveedor === PROVEEDOR_NUEVO) Object.assign(e, validarProveedorNuevo(b.proveedorNuevo ?? PROVEEDOR_NUEVO_VACIO));
    else Object.assign(e, validarClaveActual(b.claveProveedor, tipoProveedorActual));
  } else if (paso === 1) {
    if (vacio(b.url)) e.url = OBLIGATORIO;
    else if (!URL_HTTP.test(b.url.trim())) e.url = "Escribe la dirección completa, que empiece por http:// o https://.";
    if (vacio(b.metodo)) e.metodo = "Elige GET o POST.";
    const parametros = validarParametros(b.parametros);
    if (parametros) e.parametros = parametros;
  } else if (paso === 2) {
    const sinDatos = b.mapeo.every((c) => vacio(c.campoProveedor) && vacio(c.campoIruc));
    const mapeo = !b.vistaDatos
      ? "Elija qué ve el usuario: solo algunos datos o toda la respuesta."
      : b.vistaDatos === "todo"
        ? undefined
        : sinDatos
          ? "Elija al menos un dato."
          : validarMapeo(b.mapeo);
    if (mapeo) e.mapeo = mapeo;
  }
  return e;
}

/** Revisión final: todos los pasos anteriores deben estar completos. */
export function validarTodo(b: BorradorServicio, tipoProveedorActual?: TipoAutenticacion): number | null {
  for (let p = 0; p < PASOS.length; p += 1) if (Object.keys(validarPaso(p, b, tipoProveedorActual)).length > 0) return p;
  return null;
}
