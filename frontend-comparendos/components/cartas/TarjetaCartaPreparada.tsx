"use client";

import { useId, useState, type ReactNode } from "react";
import { Icono } from "@flit/ui/Icono";
import { InlineAlert } from "@flit/ui";
import { ListaBloqueos } from "@/components/cartas/ListaBloqueos";
import { Datos } from "@/components/ui/Acordeon";
import { argumentosDe, sinValorDe, textoComparendos, textoValor } from "@/lib/armarCarta";
import type { CartaPreparada } from "@/lib/cartasDp";
import type { Bloqueo } from "@/lib/dp";
import { MEDIO_RADICACION } from "@/lib/etiquetas";
import { formatoFecha, formatoPesos } from "@/lib/format/date";
import { razonLegible } from "@/lib/decisionDp";

const ENLACE_CLS = "inline-flex min-h-9 items-center gap-1.5 text-sm font-semibold text-flit-brand-ink hover:underline focus-visible:outline-2 focus-visible:outline-offset-2";

/** Una de las cartas que saldrían: a quién, por dónde, con qué argumentos y qué comparendos lleva. */
export function TarjetaCartaPreparada({ carta, elegible, incluida, onIncluir, bloqueosDeTodas, onVer, onRevisar }: {
  carta: CartaPreparada;
  /** Con una sola carta no hay nada que elegir. */
  elegible: boolean;
  incluida: boolean;
  onIncluir: (incluir: boolean) => void;
  /** Ya dichos arriba para todas: aquí no se repiten. */
  bloqueosDeTodas: Bloqueo[];
  onVer: () => void;
  /** Volver a preguntar tras arreglar lo que la frenaba. */
  onRevisar: () => void;
}) {
  const id = useId();
  const [abierta, setAbierta] = useState(false);
  const bloqueada = carta.bloqueos.length > 0;
  const propios = carta.bloqueos.filter((b) => !bloqueosDeTodas.some((t) => t.codigo === b.codigo));
  const porCorreo = carta.canal === "Correo";
  const argumentos = argumentosDe(carta);

  return (
    <li className="flex min-w-0 flex-col gap-3 rounded-[9px] border border-border p-4">
      <div className="flex min-w-0 items-start gap-3">
        {elegible && (
          <label className="-m-2 shrink-0 p-2 pt-3">
            <input
              type="checkbox"
              className="block h-4 w-4"
              aria-label={`Incluir la carta a ${carta.organismo}${carta.partes > 1 ? `, parte ${carta.parte} de ${carta.partes}` : ""}`}
              checked={incluida && !bloqueada}
              disabled={bloqueada}
              onChange={(e) => onIncluir(e.target.checked)}
            />
          </label>
        )}
        <div className="flex min-w-0 flex-1 flex-col gap-0.5 sm:flex-row sm:items-start sm:justify-between sm:gap-4">
          <div className="min-w-0">
            <h3 className="break-words text-base font-semibold leading-snug">{carta.organismo}</h3>
            <p className="break-words text-sm text-muted-foreground">
              A nombre de {carta.propietarioNombre ?? "la empresa"} ({carta.propietarioDocumento})
              {carta.partes > 1 && (
                <span className="whitespace-nowrap">
                  {" "}
                  · Parte {carta.parte} de {carta.partes}
                </span>
              )}
            </p>
          </div>
          <p className="shrink-0 text-sm font-semibold tabular-nums sm:text-right">
            {textoComparendos(carta.total)}
            <span className="font-normal text-muted-foreground"> · {textoValor({ valor: carta.valorTotal, sinValor: sinValorDe(carta), total: carta.total })}</span>
          </p>
        </div>
      </div>

      <ListaBloqueos titulo="Esta carta no puede salir todavía" bloqueos={propios} onRevisar={onRevisar} />
      {carta.advertencias.length > 0 && (
        <InlineAlert tone="warning" compact vivo={false}>
          {carta.advertencias.join(" ")}
        </InlineAlert>
      )}

      {argumentos.length > 0 && (
        <p className="break-words text-sm">
          <span className="text-muted-foreground">Alega </span>
          {argumentos.map((a, i) => (
            <span key={a.letra}>
              {i > 0 && ", "}
              <span className="font-semibold">{a.nombre}</span>
              {carta.total > 1 && <span className="text-muted-foreground"> ({a.total === carta.total ? "todos" : a.total.toLocaleString("es-CO")})</span>}
            </span>
          ))}
          .
        </p>
      )}

      <Datos
        filas={[
          porCorreo
            ? ["Sale por correo a", <span key="d" className="break-all">{carta.correosDestino.join(", ") || "—"}</span>]
            : ["Se radica a mano por", MEDIO_RADICACION[carta.canal] ?? carta.canal],
          ...(porCorreo && carta.correosCopia.length > 0 ? [["Con copia a", <span key="c" className="break-all">{carta.correosCopia.join(", ")}</span>] as [string, ReactNode]] : []),
          ["Firma", carta.representante],
          ...(carta.anexos.length > 0 ? [["Anexos", carta.anexos.join(", ")] as [string, ReactNode]] : []),
        ]}
      />
      {!porCorreo && (carta.instrucciones || carta.enlacePortal) && (
        <p className="break-words text-sm">
          {carta.instrucciones}{" "}
          {carta.enlacePortal && (
            <a href={carta.enlacePortal} target="_blank" rel="noreferrer" className="font-semibold text-flit-brand-ink underline">
              Abrir el portal
            </a>
          )}
        </p>
      )}

      <div className="flex flex-wrap gap-x-6 gap-y-1">
        <button type="button" className={ENLACE_CLS} onClick={onVer}>
          <Icono nombre="documento" className="h-4 w-4" />
          Ver cómo llegaría
        </button>
        <button type="button" className={ENLACE_CLS} aria-expanded={abierta} aria-controls={id} onClick={() => setAbierta((v) => !v)}>
          <Icono nombre="abajo" className={`h-4 w-4 transition motion-reduce:transition-none ${abierta ? "rotate-180" : ""}`} />
          {abierta ? "Ocultar" : "Ver"} {carta.total === 1 ? "el comparendo" : `los ${textoComparendos(carta.total)}`}
        </button>
      </div>
      <div id={id} hidden={!abierta}>
        {abierta && (
          <ul className="flex max-h-80 flex-col divide-y divide-border overflow-y-auto border-t border-border">
            {carta.comparendos.map((c) => (
              <li key={c.comparendoId} className="flex min-w-0 flex-col gap-1 py-2 pr-2 text-sm">
                <p className="flex flex-wrap gap-x-3">
                  <span className="break-all font-mono">{c.numero}</span>
                  {c.placa && <span className="font-semibold">{c.placa}</span>}
                  <span className="text-muted-foreground">{formatoFecha(c.fecha)}</span>
                  {c.codigo && <span className="text-muted-foreground">{c.codigo}</span>}
                  <span className="tabular-nums text-muted-foreground">{formatoPesos(c.valor)}</span>
                </p>
                {c.argumentos.map((a) => (
                  <p key={a.letra} className="break-words text-xs text-muted-foreground">
                    <span className="font-semibold text-foreground">{a.nombre}.</span> {razonLegible(a.razon, null)}
                  </p>
                ))}
              </li>
            ))}
          </ul>
        )}
      </div>
    </li>
  );
}
