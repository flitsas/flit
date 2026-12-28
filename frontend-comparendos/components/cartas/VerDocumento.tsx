"use client";

import { Modal } from "@flit/ui";
import { VisorPdf } from "@/components/documentos/Visores";
import { controlCls } from "@/components/ui/estilos";

/** El PDF que se envió (o el que hay que radicar), sin salir de la carta. */
export function VerDocumento({ titulo, descripcion, clave, cargar, zClassName, onCerrar }: {
  titulo: string;
  descripcion?: string;
  clave: string;
  cargar: (signal: AbortSignal) => Promise<Blob>;
  /** Cuando se abre encima de otro diálogo. */
  zClassName?: string;
  onCerrar: () => void;
}) {
  return (
    <Modal
      icono="documento"
      open
      onClose={onCerrar}
      size="2xl"
      title={titulo}
      description={descripcion}
      zClassName={zClassName}
      footer={
        <div className="flex justify-end">
          <button type="button" className={controlCls(false)} onClick={onCerrar}>
            Cerrar
          </button>
        </div>
      }
    >
      <div className="flex flex-col gap-2">
        {/* Lo que se resta es lo demás del diálogo: en una ventana baja, la única barra es la del PDF. */}
        <VisorPdf clave={clave} cargar={cargar} titulo={titulo} className="h-[48dvh] min-h-64 sm:h-[min(60dvh,calc(100dvh-22rem))] w-full rounded-xl border border-border" />
      </div>
    </Modal>
  );
}
