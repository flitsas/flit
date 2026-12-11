import { hasPermission, isSuperAdmin, type JwtPayload } from '@/lib/auth/jwt';

/**
 * Épica #14676 · HU 5.1 — la carga masiva de documentos NO crea permiso: reutiliza el que habilita
 * adjuntar documentos a un trámite. Hoy `POST /api/v1/tramites/instances/{id}/attachments` no tiene
 * slug propio; lo cubre el permiso de crear/editar trámites (`tramites.create` y sus equivalentes por
 * familia, HU #13663). Es el ÚNICO punto del frontend que lo decide: si el backend publica un slug
 * específico, se cambia aquí.
 *
 * Solo decide qué se muestra; la autorización real la hace la API.
 */
export const PERMISOS_ADJUNTAR_DOCUMENTOS: readonly string[] = [
  'tramites.create',
  'matriculas.create',
  'traspasos.create',
  'otros-tramites.create',
];

export function canCargarDocumentosMasivo(payload: JwtPayload | null): boolean {
  return isSuperAdmin(payload) || PERMISOS_ADJUNTAR_DOCUMENTOS.some((slug) => hasPermission(payload, slug));
}
