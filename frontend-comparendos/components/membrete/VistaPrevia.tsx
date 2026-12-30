"use client";

import { useState } from "react";
import { InlineAlert, Modal, SelectorSegmentado } from "@flit/ui";
import { VisorCorreo, VisorPdf } from "@/components/documentos/Visores";
import { BOTON_PRIMARIO_CLS } from "@/components/ui/estilos";
import { claveDe } from "@/components/membrete/reglas";
import { membrete, type Membrete } from "@/lib/membrete";
import { useCarga } from "@/lib/useCarga";

export type VistaMembrete = "documento" | "correo";

/** Una de las dos muestras, con un espacio fijo: al cambiar el borrador la página no salta. */
function Muestra({ version, vista, marco, onCargada }: { version: Membrete; vista: VistaMembrete; marco: string; onCargada?: (vista: VistaMembrete) => void }) {
  const clave = claveDe(version);
  const correo = useCarga(vista === "correo" ? `membrete-correo:${clave}` : null, async (signal) => {
    const c = await membrete.vistaPreviaCorreo(version.id, signal);
    onCargada?.("correo");
    return c;
  });
  const cls = `${marco} w-full rounded-xl border border-border`;
  return (
    <div className={`flex min-w-0 flex-col gap-2 ${marco} box-content pb-8`}>
      {vista === "documento" ? (
        <VisorPdf
          clave={`membrete-pdf:${clave}`}
          titulo="Vista previa del documento"
          className={cls}
          cargar={async (signal) => {
            const pdf = await membrete.vistaPrevia(version.id, signal);
            onCargada?.("documento");
            return pdf;
          }}
        />
      ) : correo.estado === "loading" ? (
        <p className="text-xs text-muted-foreground">Armando el correo…</p>
      ) : correo.error ? (
        <InlineAlert tone="error" compact>{correo.error}</InlineAlert>
      ) : (
        correo.datos && <VisorCorreo asunto={correo.datos.asunto} html={correo.datos.html} className={cls} />
      )}
    </div>
  );
}

/** Un documento y un correo de ejemplo con esta versión, uno a la vez. */
export function VistaPrevia({ version, marco = "h-[60dvh] min-h-96" }: { version: Membrete; marco?: string }) {
  const [vista, setVista] = useState<VistaMembrete>("documento");
  return (
    <div className="flex min-w-0 flex-col gap-3">
      <SelectorSegmentado
        etiqueta="Qué ver"
        className="self-start"
        opciones={[{ valor: "documento", label: "Documento" }, { valor: "correo", label: "Correo" }]}
        valor={vista}
        onCambio={setVista}
      />
      <Muestra key={vista} version={version} vista={vista} marco={marco} />
    </div>
  );
}

/** Las dos muestras juntas, para decidir: avisa cuando cada una se pudo ver. */
export function VistaPreviaDoble({ version, onCargada }: { version: Membrete; onCargada: (vista: VistaMembrete) => void }) {
  return (
    <div className="grid min-w-0 grid-cols-1 gap-4 xl:grid-cols-2">
      {(["documento", "correo"] as const).map((vista) => (
        <section key={vista} aria-label={vista === "documento" ? "Documento" : "Correo"} className="flex min-w-0 flex-col gap-2">
          <h3 className="text-sm font-semibold">{vista === "documento" ? "Documento" : "Correo"}</h3>
          <Muestra version={version} vista={vista} marco="h-[38dvh] min-h-64 xl:h-[min(52dvh,calc(100dvh-26.5rem))] xl:min-h-52" onCargada={onCargada} />
        </section>
      ))}
    </div>
  );
}

export function VerVersion({ version, titulo, onCerrar }: { version: Membrete; titulo: string; onCerrar: () => void }) {
  return (
    <Modal
      icono="documento"
      open
      onClose={onCerrar}
      size="xl"
      title={titulo}
      description="Un documento y un correo de ejemplo con este membrete."
      footer={
        <div className="flex justify-end">
          <button type="button" className={BOTON_PRIMARIO_CLS} onClick={onCerrar}>
            Cerrar
          </button>
        </div>
      }
    >
      <VistaPrevia version={version} marco="h-[min(52dvh,calc(100dvh-25rem))] min-h-64" />
    </Modal>
  );
}
