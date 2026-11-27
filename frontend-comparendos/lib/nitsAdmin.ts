// Textos de la administración de NITs monitoreados de una empresa (HU #14768).
import { ApiError } from "@/lib/api";

export const TIPOS_DOCUMENTO_NIT = ["NIT", "CC", "CE", "TI", "PA", "CD", "RC", "CV"];

const MENSAJES: Record<string, string> = {
  YA_MONITOREADO: "Ese NIT ya está monitoreado en esta empresa.",
  DV_INVALIDO: "El dígito de verificación no es válido.",
  NIT_INVALIDO: "El NIT no es válido. Usa el formato 900.123.456-7.",
  TIPO_DOCUMENTO_INVALIDO: "El tipo de documento no es válido.",
  DOCUMENTO_INVALIDO: "El número de documento no es válido.",
  PRODUCTO_NO_HABILITADO: "La empresa no tiene Comparendos habilitado.",
};

/** Mensaje corto según el `code` que devuelve la API; sin código conocido, el mensaje del servidor. */
export function mensajeErrorNit(e: unknown, porDefecto: string): string {
  if (e instanceof ApiError && e.code && MENSAJES[e.code]) return MENSAJES[e.code];
  return e instanceof Error && e.message ? e.message : porDefecto;
}
