"use client";

import { useState } from "react";
import { Button } from "@flit/ui/Button";
import { plural, type AvisoError } from "@/components/admin/montos-anuales/textos";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { Modal } from "@/components/atom/Modal";
import { codigoError } from "@/lib/api/admin-ot-tarifario";
import { actualizarTramoSoat, type SoatBand } from "@/lib/api/admin-plataforma-tarifas-soat";
import { describirCruce, describirErrorTramo, describirRango } from "./tramos-ui";

/** Confirma inactivar o reactivar un tramo (HU #15300 §5.5). Los tramos no se borran. */
export function EstadoTramoModal({
  tramo,
  tramos,
  sinGuardar,
  onClose,
  onGuardado,
  onCerrarYRecargar,
}: {
  tramo: SoatBand;
  tramos: readonly SoatBand[];
  /** Valores escritos en Tarifas para este tramo que se perderían. */
  sinGuardar: number;
  onClose: () => void;
  onGuardado: (guardado: SoatBand) => void;
  onCerrarYRecargar: () => void;
}) {
  const inactivar = tramo.isActive;
  const [guardando, setGuardando] = useState(false);
  const [error, setError] = useState<AvisoError | null>(null);

  async function confirmar() {
    setGuardando(true);
    setError(null);
    try {
      const { name, minCc, maxCc, rowVersion } = tramo;
      onGuardado(await actualizarTramoSoat(tramo.id, { name, minCc, maxCc, isActive: !inactivar, rowVersion }));
    } catch (err) {
      setGuardando(false);
      setError(
        codigoError(err) === "tramo_traslapado"
          ? { texto: "No se puede reactivar porque se cruza con otro tramo activo.", nota: describirCruce(tramos, tramo) }
          : describirErrorTramo(err),
      );
    }
  }

  return (
    <Modal
      open
      onClose={onClose}
      busy={guardando}
      size="md"
      title={inactivar ? "Inactivar tramo" : "Reactivar tramo"}
      description={`${tramo.name} · ${describirRango(tramo)}`}
      footer={
        <div className="flex flex-col gap-3">
          {error && <InlineAlert tone="error">{[error.texto, error.nota].filter(Boolean).join(" ")}</InlineAlert>}
          <div className="flex flex-wrap justify-end gap-2">
            <Button variant="secondary" data-autofocus onClick={onClose} disabled={guardando}>
              Cancelar
            </Button>
            {error?.recargar ? (
              <Button onClick={onCerrarYRecargar}>Cerrar y recargar</Button>
            ) : (
              <Button variant={inactivar ? "alerta" : "primary"} cargando={guardando} onClick={() => void confirmar()}>
                {inactivar ? "Inactivar" : "Reactivar"}
              </Button>
            )}
          </div>
        </div>
      }
    >
      <div className="flex flex-col gap-3 text-sm">
        <p>
          {inactivar
            ? "Los vehículos de ese cilindraje quedarán sin tarifa SOAT al cotizar, hasta que otro tramo activo los cubra."
            : "Volverá a usarse al cotizar, con las tarifas que tenga guardadas."}
        </p>
        {inactivar && sinGuardar > 0 && (
          <InlineAlert tone="warning" vivo={false}>
            {`Hay ${sinGuardar} ${plural(sinGuardar, "valor", "valores")} sin guardar de este tramo en Tarifas. ${plural(sinGuardar, "Se perderá", "Se perderán")}.`}
          </InlineAlert>
        )}
      </div>
    </Modal>
  );
}
