"use client";

import { useRef, useState } from "react";
import { PanelInicio } from "@/components/inicio/PanelInicio";
import { ProgramarInforme } from "@/components/reportes/resumen/ProgramarInforme";
import { useToast } from "@/components/Toast";
import { BOTON_PRIMARIO_CLS } from "@/components/ui/estilos";
import { controlCls } from "@/components/control-styles";
import { PROGRAMAR_SEGUIMIENTO } from "./programar";

/** El mensaje listo para el chat. Lo arma el servidor: es el mismo que llega por correo. */
export function MensajeDelDia({ mensaje, empresa }: { mensaje: string; empresa: { id: string; nombre: string } }) {
  const toast = useToast();
  const texto = useRef<HTMLParagraphElement>(null);
  const [programando, setProgramando] = useState(false);

  async function copiar() {
    try {
      await navigator.clipboard.writeText(mensaje);
      toast.show("Mensaje copiado");
    } catch {
      // El navegador no dejó copiar: queda seleccionado para hacerlo a mano.
      if (texto.current) window.getSelection()?.selectAllChildren(texto.current);
      toast.show("Quedó seleccionado: cópialo con el teclado", "warning");
    }
  }

  return (
    <PanelInicio titulo="Mensaje del día" data-testid="seguimiento-mensaje">
      <p ref={texto} className="m-0 max-w-[88ch] whitespace-pre-line break-words text-sm leading-relaxed text-[color:var(--di-text-primary)]" data-testid="seguimiento-texto">
        {mensaje}
      </p>
      <div className="mt-4 flex flex-wrap gap-2">
        <button type="button" className={BOTON_PRIMARIO_CLS} onClick={() => void copiar()}>
          Copiar mensaje
        </button>
        <button type="button" className={controlCls(false)} aria-haspopup="dialog" onClick={() => setProgramando(true)}>
          Programar por correo
        </button>
      </div>
      {programando && <ProgramarInforme key={empresa.id} variante={PROGRAMAR_SEGUIMIENTO} empresa={empresa.id} empresaNombre={empresa.nombre} sinEmpresa={false} onCerrar={() => setProgramando(false)} />}
    </PanelInicio>
  );
}
