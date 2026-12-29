import type { FlitMandateSigner } from "@/lib/api/admin-flit-mandate-signers";
import { formatFechaCalendario } from "@/lib/format/date";

export function vigenciaFlit(
  signer: Pick<FlitMandateSigner, "validityKind" | "validFrom" | "validTo">,
): string {
  return signer.validityKind === "range"
    ? `${formatFechaCalendario(signer.validFrom)} a ${formatFechaCalendario(signer.validTo)}`
    : "Fija";
}
