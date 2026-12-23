"use client";

import { Modal } from "@flit/ui";
import { VisorPdf } from "@/components/documentos/Visores";
import { controlCls } from "@/components/ui/estilos";

/** El PDF que se envió (o el que hay que radicar), sin salir de la carta. */
export function VerDocumento({ titulo, clave, cargar, onCerrar }: { titulo: string; clave: string; cargar: (signal: AbortSignal) => Promise<Blob>; onCerrar: () => void }) {
  return (
    <Modal
      icono="documento"
      open
      onClose={onCerrar}
      size="2xl"
      title={titulo}
      footer={
        <div className="flex justify-end">
          <button type="button" className={controlCls(false)} onClick={onCerrar}>
            Cerrar
          </button>
        </div>
      }
    >
      <div className="flex flex-col gap-2">
        <VisorPdf clave={clave} cargar={cargar} titulo={titulo} className="h-[60dvh] min-h-64 w-full rounded-xl border border-border" />
      </div>
    </Modal>
  );
}
