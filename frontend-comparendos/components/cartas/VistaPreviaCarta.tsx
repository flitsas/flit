"use client";

import { InlineAlert, Modal } from "@flit/ui";
import { VisorCorreo, VisorPdf } from "@/components/documentos/Visores";
import { BOTON_PRIMARIO_CLS } from "@/components/ui/estilos";
import { cartasDp, type CartaPreparada, type PedidoVistaPrevia } from "@/lib/cartasDp";
import { useCarga } from "@/lib/useCarga";

// Uno debajo del otro (hasta xl) el documento deja ver que sigue el correo. Lado a lado caben sin otra barra que la suya.
const MARCO_CLS = "h-[38dvh] min-h-64 xl:h-[min(60dvh,calc(100dvh-23.5rem))] w-full rounded-xl border border-border";

/** El PDF y el correo tal como saldrían. No envía nada ni reserva radicado. */
export function VistaPreviaCarta({ carta, pedido, zClassName, onCerrar }: { carta: CartaPreparada; pedido: PedidoVistaPrevia; zClassName: string; onCerrar: () => void }) {
  const porCorreo = carta.canal === "Correo";
  const clave = `${carta.clave}:${pedido.tipologiaId ?? ""}`;
  const correo = useCarga(porCorreo ? `carta-correo:${clave}` : null, (signal) => cartasDp.vistaPreviaCorreo(pedido, signal));
  return (
    <Modal
      icono="documento"
      open
      onClose={onCerrar}
      size="2xl"
      zClassName={zClassName}
      title="Así llegaría la carta"
      description={`${carta.organismo}. Es una vista previa: no se envía nada ni se reserva radicado.`}
      footer={
        <div className="flex justify-end">
          <button type="button" className={BOTON_PRIMARIO_CLS} onClick={onCerrar}>
            Volver a las cartas
          </button>
        </div>
      }
    >
      <div className={`grid min-w-0 grid-cols-1 gap-4 ${porCorreo ? "xl:grid-cols-2" : ""}`}>
        <section aria-label="Documento" className="flex min-w-0 flex-col gap-2">
          <h3 className="text-sm font-semibold">Documento (PDF)</h3>
          <VisorPdf clave={`carta-pdf:${clave}`} cargar={(signal) => cartasDp.vistaPrevia(pedido, signal)} className={MARCO_CLS} />
        </section>
        {porCorreo && (
          <section aria-label="Correo" className="flex min-w-0 flex-col gap-2">
            <h3 className="text-sm font-semibold">Correo que la acompaña</h3>
            {correo.estado === "loading" && <p className="text-xs text-muted-foreground">Armando el correo…</p>}
            {correo.error && <InlineAlert tone="error" compact>{correo.error}</InlineAlert>}
            {correo.estado === "ready" && correo.datos && <VisorCorreo asunto={correo.datos.asunto} html={correo.datos.html} className={MARCO_CLS} />}
          </section>
        )}
      </div>
    </Modal>
  );
}
