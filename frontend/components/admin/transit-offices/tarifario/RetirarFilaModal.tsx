"use client";

import { useState } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { Modal } from "@/components/atom/Modal";
import { retirarFilaTarifario, type OtTariffRow } from "@/lib/api/admin-ot-tarifario";
import { esCotizable, nombreFila } from "./columnas-tarifario";
import { errorFila, type ErrorRegistro } from "./error-registro";

/** Confirma el retiro de una fila del tarifario (HU #15319 AC2). */
export function RetirarFilaModal({
  transitOfficeId,
  anio,
  fila,
  onClose,
  onRetirada,
  onError,
  onSinAcceso,
}: {
  transitOfficeId: string;
  anio: number;
  fila: OtTariffRow;
  /** Quien lo abre vuelve a leer las filas si un error mostró que cambiaron. */
  onClose: () => void;
  onRetirada: () => void;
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
      await retirarFilaTarifario(transitOfficeId, anio, fila.id, fila.rowVersion);
      onRetirada();
    } catch (err) {
      setRetirando(false);
      onError(err);
      setError(errorFila(err, "No se pudo retirar la fila. Inténtalo de nuevo."));
    }
  }

  return (
    <Modal
      open
      onClose={cerrar}
      busy={retirando}
      size="md"
      title="Retirar fila"
      description={<span className="[overflow-wrap:anywhere]">{nombreFila(fila)}</span>}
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
                Retirar fila
              </Button>
            )}
          </div>
        </div>
      }
    >
      <div className="flex flex-col gap-4 text-sm">
        <p>
          La fila deja de estar vigente y no se usará al cotizar. Para volver a tenerla, créala de nuevo o vuelve a cargar el
          archivo.
        </p>
        {esCotizable(fila) && (
          <InlineAlert tone="warning" vivo={false}>
            Esta fila da el precio de su trámite y clase. Sin ella, la tarifa quedará No disponible.
          </InlineAlert>
        )}
      </div>
    </Modal>
  );
}
