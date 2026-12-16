"use client";

import { StatusBadge } from "@flit/ui";
import { useSesion } from "@/components/ComparendosShell";
import { BOTON_PRIMARIO_CLS } from "@/components/ui/estilos";
import { formatoFecha } from "@/lib/format/date";
import { botonDelPaso, contextoDelPaso, URGENCIA, type DestinoPaso } from "@/lib/siguientePaso";
import type { DetalleComparendo } from "@/lib/tipos";

/**
 * Frente 4: «Qué conviene hacer». Una sola acción operativa (la calcula el servidor) con su botón, que salta a la sección
 * donde ya vive la acción y la resalta; no abre ventanas. Sin botón: solo lectura, sin permiso o sin la capacidad. El alto
 * se reserva (sale con el detalle, sin segunda llamada). Nada de consejo legal.
 */
export function TarjetaSiguientePaso({ d, soloLectura, onIr }: { d: DetalleComparendo; soloLectura: boolean; onIr: (destino: DestinoPaso, etiqueta: string) => void }) {
  const { sesion } = useSesion();
  const p = d.siguientePaso;
  if (!p) return null;
  const urgencia = URGENCIA[p.urgencia];
  const boton = botonDelPaso(p.codigo, p.seccion, sesion, soloLectura);
  const contexto = contextoDelPaso(d, formatoFecha);
  return (
    <section
      aria-labelledby="detalle-siguiente-paso-titulo"
      data-testid="detalle-siguiente-paso"
      className="flex min-h-[88px] flex-col gap-2 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4 sm:flex-row sm:items-center sm:justify-between sm:gap-4"
    >
      <div className="flex min-w-0 flex-col gap-1">
        <div className="flex items-center gap-2">
          <h2 id="detalle-siguiente-paso-titulo" className="m-0 text-xs font-semibold uppercase tracking-wide text-muted-foreground">
            Qué conviene hacer
          </h2>
          <StatusBadge label={urgencia.texto} tone={urgencia.tono} />
        </div>
        <p className="m-0 break-words text-base font-semibold">{p.texto}</p>
        {p.ademas && <p className="m-0 break-words text-sm font-medium">Además: {p.ademas.charAt(0).toLowerCase() + p.ademas.slice(1)}</p>}
        {contexto && <p className="m-0 text-sm text-muted-foreground">{contexto}</p>}
      </div>
      {boton && (
        <button type="button" className={`${BOTON_PRIMARIO_CLS} shrink-0 self-start sm:self-center`} onClick={() => onIr(boton.destino, boton.etiqueta)}>
          {boton.etiqueta}
        </button>
      )}
    </section>
  );
}
