// HU #15270 (Épica #15144) — mandatario creado por el organismo, visto por la compañía. Prevalece sobre
// el propio (ADR-0105): en ese organismo la compañía no puede crear ni agregar otro.
import { ApiError } from "@/lib/api/types";

export const MANDATARIO_DEL_ORGANISMO_EXISTENTE = "mandatario_del_organismo_existente";

/** Aviso de prevalencia de un organismo. Con el Mandatario de FLIT firmando, no se dice que prevalece otro. */
export function avisoPrevaleceOrganismo(nombreOrganismo: string, firmaFlit = false): string {
  if (firmaFlit) {
    return `Para ${nombreOrganismo} ya hay un mandatario del organismo, así que la compañía no puede configurar otro. Allí firma el Mandatario de FLIT.`;
  }
  return `Para ${nombreOrganismo} ya hay un mandatario. Prevalece el del organismo, así que la compañía no puede configurar otro.`;
}

/** Mensaje del 409 `mandatario_del_organismo_existente`, o `null` si el error es otro. */
export function mensajeConflictoOrganismo(error: unknown): string | null {
  if (!(error instanceof ApiError) || error.status !== 409) return null;
  const body = error.body as
    | { code?: string; transitOffices?: { name?: string }[] }
    | null
    | undefined;
  if (body?.code !== MANDATARIO_DEL_ORGANISMO_EXISTENTE) return null;
  const avisos = (body.transitOffices ?? [])
    .map((o) => o.name)
    .filter((n): n is string => !!n)
    .map((n) => avisoPrevaleceOrganismo(n));
  return avisos.length > 0
    ? avisos.join(" ")
    : "El organismo ya tiene un mandatario para esta compañía. Prevalece el del organismo, así que la compañía no puede configurar otro.";
}
