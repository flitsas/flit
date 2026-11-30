"use client";

// HU #14789 (Feature #14787) — etiqueta de la validación de identidad del mandatario para las listas
// (organismo y compañía): estado + caption con la fecha de vigencia / vencimiento del rango.

import { StatusBadge } from "@/components/atom/StatusBadge";
import type { MandateSigner } from "@/lib/api/admin-mandate-signers";
import { presentarValidacion } from "@/lib/plataforma/mandatario-validacion";

export function MandatarioValidacionEtiqueta({
  signer,
}: {
  signer: Pick<MandateSigner, "identityStatus" | "identityValidUntil">;
}) {
  const vista = presentarValidacion(signer.identityStatus, signer.identityValidUntil);
  // En la lista: aprobada → «Válida hasta…» con rango o «La persona validó su identidad.» con vigencia fija (épica
  // #12975); vencida → «Venció el…». El resto de estados queda como estaba (solo la etiqueta).
  const caption =
    vista.estado === "valid" || (vista.estado === "identity_expired" && signer.identityValidUntil)
      ? vista.detalle
      : null;
  return (
    <div className="flex flex-col items-start gap-1">
      <StatusBadge tone={vista.tone} label={vista.texto} ariaLabel={`Validación: ${vista.texto}`} />
      {caption ? (
        <span
          className="text-xs leading-tight text-muted-foreground"
          data-testid="mandatario-validacion-caption"
        >
          {caption}
        </span>
      ) : null}
    </div>
  );
}
