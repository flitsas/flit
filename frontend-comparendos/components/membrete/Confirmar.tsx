"use client";

import { useState, type ReactNode } from "react";
import { InlineAlert, Modal } from "@flit/ui";
import { mensajeDe } from "@/components/membrete/reglas";
import { BOTON_PELIGRO_CLS, controlCls } from "@/components/ui/estilos";

/** Pregunta antes de algo que no se deshace. Si falla, lo dice ahí mismo y se puede volver a intentar. */
export function Confirmar({ titulo, accion, onConfirmar, onCerrar, children }: {
  titulo: string;
  accion: string;
  onConfirmar: () => Promise<void>;
  onCerrar: () => void;
  children: ReactNode;
}) {
  const [ocupado, setOcupado] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const confirmar = async () => {
    setOcupado(true);
    setError(null);
    try {
      await onConfirmar();
    } catch (e) {
      setError(mensajeDe(e));
      setOcupado(false);
    }
  };
  return (
    <Modal
      icono="alerta"
      open
      onClose={onCerrar}
      busy={ocupado}
      title={titulo}
      footer={
        <div className="flex flex-wrap justify-end gap-2">
          <button type="button" className={controlCls(false)} onClick={onCerrar} disabled={ocupado}>
            Volver
          </button>
          <button type="button" className={BOTON_PELIGRO_CLS} onClick={confirmar} disabled={ocupado}>
            {ocupado ? "Un momento…" : accion}
          </button>
        </div>
      }
    >
      <div className="flex flex-col gap-3 text-sm">
        <p>{children}</p>
        {error && <InlineAlert tone="error" compact>{error}</InlineAlert>}
      </div>
    </Modal>
  );
}
