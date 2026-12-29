"use client";

import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { Modal } from "@/components/atom/Modal";
import { COPY_BAJA } from "./clases-tarifario-ui";

export function ConfirmarEstadoModal({
  modo,
  tipo,
  busy,
  error,
  onClose,
  onConfirm,
}: {
  modo: "desactivar" | "reactivar";
  tipo: "clase" | "mapeo";
  busy: boolean;
  error?: string | null;
  onClose: () => void;
  onConfirm: () => void;
}) {
  const desactivar = modo === "desactivar";
  const title = desactivar
    ? tipo === "clase"
      ? "Desactivar clase"
      : "Desactivar mapeo"
    : tipo === "clase"
      ? "Reactivar clase"
      : "Reactivar mapeo";

  return (
    <Modal
      open
      onClose={onClose}
      busy={busy}
      title={title}
      description={desactivar ? COPY_BAJA : "La clase o el mapa volverá a usarse en la cotización."}
      size="md"
      footer={
        <div className="flex justify-end gap-2">
          <Button variant="secondary" onClick={onClose} disabled={busy}>
            Cancelar
          </Button>
          <Button
            variant={desactivar ? "alerta" : "primary"}
            onClick={onConfirm}
            cargando={busy}
          >
            {desactivar ? "Desactivar" : "Reactivar"}
          </Button>
        </div>
      }
    >
      {error ? <InlineAlert tone="error">{error}</InlineAlert> : null}
    </Modal>
  );
}
