import { hasPermission, isSuperAdmin, type JwtPayload } from '@/lib/auth/jwt';

/**
 * Épica #14676 · HU 5.1 — la carga masiva de documentos NO crea permiso. Usa el mismo que exige el
 * backend (`POST /api/v1/tramites/carga-documentos/faltantes`, HU #14993) y el resto de Trámites:
 * `tramites.create` (los permisos por familia de la HU #13663 son un filtro adicional, no lo sustituyen).
 * Es el ÚNICO punto del frontend que lo decide.
 *
 * Solo decide qué se muestra; la autorización real la hace la API.
 */
export const PERMISOS_ADJUNTAR_DOCUMENTOS: readonly string[] = ['tramites.create'];

export function canCargarDocumentosMasivo(payload: JwtPayload | null): boolean {
  return isSuperAdmin(payload) || PERMISOS_ADJUNTAR_DOCUMENTOS.some((slug) => hasPermission(payload, slug));
}
