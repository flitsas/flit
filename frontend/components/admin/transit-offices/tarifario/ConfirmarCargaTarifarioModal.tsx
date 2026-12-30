"use client";

import { useEffect, useId, useRef, useState } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { Modal } from "@/components/atom/Modal";
import {
  codigoError,
  confirmarTarifario,
  mensajeErrorTarifario,
  type OtTariffImport,
} from "@/lib/api/admin-ot-tarifario";
import { cambioDeMarca } from "./AvisosPreviewTarifario";
import { resumenCambiosManuales } from "./CambiosManualesPreview";
import { contar } from "./columnas-tarifario";

/** Con estos códigos el lote ya no se puede confirmar: reintentar no sirve. */
const DEFINITIVOS = new Set([
  "lote_obsoleto",
  "conflicto_concurrencia",
  "importacion_no_pendiente",
  "importacion_no_encontrada",
  "importacion_reemplazada",
]);

export function ConfirmarCargaTarifarioModal({
  transitOfficeId,
  anio,
  lote,
  bloqueo,
  onClose,
  onConfirmado,
  onBloqueado,
}: {
  transitOfficeId: string;
  anio: number;
  lote: OtTariffImport;
  /** Motivo por el que el lote ya no se puede confirmar; el mismo de la vista previa. */
  bloqueo: string | null;
  onClose: () => void;
  onConfirmado: () => void;
  onBloqueado: (motivo: string) => void;
}) {
  const idError = useId();
  const [enviando, setEnviando] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const aviso = bloqueo ?? error;
  const errorRef = useRef<HTMLDivElement>(null);

  // El botón que tenía el foco pudo desaparecer con el aviso: el foco se queda dentro del diálogo.
  useEffect(() => {
    if (aviso) errorRef.current?.focus();
  }, [aviso]);

  async function confirmar() {
    setEnviando(true);
    setError(null);
    try {
      await confirmarTarifario(transitOfficeId, anio, lote.id);
      onConfirmado();
    } catch (err) {
      const mensaje = mensajeErrorTarifario(err, "No se pudo confirmar la carga. Inténtalo de nuevo.");
      setEnviando(false);
      if (DEFINITIVOS.has(codigoError(err) ?? "")) onBloqueado(mensaje);
      else setError(mensaje);
    }
  }

  const { rowCount: n, insertedCount, updatedCount, retiredCount } = lote;
  const manuales = resumenCambiosManuales(lote);
  const marca = cambioDeMarca(lote);
  return (
    <Modal
      open
      onClose={onClose}
      busy={enviando}
      size="md"
      title="Confirmar carga del tarifario"
      footer={
        <div className="flex flex-wrap justify-end gap-2">
          <Button variant="secondary" onClick={onClose} disabled={enviando}>
            Cancelar
          </Button>
          {!bloqueo && (
            <Button cargando={enviando} onClick={() => void confirmar()}>
              Confirmar carga
            </Button>
          )}
        </div>
      }
    >
      <div className="flex flex-col gap-4 text-sm">
        <p>
          {`${n === 1 ? "Se publicará" : "Se publicarán"} ${contar(n, "fila", "filas")} como tarifario ${anio} de este organismo: ` +
            `${contar(insertedCount, "alta", "altas")}, ${contar(updatedCount, "actualización", "actualizaciones")} y ` +
            `${contar(retiredCount, "retiro", "retiros")}.`}
        </p>
        {(updatedCount > 0 || retiredCount > 0) && (
          <InlineAlert tone="warning" vivo={false}>
            {`El archivo reemplaza todo el tarifario vigente de ${anio}, también los valores corregidos a mano.`}
          </InlineAlert>
        )}
        {manuales && <p>{manuales}</p>}
        {marca && (
          <InlineAlert tone="warning" vivo={false}>
            {marca}
          </InlineAlert>
        )}
        {aviso && (
          <div
            ref={errorRef}
            role="group"
            aria-labelledby={idError}
            tabIndex={-1}
            className="focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--di-action)]"
          >
            <InlineAlert id={idError} tone="error" vivo={false}>
              {aviso}
            </InlineAlert>
          </div>
        )}
      </div>
    </Modal>
  );
}
