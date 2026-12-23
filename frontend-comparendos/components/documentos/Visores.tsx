"use client";

import { useEffect } from "react";
import { InlineAlert } from "@flit/ui";
import { useCarga } from "@/lib/useCarga";

const MARCO_CLS = "h-[440px] w-full rounded-xl border border-border";

/**
 * Un PDF que se pide a la API y se muestra dentro de la página, con sus estados de carga y error. `clave` decide cuándo se
 * vuelve a pedir (el id, la versión del borrador…).
 */
export function VisorPdf({ clave, cargar, titulo = "Vista previa del documento", className = MARCO_CLS }: {
  clave: string;
  cargar: (signal: AbortSignal) => Promise<Blob>;
  titulo?: string;
  className?: string;
}) {
  const pdf = useCarga(clave, async (signal) => URL.createObjectURL(await cargar(signal)));
  const url = pdf.datos;
  useEffect(() => () => { if (url) URL.revokeObjectURL(url); }, [url]);

  if (pdf.estado === "loading") return <p className="text-xs opacity-60">Armando el documento…</p>;
  if (pdf.estado === "error") return <InlineAlert tone="error" compact>{pdf.error}</InlineAlert>;
  return url && (
    <>
      <iframe title={titulo} src={url} className={className} />
      {/* En iPhone el PDF incrustado solo muestra la primera página. */}
      <a href={url} target="_blank" rel="noreferrer" className="inline-flex min-h-6 items-center self-start text-sm font-semibold text-flit-brand-ink underline max-sm:min-h-11">
        Abrir el PDF en otra pestaña
      </a>
    </>
  );
}

/**
 * Un correo tal como llegaría. Va en un iframe con `sandbox` sin permisos: nunca como HTML dentro de la página. El
 * fondo es blanco también en oscuro: así lo ve quien lo recibe.
 */
export function VisorCorreo({ asunto, html, className = MARCO_CLS }: { asunto?: string | null; html: string; className?: string }) {
  return (
    <>
      {asunto && (
        <p className="break-words text-xs">
          <span className="font-semibold">Asunto:</span> {asunto}
        </p>
      )}
      <iframe title="Vista previa del correo" sandbox="" srcDoc={html} className={`${className} bg-white`} />
    </>
  );
}
