"use client";

import { useState } from "react";
import { InlineAlert, Modal, SelectorSegmentado } from "@flit/ui";
import { VisorCorreo, VisorPdf } from "@/components/documentos/Visores";
import { controlCls } from "@/components/ui/estilos";
import { textosDp, type FormatoTexto, type VersionTextoResumen } from "@/lib/textosDp";
import type { VistaTexto as Vista } from "@/lib/textosVista";
import { useCarga } from "@/lib/useCarga";

const MARCO_CLS = "h-[min(48dvh,calc(100dvh-31rem))] min-h-64 w-full rounded-xl border border-border sm:h-[min(56dvh,calc(100dvh-25rem))]";
const vistaDe = (formato: FormatoTexto, correo: boolean): Vista => (correo ? (formato === "carta" ? "correoCarta" : "correoInsistencia") : formato);

function Correo({ version, formato, onCargada }: { version: VersionTextoResumen; formato: FormatoTexto; onCargada: () => void }) {
  const correo = useCarga(`texto-correo:${version.id}:${version.revision}:${formato}`, async (signal) => {
    const c = await textosDp.vistaPreviaCorreo(version.id, formato, signal);
    onCargada();
    return c;
  });
  if (correo.estado === "loading") return <p className="text-xs text-muted-foreground">Armando el correo…</p>;
  if (correo.error) return <InlineAlert tone="error" compact>{correo.error}</InlineAlert>;
  return correo.datos && <VisorCorreo asunto={correo.datos.asunto} html={correo.datos.html} className={MARCO_CLS} />;
}

/** Los cuatro escritos que salen con esta versión, uno a la vez y con datos inventados. */
export function VistaTexto({ version, inicial = "carta", onCargada }: { version: VersionTextoResumen; inicial?: Vista; onCargada?: (vista: Vista) => void }) {
  const [formato, setFormato] = useState<FormatoTexto>(inicial === "insistencia" || inicial === "correoInsistencia" ? "insistencia" : "carta");
  const [correo, setCorreo] = useState(inicial.startsWith("correo"));
  const vista = vistaDe(formato, correo);
  const cargada = () => onCargada?.(vista);
  return (
    <div className="flex min-w-0 flex-col gap-3">
      <div className="flex flex-wrap gap-2">
        <SelectorSegmentado
          etiqueta="Qué escrito ver"
          opciones={[{ valor: "carta", label: "Carta" }, { valor: "insistencia", label: "Insistencia" }]}
          valor={formato}
          onCambio={setFormato}
        />
        <SelectorSegmentado
          etiqueta="Documento o correo"
          opciones={[{ valor: "documento", label: "Documento" }, { valor: "correo", label: "Correo" }]}
          valor={correo ? "correo" : "documento"}
          onCambio={(v) => setCorreo(v === "correo")}
        />
      </div>
      {/* El alto no cambia al pasar de uno a otro. */}
      <div className="flex min-h-72 min-w-0 flex-col gap-2 sm:min-h-[min(60dvh,calc(100dvh-23rem))]">
        {correo ? (
          <Correo key={vista} version={version} formato={formato} onCargada={cargada} />
        ) : (
          <VisorPdf
            key={vista}
            clave={`texto-pdf:${version.id}:${version.revision}:${formato}`}
            titulo={formato === "carta" ? "Vista previa de la carta" : "Vista previa de la insistencia"}
            className={MARCO_CLS}
            cargar={async (signal) => {
              const pdf = await textosDp.vistaPrevia(version.id, formato, signal);
              cargada();
              return pdf;
            }}
          />
        )}
      </div>
    </div>
  );
}

export function VerTexto({ version, titulo, inicial, onCerrar }: { version: VersionTextoResumen; titulo: string; inicial?: Vista; onCerrar: () => void }) {
  return (
    <Modal
      icono="documento"
      open
      onClose={onCerrar}
      size="2xl"
      title={titulo}
      description="Con datos inventados y todos los argumentos encendidos. No se envía nada."
      footer={
        <div className="flex justify-end">
          <button type="button" className={controlCls(false)} onClick={onCerrar}>
            Cerrar
          </button>
        </div>
      }
    >
      <VistaTexto version={version} inicial={inicial} />
    </Modal>
  );
}
