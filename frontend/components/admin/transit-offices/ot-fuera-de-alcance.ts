import { ApiError } from "@/lib/api/types";

/** HU #14968 — texto único de «sin alcance» (pantalla, toast y resumen de masivas). */
export const OT_SIN_ALCANCE_TEXTO =
  "No tienes alcance sobre este trámite: el cliente no está en tu asignación.";

/** Código del 403 que el backend devuelve cuando el cliente del trámite no está en el alcance del usuario OT. */
export const OT_PROCEDURE_OUT_OF_SCOPE = "OT_PROCEDURE_OUT_OF_SCOPE";

/**
 * ¿El error es el 403 `OT_PROCEDURE_OUT_OF_SCOPE`? Fail-closed: un 403 con otro código, un 404, un
 * 5xx o un error de red NO cuentan como «sin alcance».
 */
export function esFueraDeAlcanceOt(err: unknown): boolean {
  if (!(err instanceof ApiError) || err.status !== 403) return false;
  const body = err.body as { error?: unknown } | null | undefined;
  return body?.error === OT_PROCEDURE_OUT_OF_SCOPE;
}
