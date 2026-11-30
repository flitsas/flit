"use client";

import { buttonClass } from "@flit/ui/Button";
import { useEffect, useState } from "react";
import { Modal } from "@/components/atom/Modal";
import { fetchMandateSignerSignatureImage } from "@/lib/api/admin-mandate-signers";
import type { MandateSigner } from "@/lib/api/admin-mandate-signers";
import { ApiError } from "@/lib/api/types";
import {
  etiquetaTipoFirma,
  tipoDeFirmaMandatario,
  type TipoFirmaMandatario,
} from "@/lib/plataforma/mandatario-firma";

import { formatFechaCalendario } from "@/lib/format/date";
export function MandatarioFirmaPreviewDialog({

  signer,
  officeId,
  onClose,
}: {
  signer: MandateSigner;
  officeId: string;
  onClose: () => void;
}) {
  const tipo = tipoDeFirmaMandatario(signer);

  return (
    <Modal
      open
      onClose={onClose}
      icono="firma"
      title={`Firma de ${signer.fullName}`}
      description="Cómo se verá en el contrato de mandato"
      size="md"
    >
      <dl className="grid grid-cols-1 gap-3 text-xs">
        <Field label="Tipo de firma" value={etiquetaTipoFirma(tipo)} />
        <Field label="Tipo de documento" value={signer.documentType?.trim() || "—"} />
        <Field label="Documento" value={signer.documentNumber?.trim() || "—"} />
        {signer.identityStatus === "valid" && signer.identityValidUntil ? (
          <Field
            label="Identidad vigente hasta"
            value={formatFechaCalendario(signer.identityValidUntil)}
          />
        ) : null}
      </dl>

      <div className="mt-4" data-testid="ot-mandatos-firma-preview-image">
        {signer.signatureVaultId ? (
          <MandatarioFirmaPreviewImage
            key={`${signer.id}-${signer.signatureVaultId}`}
            officeId={officeId}
            signerId={signer.id}
            signerName={signer.fullName}
          />
        ) : null}
      </div>

      <p className="mt-4 text-xs leading-relaxed text-muted-foreground" data-testid="ot-mandatos-firma-preview-body">
        {textoPreview(tipo)}
      </p>
      <div className="mt-5 flex justify-end">
        <button
          type="button"
          onClick={onClose}
          className={buttonClass()}
        >
          Cerrar
        </button>
      </div>
    </Modal>
  );
}

function textoPreview(tipo: TipoFirmaMandatario): string {
  switch (tipo) {
    case "baul":
      return "El contrato estampa la imagen de la firma custodiada en el baúl.";
    case "identidad":
      return "El contrato estampa el sello de la validación de identidad vigente.";
    case "identidad_pendiente":
      return "La validación de identidad está en curso. Cuando quede vigente, el contrato estampará el sello.";
    case "identidad_vencida":
      return "La identidad venció con el rango de vigencia. Amplía el rango para que el contrato vuelva a estampar el sello; mientras tanto el recuadro del mandatario queda en blanco (Sin firmar).";
    case "identidad_sin_validar":
      return "La persona aún no completa su validación de identidad. Hasta entonces el recuadro del mandatario queda en blanco (Sin firmar).";
    default:
      return "No hay medio de firma. El recuadro del mandatario queda en blanco (Sin firmar).";
  }
}

function MandatarioFirmaPreviewImage({
  officeId,
  signerId,
  signerName,
}: {
  officeId: string;
  signerId: string;
  signerName: string;
}) {
  const [imageUrl, setImageUrl] = useState<string | null>(null);
  const [imageStatus, setImageStatus] = useState<"loading" | "ready" | "empty" | "error">("loading");
  const [imageError, setImageError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    let objectUrl: string | null = null;

    void fetchMandateSignerSignatureImage(officeId, signerId)
      .then((blob) => {
        if (cancelled) return;
        objectUrl = URL.createObjectURL(blob);
        setImageUrl(objectUrl);
        setImageStatus("ready");
      })
      .catch((err: unknown) => {
        if (cancelled) return;
        if (err instanceof ApiError && err.status === 404) {
          setImageStatus("empty");
          return;
        }
        setImageError(err instanceof ApiError ? err.message : "No se pudo cargar la imagen de la firma.");
        setImageStatus("error");
      });

    return () => {
      cancelled = true;
      if (objectUrl) URL.revokeObjectURL(objectUrl);
    };
  }, [officeId, signerId]);

  if (imageStatus === "loading") {
    return <p className="text-xs text-muted-foreground">Cargando imagen de la firma…</p>;
  }
  if (imageStatus === "error") {
    return <p className="text-xs text-destructive">{imageError}</p>;
  }
  if (imageStatus === "empty") {
    return (
      <p className="text-xs text-muted-foreground">No hay imagen custodiada para este mandatario.</p>
    );
  }
  if (imageStatus === "ready" && imageUrl) {
    return (
      // PNG del baúl: no es HTML de usuario.
      // eslint-disable-next-line @next/next/no-img-element
      <img
        src={imageUrl}
        alt={`Firma de ${signerName}`}
        className="max-h-40 w-auto max-w-full rounded-lg border border-border bg-white p-3"
      />
    );
  }
  return null;
}

function Field({ label, value }: { label: string; value: string }) {
  return (
    <div>
      <dt className="font-semibold text-muted-foreground">{label}</dt>
      <dd className="mt-0.5 text-foreground">{value}</dd>
    </div>
  );
}
