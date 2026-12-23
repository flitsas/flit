"use client";

import { useEffect, useId, useRef, useState } from "react";
import { HelpCircle, X } from "lucide-react";
import { DESCRIPTORES, type ClaveDescriptor } from "@/lib/descriptores";

/** Botón accesible (?) con popover de ayuda contextual: ¿Qué significa?, ¿Para qué sirve? y ¿Cómo interpretarlo?. */
export function DescriptorAyuda({ clave, alineacion = "left" }: { clave: ClaveDescriptor; alineacion?: "left" | "right" }) {
  const [abierto, setAbierto] = useState(false);
  const id = useId();
  const ref = useRef<HTMLSpanElement>(null);
  const info = DESCRIPTORES[clave];

  useEffect(() => {
    if (!abierto) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape") setAbierto(false);
    };
    const onClick = (e: MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) setAbierto(false);
    };
    document.addEventListener("keydown", onKey);
    document.addEventListener("mousedown", onClick);
    return () => {
      document.removeEventListener("keydown", onKey);
      document.removeEventListener("mousedown", onClick);
    };
  }, [abierto]);

  return (
    <span ref={ref} className="relative inline-flex items-center align-middle">
      <button
        type="button"
        aria-label={`Ayuda sobre ${info.titulo}`}
        aria-expanded={abierto}
        aria-controls={id}
        onClick={(e) => {
          e.stopPropagation();
          setAbierto((v) => !v);
        }}
        className="inline-flex size-5 items-center justify-center rounded-full text-[color:var(--di-text-tertiary)] transition hover:bg-[var(--kit-hover)] hover:text-[color:var(--di-action)] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--di-action)]"
      >
        <HelpCircle className="size-3.5" aria-hidden="true" />
      </button>
      {abierto && (
        <div
          id={id}
          role="dialog"
          aria-label={info.titulo}
          onClick={(e) => e.stopPropagation()}
          className={`absolute top-full z-40 mt-2 w-72 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated,#fff)] p-3.5 text-left text-xs shadow-[var(--kit-sombra)] sm:w-80 ${
            alineacion === "right" ? "right-0" : "left-0"
          }`}
        >
          <div className="mb-2 flex items-start justify-between gap-2 border-b border-[color:var(--di-divider)] pb-2">
            <span className="font-semibold text-[color:var(--di-text-primary)]">{info.titulo}</span>
            <button
              type="button"
              aria-label="Cerrar ayuda"
              onClick={() => setAbierto(false)}
              className="rounded p-0.5 text-[color:var(--di-text-tertiary)] hover:bg-[color:var(--di-accent-soft)]"
            >
              <X className="size-3.5" aria-hidden="true" />
            </button>
          </div>
          <dl className="flex flex-col gap-2 text-[11px] leading-relaxed text-[color:var(--di-text-secondary)]">
            <div>
              <dt className="font-semibold text-[color:var(--di-text-primary)]">¿Qué significa?</dt>
              <dd>{info.queSignifica}</dd>
            </div>
            <div>
              <dt className="font-semibold text-[color:var(--di-text-primary)]">¿Para qué sirve?</dt>
              <dd>{info.paraQueSirve}</dd>
            </div>
            <div>
              <dt className="font-semibold text-[color:var(--di-text-primary)]">¿Cómo funciona?</dt>
              <dd>{info.comoFunciona}</dd>
            </div>
            <div>
              <dt className="font-semibold text-[color:var(--di-text-primary)]">¿Qué información representa?</dt>
              <dd>{info.queRepresenta}</dd>
            </div>
            <div>
              <dt className="font-semibold text-[color:var(--di-text-primary)]">¿Cómo debe interpretarse?</dt>
              <dd>{info.comoInterpretar}</dd>
            </div>
          </dl>
        </div>
      )}
    </span>
  );
}
