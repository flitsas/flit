"use client";

import { useEffect, useId, useState } from "react";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { Modal } from "@/components/atom/Modal";
import {
  CARGA_OCR_MOTIVO_MAX,
  CARGA_OCR_ZIP_MAX_MB,
  CARGA_OCR_ZIP_MIN_MB,
  cargaDocumentosOcrErrorMessage,
  putCargaDocumentosOcr,
  type CargaDocumentosOcrSettings,
} from "@/lib/api/admin-carga-documentos-ocr";

export type CambioOcr = { tipo: "ocr"; habilitado: boolean } | { tipo: "zip"; maxZipMb: number };

const campoCls =
  "w-full min-h-11 rounded-xl border bg-card px-3 py-2 text-sm text-flit-primary outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:opacity-50";
const botonPrimarioCls =
  "min-h-11 rounded-full bg-[image:var(--gradient-action)] px-4 py-2 text-xs font-semibold text-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2 disabled:opacity-50";
const botonSecundarioCls =
  "min-h-11 rounded-full border border-border px-4 py-2 text-xs font-semibold text-flit-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:opacity-50";

/**
 * Modal normal con motivo obligatorio para encender/apagar el OCR o cambiar el tamaño del zip (HU #15010).
 * Si el PUT falla, el modal sigue abierto con el mensaje exacto y se puede reintentar; el valor mostrado
 * en la pantalla no cambia hasta que el servidor confirma.
 */
export function CargaDocumentosOcrModal({
  cambio,
  onClose,
  onSaved,
}: {
  cambio: CambioOcr | null;
  onClose: () => void;
  onSaved: (saved: CargaDocumentosOcrSettings) => void;
}) {
  const uid = useId();
  const [zip, setZip] = useState("");
  const [reason, setReason] = useState("");
  const [tocado, setTocado] = useState(false);
  const [guardando, setGuardando] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const clave = cambio ? (cambio.tipo === "zip" ? "zip" : `ocr-${cambio.habilitado}`) : null;
  useEffect(() => {
    /* eslint-disable react-hooks/set-state-in-effect -- reinicio del borrador al abrir el modal */
    setZip(cambio?.tipo === "zip" ? String(cambio.maxZipMb) : "");
    setReason("");
    setTocado(false);
    setGuardando(false);
    setError(null);
    /* eslint-enable react-hooks/set-state-in-effect */
    // eslint-disable-next-line react-hooks/exhaustive-deps -- solo al abrir o cambiar de acción
  }, [clave]);

  if (!cambio) return null;

  const motivo = reason.trim();
  const sinMotivo = motivo === "";
  const zipNum = Number(zip);
  const zipFueraDeRango =
    cambio.tipo === "zip" &&
    (zip.trim() === "" || !Number.isInteger(zipNum) || zipNum < CARGA_OCR_ZIP_MIN_MB || zipNum > CARGA_OCR_ZIP_MAX_MB);
  const zipId = `${uid}-zip`;
  const reasonId = `${uid}-reason`;

  const titulo =
    cambio.tipo === "zip"
      ? "Tamaño máximo del zip"
      : cambio.habilitado
        ? "Encender la lectura OCR"
        : "Apagar la lectura OCR";
  const descripcion =
    cambio.tipo === "zip"
      ? "Define el tamaño y explica por qué."
      : cambio.habilitado
        ? "Los lotes nuevos volverán a leer cada archivo con OCR."
        : "Los lotes nuevos se cargarán sin OCR. El OCR dentro del trámite no cambia.";

  const guardar = async () => {
    setTocado(true);
    if (sinMotivo || zipFueraDeRango) return;
    setGuardando(true);
    setError(null);
    try {
      const saved = await putCargaDocumentosOcr(
        cambio.tipo === "zip" ? { maxZipMb: zipNum, motivo } : { habilitado: cambio.habilitado, motivo },
      );
      onSaved(saved);
    } catch (err) {
      setError(cargaDocumentosOcrErrorMessage(err, "No se pudo guardar el cambio. Intenta de nuevo."));
    } finally {
      setGuardando(false);
    }
  };

  return (
    <Modal open onClose={onClose} busy={guardando} icono="ajustes" title={titulo} description={descripcion} size="md">
      <form
        className="flex flex-col gap-4"
        noValidate
        onSubmit={(e) => {
          e.preventDefault();
          void guardar();
        }}
      >
        {error ? (
          <InlineAlert tone="error" title="No se pudo guardar">
            {error}
          </InlineAlert>
        ) : null}

        {cambio.tipo === "zip" ? (
          <div className="flex flex-col gap-1">
            <label htmlFor={zipId} className="text-xs font-semibold text-flit-primary">
              Tamaño máximo (MB)
            </label>
            <input
              id={zipId}
              type="number"
              inputMode="numeric"
              min={CARGA_OCR_ZIP_MIN_MB}
              max={CARGA_OCR_ZIP_MAX_MB}
              step={1}
              value={zip}
              onChange={(e) => setZip(e.target.value)}
              onBlur={() => setTocado(true)}
              aria-invalid={tocado && zipFueraDeRango ? true : undefined}
              aria-describedby={`${zipId}-hint`}
              className={`${campoCls} ${tocado && zipFueraDeRango ? "border-destructive" : "border-border"}`}
            />
            <p
              id={`${zipId}-hint`}
              className={`text-xs leading-snug ${tocado && zipFueraDeRango ? "font-semibold text-destructive" : "text-muted-foreground"}`}
            >
              {tocado && zipFueraDeRango
                ? `Escribe un número entero entre ${CARGA_OCR_ZIP_MIN_MB} y ${CARGA_OCR_ZIP_MAX_MB} MB.`
                : `Entre ${CARGA_OCR_ZIP_MIN_MB} y ${CARGA_OCR_ZIP_MAX_MB} MB.`}
            </p>
          </div>
        ) : null}

        <div className="flex flex-col gap-1">
          <label htmlFor={reasonId} className="text-xs font-semibold text-flit-primary">
            Motivo (obligatorio)
          </label>
          <textarea
            id={reasonId}
            value={reason}
            onChange={(e) => setReason(e.target.value)}
            onBlur={() => setTocado(true)}
            maxLength={CARGA_OCR_MOTIVO_MAX}
            rows={3}
            required
            aria-required="true"
            aria-invalid={tocado && sinMotivo ? true : undefined}
            aria-describedby={`${reasonId}-hint ${reasonId}-privacy`}
            className={`${campoCls} ${tocado && sinMotivo ? "border-destructive" : "border-border"}`}
          />
          <p
            id={`${reasonId}-hint`}
            className={`flex justify-between gap-2 text-xs leading-snug ${
              tocado && sinMotivo ? "font-semibold text-destructive" : "text-muted-foreground"
            }`}
          >
            <span>{sinMotivo ? "El motivo es obligatorio." : "Queda registrado con tu nombre y la fecha."}</span>
            <span>
              {reason.length}/{CARGA_OCR_MOTIVO_MAX}
            </span>
          </p>
          <p id={`${reasonId}-privacy`} className="text-xs leading-snug text-muted-foreground">
            No incluyas datos personales.
          </p>
        </div>

        <div className="flex flex-wrap justify-end gap-2">
          <button type="button" onClick={onClose} disabled={guardando} className={botonSecundarioCls}>
            Cancelar
          </button>
          <button type="submit" disabled={sinMotivo || guardando} className={botonPrimarioCls}>
            {guardando ? "Guardando…" : "Guardar"}
          </button>
        </div>
      </form>
    </Modal>
  );
}
