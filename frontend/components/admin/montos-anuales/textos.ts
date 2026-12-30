import { codigoError } from "@/lib/api/admin-ot-tarifario";
import { ApiError } from "@/lib/api/types";

/** Texto de un error del servidor y lo que se puede hacer con él. */
export interface AvisoError {
  texto: string;
  /** Segunda frase del aviso. */
  nota?: string;
  /** Los datos en pantalla quedaron viejos: hay que recargar antes de volver a guardar. */
  recargar?: boolean;
  /** Reintentar la lectura no sirve. */
  sinReintento?: boolean;
  /** El año ya no existe: hay que volver a leer la lista de años. */
  releerAnios?: boolean;
}

export const plural = (n: number, singular: string, varios: string): string => (n === 1 ? singular : varios);

const ACTOR = "No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo.";
const SESION = "Tu sesión expiró. Vuelve a iniciar sesión.";

const COMUNES = new Map<string, AvisoError>([
  ["anio_no_encontrado", { texto: "Ese año tarifario ya no existe. Elige otro.", releerAnios: true, sinReintento: true }],
  ["anio_invalido", { texto: "El año tarifario no es válido.", sinReintento: true }],
  ["sin_cambios", { texto: "No hay cambios por guardar." }],
]);

/** Traduce un error por su código; si no se conoce, por permiso o sesión; si no, `generico`. */
export function describirError(
  err: unknown,
  { propios, sinPermiso, generico }: { propios?: ReadonlyMap<string, AvisoError>; sinPermiso: string; generico: string },
): AvisoError {
  const codigo = codigoError(err) ?? "";
  const estado = err instanceof ApiError ? err.status : 0;
  if (estado === 401) return { texto: codigo === "actor_requerido" ? ACTOR : SESION };
  if (estado === 403) return { texto: sinPermiso };
  return propios?.get(codigo) ?? COMUNES.get(codigo) ?? { texto: generico };
}
