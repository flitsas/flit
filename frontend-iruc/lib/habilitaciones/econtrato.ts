// Reglas y textos del econtrato en PDF (HU #15181 y #15182). Las reglas son las de core-iruc (HU #15180): se validan
// aquí para avisar antes de enviar; el servidor vuelve a comprobarlas.
import { ApiError } from "../api";

export const ECONTRATO_EXTENSIONES = [".pdf"];
export const ECONTRATO_MAX_BYTES = 5 * 1024 * 1024;
export const ECONTRATO_AYUDA = "PDF · máximo 5 MB";
export const ECONTRATO_CARGADO = "Econtrato cargado.";
export const ECONTRATO_VACIO = "El archivo está vacío. Elige otro PDF.";

/** Aviso al guardar la habilitación, por si la respuesta no trae su propio mensaje. */
export function mensajeGuardado(nombreArchivo: string | null): string {
  return nombreArchivo ? `Habilitación guardada. Econtrato: ${nombreArchivo}` : "Habilitación guardada sin econtrato.";
}

/** Explica en lenguaje claro por qué falló cargar o descargar el econtrato. */
export function errorDelArchivo(err: unknown): string {
  if (!(err instanceof ApiError)) return "No hubo conexión con el servicio. Revisa tu internet e intenta de nuevo.";
  switch (err.status) {
    case 400:
      return err.errores?.econtrato?.[0] ?? "El archivo no es válido. Debe ser un PDF de máximo 5 MB.";
    case 401:
      return "Tu sesión venció. Vuelve a iniciar sesión e intenta de nuevo.";
    case 403:
      return "No tienes permiso para esta acción con el econtrato.";
    case 404:
      return err.errores?.econtrato?.[0] ?? "No encontramos esa habilitación o su econtrato. Actualiza la lista.";
    case 409:
      return "Otra persona cambió esta habilitación al mismo tiempo. Actualiza la lista e intenta de nuevo.";
    case 415:
      return "El servicio no aceptó el formato del envío. Usa un archivo PDF.";
    case 503:
      return "El almacén de archivos no responde y no se guardó nada. Intenta de nuevo en unos minutos.";
    default:
      return "No se pudo completar la acción con el econtrato. Intenta de nuevo.";
  }
}
