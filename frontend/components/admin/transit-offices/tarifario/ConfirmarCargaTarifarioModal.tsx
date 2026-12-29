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
import { contar } from "./columnas-tarifario";

/** Con estos códigos el lote ya no se puede confirmar: reintentar no sirve. */
const DEFINITIVOS = new Set([
  "lote_obsoleto",
  "conflicto_concurrencia",
  "importacion_no_pendiente",
  "importacion_no_encontrada",
]);

export function ConfirmarCargaTarifarioModal({
  transitOfficeId,
  anio,
  lote,
  onClose,
  onConfirmado,
  onBloqueado,
}: {
  transitOfficeId: string;
  anio: number;
  lote: OtTariffImport;
  onClose: () => void;
  onConfirmado: () => void;
  onBloqueado: (motivo: string) => void;
}) {
  const idError = useId();
  const [enviando, setEnviando] = useState(false);
  const [error, setError] = useState<{ mensaje: string; definitivo: boolean } | null>(null);
  const errorRef = useRef<HTMLDivElement>(null);

  // El botón que tenía el foco pudo desaparecer con el error: el foco se queda dentro del diálogo.
  useEffect(() => {
    if (error) errorRef.current?.focus();
  }, [error]);

  async function confirmar() {
    setEnviando(true);
    setError(null);
    try {
      await confirmarTarifario(transitOfficeId, anio, lote.id);
      onConfirmado();
    } catch (err) {
      const mensaje = mensajeErrorTarifario(err, "No se pudo confirmar la carga. Inténtalo de nuevo.");
      const definitivo = DEFINITIVOS.has(codigoError(err) ?? "");
      setError({ mensaje, definitivo });
      setEnviando(false);
      if (definitivo) onBloqueado(mensaje);
    }
  }

  const { rowCount: n, insertedCount, updatedCount, retiredCount } = lote;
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
          {!error?.definitivo && (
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
        {error && (
          <div ref={errorRef} role="group" aria-labelledby={idError} tabIndex={-1} className="outline-none">
            <InlineAlert id={idError} tone="error" vivo={false}>
              {error.mensaje}
            </InlineAlert>
          </div>
        )}
      </div>
    </Modal>
  );
}
