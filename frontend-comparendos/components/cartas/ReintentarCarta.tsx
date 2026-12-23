"use client";

import { useState } from "react";
import { InlineAlert, Modal } from "@flit/ui";
import { useToast } from "@/components/Toast";
import { BOTON_PRIMARIO_CLS, controlCls } from "@/components/ui/estilos";
import { ApiError } from "@/lib/api";
import { textoComparendos } from "@/lib/armarCarta";
import { cartasDp, type CartaDetalle } from "@/lib/cartasDp";

/** Qué hace el reintento según por dónde sale la carta: por correo la envía; por portal solo vuelve a armar el PDF. */
export const accionReintento = (canal: string) => (canal === "Correo" ? "Volver a enviar" : "Volver a generar el PDF");

/**
 * Reintentar envía de verdad: antes se dice a quién sale y con qué radicado. FLIT usa los correos que el organismo tenga hoy
 * (una dirección mala es la causa más común), así que los de la vez anterior se muestran solo como eso.
 */
export function ReintentarCarta({ d, onHecho, onCerrar }: { d: CartaDetalle; onHecho: () => void; onCerrar: () => void }) {
  const toast = useToast();
  const [ocupado, setOcupado] = useState(false);
  const [error, setError] = useState<{ mensaje: string; disponible: boolean } | null>(null);
  const { carta } = d;
  const porCorreo = carta.canal === "Correo";
  const accion = accionReintento(carta.canal);

  const reintentar = async () => {
    setOcupado(true);
    setError(null);
    try {
      await cartasDp.reintentar(carta.id);
      toast.show(porCorreo ? "La carta va en camino otra vez." : "Estamos armando el PDF otra vez.", "success");
      onHecho();
      onCerrar();
    } catch (e) {
      // Sin respuesta del servidor no se sabe si alcanzó a salir: se mira el estado antes de insistir.
      // Un conflicto (comparendos que ya no aplican, carta que cambió) y lo que no está disponible fallarían igual otra vez.
      setError(e instanceof ApiError ? { mensaje: e.message, disponible: e.status !== 501 && e.status !== 409 } : { mensaje: "Se perdió la conexión. Cierra y mira en qué quedó la carta antes de intentar de nuevo.", disponible: false });
      onHecho();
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
      title={`¿${accion}?`}
      footer={
        <div className="flex flex-wrap justify-end gap-2">
          <button type="button" className={controlCls(false)} onClick={onCerrar} disabled={ocupado}>
            Volver
          </button>
          <button type="button" className={BOTON_PRIMARIO_CLS} onClick={reintentar} disabled={ocupado || error?.disponible === false}>
            {ocupado ? "Un momento…" : accion}
          </button>
        </div>
      }
    >
      <div className="flex flex-col gap-3 text-sm">
        <p>
          La carta <span className="whitespace-nowrap font-mono font-semibold">{carta.radicado}</span> conserva su radicado y {carta.total === 1 ? "su comparendo" : `sus ${textoComparendos(carta.total)}`}.
        </p>
        {porCorreo && (
          <p className="break-words">
            Sale a los correos de peticiones que <span className="font-semibold">{carta.organismo}</span> tenga registrados hoy en FLIT.
            {d.correosDestino.length > 0 && (
              <>
                {" "}
                La vez anterior se envió a <span className="wrap-anywhere font-semibold">{d.correosDestino.join(", ")}</span>.
              </>
            )}
          </p>
        )}
        {error && <InlineAlert tone="error" compact><span className="break-words">{error.mensaje}</span></InlineAlert>}
      </div>
    </Modal>
  );
}
