// HU #15266 — qué se dice de la firma del Mandatario de FLIT en las vistas de solo lectura.
import type { FlitFirmante } from "@/lib/api/flit-mandatario-lectura";

export function describirFirmaFlit(identityApproved: boolean, signer: FlitFirmante): string {
  if (signer.status === "not_applicable") {
    return "Mandato institucional o abierto: el Mandatario de FLIT no lo reemplaza.";
  }
  if (signer.isFlit && identityApproved) return "Firma el Mandatario de FLIT.";
  const actual =
    signer.status === "resolved" && signer.fullName
      ? `Sigue firmando ${signer.fullName}.`
      : signer.status === "selection_required"
        ? "El firmante se elige al aprobar."
        : "Hoy no hay quién firme.";
  return `Aún no firma. ${actual}`;
}
