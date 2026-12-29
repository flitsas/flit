/** HU #15265 — textos de la asignación de compañías al Mandatario de FLIT. */
import type { FlitAssignmentPreview, FlitPreviewSigner } from "@/lib/api/admin-flit-mandate-signers";
import { ApiError } from "@/lib/api/types";
import { codigoDeError } from "./mandatario-flit";

export const VISTA_PREVIA_CAMBIO = "La vista previa cambió. Revisa la actualizada; no se guardó nada.";

export function textoFirmante(firmante: FlitPreviewSigner): string {
  if (firmante.status === "selection_required") return "Se elige en el trámite";
  if (firmante.status === "none") return "Sin mandatario";
  return firmante.fullName ?? "Sin firmante persona";
}

/** Mensaje previo a confirmar un reemplazo o un retiro: quién sale y quién queda. `null` al asignar. */
export function mensajeCambio(preview: FlitAssignmentPreview, mandatario: string): string | null {
  const compania = preview.companyName;
  if (preview.operation === "replace") {
    return (
      preview.warning ??
      `Se cambiará a ${preview.replaces?.fullName} por ${mandatario} como Mandatario de FLIT de ${compania}.`
    );
  }
  if (preview.operation !== "remove") return null;
  const quedan = [...new Set(preview.offices.filter((o) => o.replaced).map((o) => textoFirmante(o.next)))];
  const queda = quedan.length ? quedan.join(", ") : "la configuración anterior de cada organismo";
  return `${mandatario} dejará de firmar como Mandatario de FLIT de ${compania}. Quedará: ${queda}.`;
}

/** Aviso antes de guardar cuando la identidad del que entra no está aprobada. */
export function advertenciaIdentidad(preview: FlitAssignmentPreview, mandatario: string): string | null {
  if (preview.identityApproved || (preview.operation !== "assign" && preview.operation !== "replace")) return null;
  return `La validación de identidad de ${mandatario} no está aprobada: seguirá firmando el anterior hasta que valide.`;
}

export function avisoGuardado(preview: FlitAssignmentPreview, mandatario: string): string {
  const compania = preview.companyName;
  if (preview.operation === "remove") {
    return `Se quitó ${compania}. Vuelve a aplicar la configuración anterior.`;
  }
  if (preview.identityApproved) return `${mandatario} ya validó su identidad. No se envía otro enlace.`;
  const base =
    preview.identityStatus === "pending"
      ? `${compania} quedó asociada. No se envía otra validación de identidad.`
      : `${compania} quedó asociada. Reenvía la validación desde esta ficha.`;
  return `${base} Seguirá firmando el anterior hasta que ${mandatario} valide su identidad.`;
}

/** La vista previa vigente que trae el 409; `null` si no la trae. */
export function vistaPreviaDelConflicto(error: unknown): FlitAssignmentPreview | null {
  if (codigoDeError(error) !== "vista_previa_desactualizada") return null;
  return (error as ApiError & { body: { preview?: FlitAssignmentPreview } }).body.preview ?? null;
}

export function mensajeErrorAsignacion(error: unknown, respaldo: string): string {
  if (error instanceof ApiError) {
    if (error.status === 403) return "No tienes permiso para cambiar las compañías.";
    if (error.status === 404) return "El mandatario, la compañía o la asignación ya no existen. Actualiza la ficha.";
  }
  return respaldo;
}
