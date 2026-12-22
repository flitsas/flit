"use client";

import { useId } from "react";
import { Icono } from "@flit/ui/Icono";
import { WIZARD_INPUT } from "../catalogo/wizard-field-styles";

/** Buscador de la barra sobre la tabla: lupa y placeholder; la etiqueta queda solo para lectores de pantalla. */
export function BuscadorTabla({ etiqueta, valor, onCambio }: { etiqueta: string; valor: string; onCambio: (v: string) => void }) {
  const id = useId();
  return (
    <div className="relative w-full sm:w-72">
      <label htmlFor={id} className="sr-only">
        {etiqueta}
      </label>
      <Icono nombre="buscar" className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 opacity-40" />
      <input id={id} type="search" className={`${WIZARD_INPUT} !pl-9`} placeholder={etiqueta} value={valor} maxLength={100} onChange={(e) => onCambio(e.target.value)} />
    </div>
  );
}
