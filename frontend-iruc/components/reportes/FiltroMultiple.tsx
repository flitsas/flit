"use client";

import { useEffect, useId, useRef, useState } from "react";
import { WIZARD_INPUT, WIZARD_LABEL } from "../catalogo/wizard-field-styles";

export interface OpcionFiltro {
  value: string;
  label: string;
}

/**
 * Filtro de selección múltiple para la barra de «Consultas»: un botón que dice qué hay elegido y una lista de casillas.
 * Sin opciones queda inhabilitado con «Sin opciones»; lo elegido que ya no figura en la lista se conserva y se puede quitar.
 */
export function FiltroMultiple({
  etiqueta,
  todos,
  opciones,
  valores,
  onCambio,
}: {
  etiqueta: string;
  /** Texto cuando no hay nada elegido («Todos los orígenes»). */
  todos: string;
  opciones: readonly OpcionFiltro[];
  valores: readonly string[];
  onCambio: (valores: string[]) => void;
}) {
  const [abierto, setAbierto] = useState(false);
  const raiz = useRef<HTMLDivElement>(null);
  const boton = useRef<HTMLButtonElement>(null);
  const id = useId();

  useEffect(() => {
    if (!abierto) return;
    const tecla = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        setAbierto(false);
        boton.current?.focus();
      }
    };
    const fuera = (e: MouseEvent) => {
      if (!raiz.current?.contains(e.target as Node)) setAbierto(false);
    };
    document.addEventListener("keydown", tecla);
    document.addEventListener("mousedown", fuera);
    return () => {
      document.removeEventListener("keydown", tecla);
      document.removeEventListener("mousedown", fuera);
    };
  }, [abierto]);

  const huerfanas = valores.filter((v) => !opciones.some((o) => o.value === v)).map((v) => ({ value: v, label: v }));
  const lista = [...opciones, ...huerfanas];
  const sinOpciones = lista.length === 0;
  const nombre = (v: string) => lista.find((o) => o.value === v)?.label ?? v;
  const resumen = valores.length === 0 ? (sinOpciones ? "Sin opciones" : todos) : valores.length === 1 ? nombre(valores[0]) : `${valores.length} elegidos`;
  const alternar = (v: string) => onCambio(valores.includes(v) ? valores.filter((x) => x !== v) : [...valores, v]);

  return (
    <div ref={raiz} className="relative flex flex-col gap-1">
      <span id={`${id}-label`} className={WIZARD_LABEL}>
        {etiqueta}
      </span>
      <button
        ref={boton}
        type="button"
        aria-labelledby={`${id}-label ${id}-valor`}
        aria-haspopup="dialog"
        aria-expanded={abierto}
        aria-controls={abierto ? id : undefined}
        disabled={sinOpciones}
        onClick={() => setAbierto((a) => !a)}
        className={`${WIZARD_INPUT} flex items-center justify-between gap-2 text-left`}
      >
        <span id={`${id}-valor`} className="min-w-0 flex-1 truncate">
          {resumen}
        </span>
        <span aria-hidden="true" className="text-xs">
          ▾
        </span>
      </button>
      {abierto ? (
        <div
          id={id}
          role="dialog"
          aria-label={etiqueta}
          className="absolute left-0 top-full z-30 mt-1 flex max-h-72 w-full min-w-56 flex-col overflow-y-auto rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-2 shadow-[var(--shadow-modal)]"
        >
          {lista.map((o) => (
            <label key={o.value} className="flex min-h-9 cursor-pointer items-center gap-2.5 rounded-lg px-2 py-1.5 text-sm hover:bg-secondary focus-within:outline-2 focus-within:outline-[var(--kit-azul-relleno)]">
              <input type="checkbox" checked={valores.includes(o.value)} onChange={() => alternar(o.value)} className="h-4 w-4 shrink-0 accent-flit-brand" />
              <span className="min-w-0 flex-1">{o.label}</span>
            </label>
          ))}
          {valores.length ? (
            <button type="button" onClick={() => onCambio([])} className="mt-1 self-start rounded-lg px-2 py-1.5 text-sm font-semibold text-[color:var(--kit-azul-texto)] hover:bg-secondary">
              Quitar selección
            </button>
          ) : null}
        </div>
      ) : null}
    </div>
  );
}
