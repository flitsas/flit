// HU #15270 (Épica #15144) — mandatario creado por el organismo, visto por la compañía. Prevalece sobre
// el propio (ADR-0105): en ese organismo la compañía no puede crear ni agregar otro.
import type { OrganismSigningNotice } from "@/lib/api/admin-mandate-signers";
import { ApiError } from "@/lib/api/types";

export const MANDATARIO_DEL_ORGANISMO_EXISTENTE = "mandatario_del_organismo_existente";

const MOTIVOS_SIN_FIRMA: Record<string, string> = {
  baul_sin_firma_vigente: "su firma guardada no está vigente",
  sin_validacion_aprobada: "no tiene una validación de identidad aprobada",
  mandatario_fuera_de_vigencia: "está fuera de su vigencia",
  mandatario_inactivo: "está inactivo",
  firma_fisica_sin_migrar: "firma a mano y aún no tiene su firma registrada",
  mandatario_eliminado: "fue eliminado",
};

/** Por qué en ese organismo no firma el mandatario del organismo, y quién firma. */
export function explicarFirmaOrganismo(signing: OrganismSigningNotice): string {
  if (signing.status === "not_applicable") {
    return "El mandato es institucional o abierto: no lo firma una persona.";
  }
  if (signing.isFlit) {
    return `No firma aquí: tu compañía tiene asignado el Mandatario de FLIT, ${signing.signerName}.`;
  }
  const causa = signing.reason
    ? `No firma porque ${MOTIVOS_SIN_FIRMA[signing.reason] ?? "no puede firmar hoy"}. `
    : "";
  if (signing.status === "resolved" && signing.signerName) {
    return `${causa}En este organismo firma ${signing.signerName}.`;
  }
  return signing.status === "selection_required"
    ? `${causa}El firmante se elige al aprobar.`
    : `${causa}Hoy no hay quién firme en este organismo.`;
}

/** Aviso de prevalencia de un organismo. Con el Mandatario de FLIT firmando, no se dice que prevalece otro. */
export function avisoPrevaleceOrganismo(nombreOrganismo: string, firmaFlit = false, firmaOtro = false): string {
  if (firmaFlit) {
    return `Para ${nombreOrganismo} ya hay un mandatario del organismo, así que la compañía no puede configurar otro. Allí firma el Mandatario de FLIT.`;
  }
  if (firmaOtro) {
    return `Para ${nombreOrganismo} ya hay un mandatario del organismo, así que la compañía no puede configurar otro. En su fila verás quién firma y por qué.`;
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
