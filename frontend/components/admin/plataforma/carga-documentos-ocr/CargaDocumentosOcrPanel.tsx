"use client";

import { useCallback, useEffect, useId, useState } from "react";
import { Interruptor } from "@flit/ui/Interruptor";
import { VehicleLoader } from "@flit/ui/Loader";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { useToast } from "@/components/admin/Toast";
import {
  cargaDocumentosOcrErrorMessage,
  getCargaDocumentosOcr,
  type CargaDocumentosOcrSettings,
} from "@/lib/api/admin-carga-documentos-ocr";
import { formatFechaHora } from "@/lib/format/date";
import { CargaDocumentosOcrModal, type CambioOcr } from "./CargaDocumentosOcrModal";

type Estado = "loading" | "error" | "ready";

const botonSecundarioCls =
  "min-h-11 rounded-full border border-border px-4 py-2 text-xs font-semibold text-flit-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand";

/**
 * Plataforma → Carga masiva (OCR) (HU #15010): el interruptor «Lectura OCR en la carga masiva» y el
 * «Tamaño máximo del zip». Cada cambio pasa por un modal con motivo obligatorio; el interruptor solo se
 * mueve cuando el servidor confirma, así un fallo lo deja en su valor anterior. Cuatro estados: cargando
 * (Cargador del carrito), error con reintento, y lleno con los valores (nunca vacío: siempre hay valor
 * por defecto, encendido y 200 MB).
 */
export function CargaDocumentosOcrPanel() {
  const toast = useToast();
  const uid = useId();
  const [estado, setEstado] = useState<Estado>("loading");
  const [datos, setDatos] = useState<CargaDocumentosOcrSettings | null>(null);
  const [mensajeError, setMensajeError] = useState("");
  const [cambio, setCambio] = useState<CambioOcr | null>(null);

  const cargar = useCallback(async (signal?: AbortSignal) => {
    setEstado("loading");
    try {
      const data = await getCargaDocumentosOcr(signal);
      if (signal?.aborted) return;
      setDatos(data);
      setEstado("ready");
    } catch (err) {
      if (signal?.aborted || (err instanceof DOMException && err.name === "AbortError")) return;
      setMensajeError(cargaDocumentosOcrErrorMessage(err, "No se pudo cargar la configuración."));
      setEstado("error");
    }
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga inicial vía API (mismo patrón que Contingencia RUNT)
    void cargar(controller.signal);
    return () => controller.abort();
  }, [cargar]);

  if (estado === "loading") {
    return (
      <div className="py-16" data-testid="carga-ocr-loading">
        <VehicleLoader label="Cargando configuración…" />
      </div>
    );
  }

  if (estado === "error" || !datos) {
    return (
      <InlineAlert
        tone="error"
        title="No se pudo cargar la configuración"
        action={
          <button type="button" onClick={() => void cargar()} className="min-h-11 text-xs font-semibold underline">
            Reintentar
          </button>
        }
      >
        {mensajeError}
      </InlineAlert>
    );
  }

  const ocrId = `${uid}-ocr`;
  const zipId = `${uid}-zip`;

  return (
    <>
      <section
        aria-label="Configuración de la carga masiva"
        className="flex flex-col divide-y divide-border rounded-2xl border border-border bg-card"
      >
        <div className="flex flex-wrap items-center justify-between gap-4 p-5">
          <div className="flex max-w-2xl flex-col gap-1">
            <h2 id={`${ocrId}-label`} className="text-sm font-semibold text-flit-primary">
              Lectura OCR en la carga masiva
            </h2>
            <p id={`${ocrId}-desc`} className="text-sm text-muted-foreground" data-testid="carga-ocr-ayuda">
              {datos.habilitado
                ? "Encendida: cada archivo se valida y se extraen sus datos."
                : "Apagada: los archivos se cargan sin OCR y el tipo sale del nombre o del selector."}{" "}
              No cambia el OCR dentro del trámite.
            </p>
          </div>
          <div className="flex items-center gap-3">
            <span className="text-xs font-semibold text-flit-primary" aria-hidden="true">
              {datos.habilitado ? "Encendida" : "Apagada"}
            </span>
            <Interruptor
              checked={datos.habilitado}
              onChange={(v) => setCambio({ tipo: "ocr", habilitado: v })}
              aria-labelledby={`${ocrId}-label`}
              aria-describedby={`${ocrId}-desc`}
              className="min-h-11"
            />
          </div>
        </div>

        <div className="flex flex-wrap items-center justify-between gap-4 p-5">
          <div className="flex max-w-2xl flex-col gap-1">
            <h2 id={`${zipId}-label`} className="text-sm font-semibold text-flit-primary">
              Tamaño máximo del zip
            </h2>
            <p id={`${zipId}-desc`} className="text-sm text-muted-foreground">
              Se aplica a los lotes nuevos. Entre 20 MB y 1 GB (1024 MB).
            </p>
          </div>
          <div className="flex items-center gap-3">
            <span className="text-sm font-semibold text-flit-primary" data-testid="carga-ocr-zip-valor">
              {datos.maxZipMb} MB
            </span>
            <button
              type="button"
              onClick={() => setCambio({ tipo: "zip", maxZipMb: datos.maxZipMb })}
              className={botonSecundarioCls}
              aria-label="Cambiar el tamaño máximo del zip"
            >
              Cambiar
            </button>
          </div>
        </div>

        <p className="p-5 text-xs text-muted-foreground" data-testid="carga-ocr-auditoria">
          {datos.actualizadoEn
            ? `Último cambio: ${datos.actualizadoPorNombre ?? "—"} · ${formatFechaHora(datos.actualizadoEn)} · Motivo: ${datos.motivo ?? "—"}`
            : "Sin cambios registrados: se usan los valores por defecto."}
        </p>
      </section>

      <CargaDocumentosOcrModal
        cambio={cambio}
        onClose={() => setCambio(null)}
        onSaved={(saved) => {
          setDatos(saved);
          toast.show(
            cambio?.tipo === "zip"
              ? `Tamaño máximo del zip: ${saved.maxZipMb} MB`
              : saved.habilitado
                ? "Lectura OCR encendida"
                : "Lectura OCR apagada",
            "success",
          );
          setCambio(null);
        }}
      />
    </>
  );
}
