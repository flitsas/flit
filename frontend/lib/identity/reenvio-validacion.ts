import type { BiometricEstado } from '@/lib/api/types/procedure-runtime';

/**
 * Regla ÚNICA de «Reenviar» una validación de identidad. La usan el menú de Acciones de la lista y el botón
 * del detalle de la persona: así los dos hacen exactamente lo mismo (mismo modal, mismo endpoint, mismas
 * reglas) y no se pueden desfasar.
 */

/** HU #10944 (D10) — tope de reenvíos, seguido client-side (el contrato no lo expone). */
export const MAX_REENVIOS = 3;

/** Lo mínimo de una validación para decidir el reenvío (sirve a la fila de la lista y al detalle). */
export interface ValidacionReenviable {
  status: BiometricEstado;
  expired: boolean;
  /** `true` si la validación pertenece a un trámite (tiene `instanceId`). */
  esTramite: boolean;
}

/**
 * Cómo se reenvía:
 * - `standalone`: prevalidación sin trámite, mismo registro con enlace nuevo.
 * - `retry`: validación de trámite que terminó mal; se lanza una validación nueva para la parte.
 * - `admin`: validación de trámite pendiente; reenvío administrativo (mismo modal que el Dashboard).
 */
export type ModoReenvio = 'standalone' | 'retry' | 'admin';

/**
 * ¿El ESTADO admite reenvío? Solo no cuando la identidad ya está aprobada (no hay nada que capturar).
 * «En proceso» SÍ: reenviar invalida el enlace anterior y genera uno nuevo (decisión del PO, 2026-12-10),
 * que es lo que se necesita cuando el correo estaba mal o la persona perdió el enlace.
 *
 * Ojo: que el estado lo admita no significa que la acción esté habilitada — el tope/cooldown de reenvíos
 * también la deshabilita. Esos casos se muestran como opción deshabilitada CON motivo, no ocultándola.
 */
export function estadoAdmiteReenvio(v: Pick<ValidacionReenviable, 'status'>): boolean {
  return v.status !== 'aprobado';
}

/**
 * La validación terminó MAL y la persona se quedó sin forma de validarse: rechazada, expirada o con el
 * envío al proveedor agotado. Es el caso en el que un trámite se queda atascado si nadie vuelve a lanzar
 * la identidad, y por eso se ofrece reintentarla.
 */
export function esTerminalRecuperable(v: Pick<ValidacionReenviable, 'status' | 'expired'>): boolean {
  return v.status === 'rechazado' || v.status === 'expirado' || v.status === 'error_envio' || v.expired;
}

/**
 * Modo de reenvío que corresponde a la validación, o `null` si no aplica (ya aprobada, o trámite pendiente
 * sin el permiso administrativo).
 */
export function modoReenvio(v: ValidacionReenviable, canAdminReenviar: boolean): ModoReenvio | null {
  if (v.status === 'aprobado') return null;
  if (v.esTramite) {
    if (esTerminalRecuperable(v)) return 'retry';
    return canAdminReenviar ? 'admin' : null;
  }
  return estadoAdmiteReenvio(v) ? 'standalone' : null;
}

/** Rondas de envío de la validación según el SERVIDOR: la primera cuenta como 1 y cada reenvío suma una. */
export interface RondasEnvio {
  usadas: number;
  max: number;
  /** `false` cuando la validación nació sin límite. Si falta, el tope sí aplica. */
  limiteActivo?: boolean;
}

/**
 * Rondas de una fila, o `null` si el backend no las envió.
 * Lee la columna Rondas. Los intentos del enlace (`intentos`) no son rondas: un enlace nuevo
 * sigue en 0 intentos y ya va por la ronda 2.
 */
export function rondasDeFila(r: {
  rondas?: number;
  rondasMaximas?: number;
  limiteRondasActivo?: boolean;
  /** Se ignoran: son los intentos del enlace, no las rondas. */
  intentos?: number;
  maxIntentos?: number;
}): RondasEnvio | null {
  return typeof r.rondas === 'number' &&
    Number.isFinite(r.rondas) &&
    typeof r.rondasMaximas === 'number' &&
    Number.isFinite(r.rondasMaximas)
    ? { usadas: r.rondas, max: r.rondasMaximas, limiteActivo: r.limiteRondasActivo !== false }
    : null;
}

/**
 * Motivo por el que el reenvío standalone está bloqueado ahora mismo, o `null`. El tope sale de las rondas que
 * informa el servidor (las mismas que muestra la columna Rondas); solo si no vienen se usa el conteo de esta
 * sesión. La espera entre reenvíos sí se sigue en el navegador.
 */
export function motivoReenvioBloqueado(
  meta: { count: number; cooldownUntil: number | null } | undefined,
  now: number,
  rondas?: RondasEnvio | null,
): string | null {
  if (rondas) {
    if (rondas.limiteActivo !== false && rondas.usadas >= rondas.max) return `Ya usó los ${rondas.max} envíos.`;
  } else if (meta && meta.count >= MAX_REENVIOS) {
    return 'Se agotó el tope de 3 reenvíos.';
  }
  if (meta?.cooldownUntil && meta.cooldownUntil > now) {
    const minsLeft = Math.max(1, Math.ceil((meta.cooldownUntil - now) / 60_000));
    return `Disponible en ${minsLeft} min.`;
  }
  return null;
}
