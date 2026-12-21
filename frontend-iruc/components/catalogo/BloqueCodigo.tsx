"use client";

import { useState } from "react";
import { Button } from "@flit/ui/Button";

/** Bloque de código con botón «Copiar». El área con desplazamiento recibe foco para poder recorrerla con teclado. */
export function BloqueCodigo({ titulo, codigo }: { titulo: string; codigo: string }) {
  const [aviso, setAviso] = useState("");

  const copiar = async () => {
    try {
      await navigator.clipboard.writeText(codigo);
      setAviso("Copiado.");
    } catch {
      setAviso("No se pudo copiar. Selecciona el texto y cópialo a mano.");
    }
  };

  return (
    <div className="flex flex-col gap-1">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="text-xs font-semibold text-[color:var(--di-text-secondary)]">{titulo}</span>
        <div className="flex items-center gap-2">
          <span role="status" className="text-xs text-[color:var(--di-text-secondary)]">
            {aviso}
          </span>
          <Button variant="ghost" size="sm" onClick={() => void copiar()} aria-label={`Copiar ${titulo}`}>
            Copiar
          </Button>
        </div>
      </div>
      <pre
        tabIndex={0}
        aria-label={titulo}
        className="overflow-x-auto whitespace-pre rounded-[9px] border border-[color:var(--di-border)] bg-[color:var(--di-surface)] p-3 font-mono text-xs leading-relaxed text-[color:var(--di-text-primary)]"
      >
        {codigo}
      </pre>
    </div>
  );
}
