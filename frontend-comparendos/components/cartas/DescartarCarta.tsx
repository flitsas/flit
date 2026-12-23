"use client";

import { useState } from "react";
import { InlineAlert, Modal } from "@flit/ui";
import { BOTON_PELIGRO_CLS, controlCls, ETIQUETA_CLS, INPUT_CLS } from "@/components/ui/estilos";
import { useToast } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import { cartasDp, type CartaFila } from "@/lib/cartasDp";
import { MOTIVO_MAXIMO, textoQuedanLibres } from "@/lib/gestionCarta";

/** La salida de una carta que nunca llegó al organismo: suelta sus comparendos para armar otra. No se deshace. */
export function DescartarCarta({ carta, onHecho, onCerrar }: { carta: CartaFila; onHecho: (descartada: boolean) => void; onCerrar: () => void }) {
  const toast = useToast();
  const [motivo, setMotivo] = useState("");
  const [ocupado, setOcupado] = useState(false);
  const [error, setError] = useState<{ mensaje: string; disponible: boolean } | null>(null);

  const descartar = async () => {
    setOcupado(true);
    setError(null);
    try {
      await cartasDp.descartar(carta.id, motivo.trim());
      toast.show("Carta descartada.", "success");
      onHecho(true);
      onCerrar();
    } catch (e) {
      setError(e instanceof ApiError ? { mensaje: e.message, disponible: e.status !== 501 } : { mensaje: "Se perdió la conexión. Cierra y mira en qué quedó la carta.", disponible: false });
      onHecho(false);
    } finally {
      setOcupado(false);
    }
  };

  return (
    <Modal
      icono="radicacion"
      open
      onClose={onCerrar}
      busy={ocupado}
      title="¿Descartar esta carta?"
      footer={
        <div className="flex flex-wrap justify-end gap-2">
          <button type="button" className={controlCls(false)} onClick={onCerrar} disabled={ocupado}>
            Volver
          </button>
          <button type="button" className={BOTON_PELIGRO_CLS} onClick={descartar} disabled={ocupado || !motivo.trim() || error?.disponible === false}>
            {ocupado ? "Descartando…" : "Descartar carta"}
          </button>
        </div>
      }
    >
      <div className="flex flex-col gap-3 text-sm">
        <p>
          {textoQuedanLibres(carta.total)} para otra carta y <span className="whitespace-nowrap font-mono font-semibold">{carta.radicado}</span> no se vuelve a usar. No se puede deshacer.
        </p>
        {carta.estado === "PorRadicar" && <p>Si ya la radicaste en el organismo, no la descartes: registra la radicación.</p>}
        <label className={ETIQUETA_CLS}>
          Motivo
          <input className={INPUT_CLS} value={motivo} maxLength={MOTIVO_MAXIMO} placeholder="Por ejemplo: el organismo cambió de correo" onChange={(e) => setMotivo(e.target.value)} />
        </label>
        {error && (
          <InlineAlert tone="error" compact>
            <span className="break-words">{error.mensaje}</span>
          </InlineAlert>
        )}
      </div>
    </Modal>
  );
}
