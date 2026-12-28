"use client";

import { useState } from "react";
import { InlineAlert, Modal } from "@flit/ui";
import { useToast } from "@/components/Toast";
import { AvisoVisible } from "@/components/ui/AvisoVisible";
import { BOTON_PRIMARIO_CLS, controlCls } from "@/components/ui/estilos";
import { ApiError } from "@/lib/api";
import { textoComparendos } from "@/lib/armarCarta";

/** Qué hace el reintento según por dónde sale: por correo lo envía; por portal solo vuelve a armar el PDF. */
export const accionReintento = (canal: string) => (canal === "Correo" ? "Volver a enviar" : "Volver a generar el PDF");

/** Una carta sale igual o no sale; una insistencia se arma otra vez, solo con los que siguen pendientes. */
function conQueSale(total: number, siguen: number): string {
  if (siguen >= total) return `conserva su radicado y ${total === 1 ? "su comparendo" : `sus ${textoComparendos(total)}`}.`;
  const fuera = total - siguen;
  return `conserva su radicado y sale ${siguen === 1 ? "solo con el comparendo que sigue pendiente" : `con los ${textoComparendos(siguen)} que siguen pendientes`}. ${fuera === 1 ? "El otro queda" : `Los otros ${fuera} quedan`} fuera.`;
}

/**
 * Reintentar envía de verdad: antes se dice a quién sale y con qué radicado. FLIT usa los correos que el organismo tenga hoy
 * (una dirección mala es la causa más común), así que los de la vez anterior se muestran solo como eso. Sirve igual para la
 * carta y para una insistencia.
 */
export function ReintentarEnvio({ que, envio, siguen = envio.total, organismo, correosAnteriores = [], reintentar, onHecho, onCerrar }: {
  que: "carta" | "insistencia";
  envio: { radicado: string; canal: string; total: number };
  siguen?: number;
  organismo: string;
  correosAnteriores?: string[];
  reintentar: () => Promise<unknown>;
  onHecho: () => void;
  onCerrar: () => void;
}) {
  const toast = useToast();
  const [ocupado, setOcupado] = useState(false);
  const [error, setError] = useState<{ mensaje: string; otraVez: boolean } | null>(null);
  const porCorreo = envio.canal === "Correo";
  const accion = accionReintento(envio.canal);

  const enviar = async () => {
    setOcupado(true);
    setError(null);
    try {
      await reintentar();
      toast.show(porCorreo ? `La ${que} va en camino otra vez.` : "Estamos armando el PDF otra vez.", "success");
      onHecho();
      onCerrar();
    } catch (e) {
      // Sin respuesta del servidor no se sabe si alcanzó a salir: se mira el estado antes de volver a intentarlo.
      // Un conflicto (comparendos que ya no aplican, un envío que cambió) fallaría igual otra vez.
      setError(e instanceof ApiError ? { mensaje: e.message, otraVez: e.status !== 409 } : { mensaje: `Se perdió la conexión. Cierra y mira en qué quedó la ${que} antes de intentar de nuevo.`, otraVez: false });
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
          <button type="button" className={BOTON_PRIMARIO_CLS} onClick={enviar} disabled={ocupado || error?.otraVez === false}>
            {ocupado ? "Un momento…" : accion}
          </button>
        </div>
      }
    >
      <div className="flex flex-col gap-3 text-sm">
        <p>
          La {que} <span className="whitespace-nowrap font-mono font-semibold">{envio.radicado}</span> {conQueSale(envio.total, siguen)}
        </p>
        {porCorreo && (
          <p className="break-words">
            Sale a los correos de peticiones que <span className="font-semibold">{organismo}</span> tenga registrados hoy en FLIT.
            {correosAnteriores.length > 0 && (
              <>
                {" "}
                La vez anterior se envió a <span className="wrap-anywhere font-semibold">{correosAnteriores.join(", ")}</span>.
              </>
            )}
          </p>
        )}
        {error && (
          <AvisoVisible>
            <InlineAlert tone="error" compact>
              <span className="break-words">{error.mensaje}</span>
            </InlineAlert>
          </AvisoVisible>
        )}
      </div>
    </Modal>
  );
}
