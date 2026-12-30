"use client";

import { useState } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { Modal } from "@/components/atom/Modal";
import { retirarCobroAdicional, type OtAdditionalCharge } from "@/lib/api/admin-ot-tarifario";
import { nombreCobro } from "./columnas-cobros";
import { errorCobro, type ErrorRegistro } from "./error-registro";

/** Confirma el retiro de un cobro adicional (HU #15318 AC2). */
export function RetirarCobroModal({
  transitOfficeId,
  anio,
  cobro,
  onClose,
  onRetirado,
  onError,
  onSinAcceso,
}: {
  transitOfficeId: string;
  anio: number;
  cobro: OtAdditionalCharge;
  /** Quien lo abre vuelve a leer los cobros si un error mostró que cambiaron. */
  onClose: () => void;
  onRetirado: () => void;
  /** El servidor rechazó el cambio. */
  onError: (err: unknown) => void;
  /** Se cerró después de que el servidor negara el permiso. */
  onSinAcceso: () => void;
}) {
  const [retirando, setRetirando] = useState(false);
  const [error, setError] = useState<ErrorRegistro | null>(null);
  const cerrar = error?.sinPermiso ? onSinAcceso : onClose;

  async function retirar() {
    setRetirando(true);
    setError(null);
    try {
      await retirarCobroAdicional(transitOfficeId, anio, cobro.id, cobro.rowVersion);
      onRetirado();
    } catch (err) {
      setRetirando(false);
      onError(err);
      setError(errorCobro(err, "No se pudo retirar el cobro. Inténtalo de nuevo."));
    }
  }

  return (
    <Modal
      open
      onClose={cerrar}
      busy={retirando}
      size="md"
      title="Retirar cobro adicional"
      description={nombreCobro(cobro)}
      footer={
        <div className="flex flex-col gap-3">
          {error && <InlineAlert tone="error">{error.mensaje}</InlineAlert>}
          <div className="flex flex-wrap justify-end gap-2">
            <Button variant="secondary" onClick={cerrar} disabled={retirando}>
              Cancelar
            </Button>
            {error?.obsoleto ? (
              <Button onClick={onClose}>Cerrar y recargar</Button>
            ) : (
              <Button variant="alerta" cargando={retirando} onClick={() => void retirar()}>
                Retirar cobro
              </Button>
            )}
          </div>
        </div>
      }
    >
      <p className="text-sm">
        {`El cobro «${cobro.concept}» ${cobro.isNotice ? "dejará de mostrarse como aviso" : "se quitará de la lista"}. El TOTAL del tarifario no cambia.`}
      </p>
    </Modal>
  );
}
