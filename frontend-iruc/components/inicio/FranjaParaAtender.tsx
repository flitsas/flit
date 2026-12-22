"use client";

import { useState } from "react";
import { Button } from "@flit/ui/Button";
import { Icono } from "@flit/ui/Icono";
import { MAX_RENGLONES, type Pendiente } from "@/lib/inicio/analisis";

/**
 * «Para atender»: lo que pide una acción de la persona, de lo más urgente a lo menos. Solo se pinta si hay algo.
 * Muestra 3 renglones; el resto se despliega con «Ver los N pendientes».
 */
export function FranjaParaAtender({
  pendientes,
  onAccion,
  titulo = "Para atender",
}: {
  pendientes: Pendiente[];
  onAccion: (p: Pendiente) => void;
  titulo?: string;
}) {
  const [todos, setTodos] = useState(false);
  if (pendientes.length === 0) return null;
  const visibles = todos ? pendientes : pendientes.slice(0, MAX_RENGLONES);
  return (
    <section
      aria-labelledby="titulo-para-atender"
      role="status"
      className="overflow-hidden rounded-[18px] border border-[#f9ac00] bg-[var(--di-surface-elevated)]"
    >
      <div className="flex flex-wrap items-center justify-between gap-2 bg-[#fff1cc] px-5 py-3">
        <h2 id="titulo-para-atender" className="text-base font-bold">
          {titulo}
        </h2>
        <span className="text-sm">{pendientes.length === 1 ? "1 pendiente" : `${pendientes.length} pendientes, de lo más urgente a lo menos`}</span>
      </div>
      <ul className="m-0 list-none p-0">
        {visibles.map((p) => (
          <li
            key={p.id}
            className="grid items-center gap-x-6 gap-y-2 border-t border-[color:var(--di-border)] px-5 py-3.5 md:grid-cols-[40px_minmax(0,1fr)_170px_150px]"
          >
            <span
              aria-hidden="true"
              className={`flex h-9 w-9 items-center justify-center rounded-full ${p.severidad === "peligro" ? "bg-[rgba(255,78,0,.12)] text-[#c2410c]" : "bg-[rgba(249,172,0,.18)] text-[#b45309]"}`}
            >
              <Icono nombre={p.severidad === "peligro" ? "alerta" : p.tipo === "vence" ? "reloj" : "medidor"} size={20} />
            </span>
            <div className="min-w-0">
              <p className="text-sm font-semibold">{p.titulo}</p>
              <p className="text-sm text-[color:var(--di-text-secondary)]">{p.detalle}</p>
            </div>
            <div className="min-w-0">
              <div
                role="progressbar"
                aria-label={p.titulo}
                aria-valuenow={p.barra.pct}
                aria-valuemin={0}
                aria-valuemax={100}
                aria-valuetext={p.barra.texto}
                data-severidad={p.severidad}
                className="h-2 w-full overflow-hidden rounded-full bg-[var(--kit-fondo)]"
              >
                <div
                  data-parte="relleno"
                  style={{ width: `${p.barra.pct}%` }}
                  className={`h-full rounded-full ${p.severidad === "peligro" ? "bg-[color:var(--kit-naranja-boton)]" : "bg-[#f9ac00]"}`}
                />
              </div>
              <p className="mt-1 text-xs text-[color:var(--di-text-secondary)]">{p.barra.texto}</p>
            </div>
            <div className="md:justify-self-end">
              {p.accion ? (
                <Button size="sm" variant="secondary" onClick={() => onAccion(p)}>
                  {p.accion.texto}
                </Button>
              ) : null}
            </div>
          </li>
        ))}
      </ul>
      {pendientes.length > MAX_RENGLONES ? (
        <div className="flex justify-end border-t border-[color:var(--di-border)] px-5 py-2.5">
          <Button size="sm" variant="secondary" onClick={() => setTodos((v) => !v)} aria-expanded={todos}>
            {todos ? "Ver menos" : `Ver los ${pendientes.length} pendientes`}
          </Button>
        </div>
      ) : null}
    </section>
  );
}
