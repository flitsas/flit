"use client";

import { useId, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { WIZARD_LABEL } from "../catalogo/wizard-field-styles";
import { correoNoValido, separarCorreos, type CampoCorreos } from "@/lib/reportes/programacion";

/**
 * Destinatarios en fichas (HU #15175), como en «Programar envío» de Comparendos: Enter, coma, pegar una lista o salir del
 * campo agregan; Retroceso con el campo vacío quita la última. Lo que no es un correo se queda escrito para corregirlo.
 */
export function FichasCorreo({
  etiqueta,
  ayuda,
  valor,
  onCambio,
  error,
}: {
  etiqueta: string;
  ayuda: string;
  valor: CampoCorreos;
  onCambio: (valor: CampoCorreos) => void;
  error?: string;
}) {
  const id = useId();
  const [rechazados, setRechazados] = useState<string[]>([]);
  const mensaje = error ?? (rechazados.length ? correoNoValido(rechazados) : "");

  const agregar = (texto: string) => {
    const { validos, invalidos } = separarCorreos(texto);
    setRechazados(invalidos);
    onCambio({ correos: [...new Set([...valor.correos, ...validos])], texto: invalidos.join(", ") });
  };

  return (
    <div className="flex min-w-0 flex-col gap-1">
      <label htmlFor={id} className={WIZARD_LABEL}>
        {etiqueta}
      </label>
      <div
        className={`flex min-h-11 flex-wrap items-center gap-1.5 rounded-[9px] border bg-[var(--di-surface-elevated)] px-2 py-1.5 focus-within:border-[color:var(--di-action)] ${
          mensaje ? "border-flit-alert" : "border-[color:var(--di-border-control)]"
        }`}
      >
        {valor.correos.map((correo) => (
          <span key={correo} className="flex max-w-full items-center gap-1 rounded-full bg-[var(--badge-info-bg)] pl-2.5 text-xs font-semibold text-[color:var(--badge-info-fg)]">
            <span className="break-all">{correo}</span>
            <button
              type="button"
              aria-label={`Quitar ${correo}`}
              onClick={() => onCambio({ ...valor, correos: valor.correos.filter((c) => c !== correo) })}
              className="grid h-7 w-7 shrink-0 place-items-center rounded-full hover:bg-[color:var(--kit-hover)] focus-visible:outline-2 focus-visible:outline-[var(--di-action)]"
            >
              <Icono nombre="cerrar" className="h-3 w-3" />
            </button>
          </span>
        ))}
        <input
          id={id}
          type="text"
          inputMode="email"
          autoComplete="off"
          value={valor.texto}
          aria-invalid={mensaje ? true : undefined}
          aria-describedby={`${id}-ayuda${mensaje ? ` ${id}-error` : ""}`}
          className="min-w-[10rem] flex-1 bg-transparent py-1 text-base text-[color:var(--di-text-primary)] outline-none"
          onChange={(e) => {
            setRechazados([]);
            if (e.target.value.endsWith(",")) agregar(e.target.value);
            else onCambio({ ...valor, texto: e.target.value });
          }}
          onPaste={(e) => {
            const pegado = e.clipboardData.getData("text");
            if (!/[\s,;]/.test(pegado.trim())) return;
            e.preventDefault();
            agregar(`${valor.texto} ${pegado}`);
          }}
          onKeyDown={(e) => {
            if (e.key === "Enter") {
              e.preventDefault();
              agregar(valor.texto);
            } else if (e.key === "Backspace" && !valor.texto && valor.correos.length) {
              onCambio({ ...valor, correos: valor.correos.slice(0, -1) });
            }
          }}
          onBlur={() => {
            if (valor.texto.trim()) agregar(valor.texto);
          }}
        />
      </div>
      <p id={`${id}-ayuda`} className="text-xs text-[color:var(--di-text-tertiary)]">
        {ayuda}
      </p>
      {mensaje ? (
        <p id={`${id}-error`} role="alert" className="text-sm font-semibold text-[color:var(--kit-rojo)]">
          {mensaje}
        </p>
      ) : null}
    </div>
  );
}
