"use client";

import { useId, useState, useSyncExternalStore, type ComponentType } from "react";
import { createPortal } from "react-dom";
import { ChevronsRight } from "lucide-react";
import { iconoComo, type IconoComoProps } from "@flit/ui/iconoComo";
import type { StatusTone } from "@flit/ui/StatusBadge";
import type { AvanceCeldas, Grilla } from "@/lib/tablero/api";
import { ContadorConsultas } from "./ContadorConsultas";
import { EstadoGlobal, vistaEstadoLote } from "./EstadoGlobal";

const ICONO: Record<StatusTone, ComponentType<IconoComoProps>> = {
  info: iconoComo("reloj"),
  warning: iconoComo("alerta"),
  success: iconoComo("check"),
  danger: iconoComo("cerrar"),
  neutral: iconoComo("archivo"),
};

export interface AvanceLoteFlotanteProps {
  grilla: Grilla;
  sondeando: boolean;
  avance: AvanceCeldas | null;
  errorLectura: boolean;
  onReintentar: () => void;
}

/**
 * Avance del lote en una tarjeta flotante, el mismo sitio que la descarga masiva de consolidados de Trámites:
 * arriba a la derecha, sin ocupar la grilla. El contenido es el de siempre (estado, vehículos y consultas).
 * «Minimizar el avance del lote» lo desliza y deja una pestaña con el porcentaje de vehículos.
 * Va en un portal de `document.body` con z-50: dentro del scroll de la suite la barra (z-40) y las columnas
 * fijas de la grilla (z-20) lo tapaban al desplazar.
 */
/** En el servidor es falso; en el navegador, verdadero. Así el portal no se pinta en el HTML inicial. */
function useEnCliente(): boolean {
  return useSyncExternalStore(
    () => () => {},
    () => true,
    () => false,
  );
}

export function AvanceLoteFlotante({ grilla, sondeando, avance, errorLectura, onReintentar }: AvanceLoteFlotanteProps) {
  const cardId = useId();
  const [minimizado, setMinimizado] = useState(false);
  const enCliente = useEnCliente();
  const { texto, tono } = vistaEstadoLote(grilla.estado, grilla.estado_etiqueta);
  const { vehiculos, terminados } = grilla.avance;
  const porcentaje = vehiculos > 0 ? Math.floor(Math.min(100, (terminados / vehiculos) * 100)) : 0;
  const oculto = minimizado ? { inert: true as const, "aria-hidden": true as const } : {};
  const Icono = ICONO[tono];

  if (!enCliente) return null;

  return createPortal(
    <div className="pointer-events-none fixed inset-x-0 top-16 z-50 flex justify-end overflow-x-clip px-4 pt-3 md:px-6">
      <section
        id={cardId}
        aria-label="Avance del lote"
        data-tone={tono}
        data-minimizado={minimizado ? "true" : "false"}
        className={`pointer-events-auto w-full max-w-md rounded-xl border bg-card px-3 py-2 shadow-[var(--shadow-card)] motion-safe:transition-[transform,opacity] motion-safe:duration-200 motion-safe:ease-out motion-reduce:transition-none ${
          minimizado ? "pointer-events-none translate-x-[calc(100%+1.5rem)] opacity-0" : "translate-x-0 opacity-100"
        }`}
        style={{
          backgroundImage: `linear-gradient(var(--badge-${tono}-bg), var(--badge-${tono}-bg))`,
          borderColor: `var(--badge-${tono}-border)`,
        }}
      >
        <div className="mb-2 flex items-center gap-2">
          <Icono className="h-4 w-4 shrink-0" style={{ color: `var(--badge-${tono}-fg)` }} aria-hidden="true" />
          <h2 className="min-w-0 flex-1 text-xs font-semibold leading-tight" style={{ color: `var(--badge-${tono}-fg)` }}>
            Avance del lote
          </h2>
          <button
            {...oculto}
            type="button"
            onClick={() => setMinimizado(true)}
            aria-label="Minimizar el avance del lote"
            aria-expanded={!minimizado}
            aria-controls={cardId}
            className="-my-1 -mr-1 inline-flex h-6 w-6 shrink-0 items-center justify-center rounded-full text-flit-primary/70 transition hover:bg-flit-brand/10 hover:text-flit-brand focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
          >
            <ChevronsRight className="h-4 w-4" aria-hidden="true" />
          </button>
        </div>
        <div {...oculto} className="flex flex-col gap-3">
          <EstadoGlobal grilla={grilla} sondeando={sondeando} />
          <ContadorConsultas avance={avance} errorLectura={errorLectura} onReintentar={onReintentar} compacto />
        </div>
      </section>
      {minimizado ? (
        <button
          type="button"
          onClick={() => setMinimizado(false)}
          aria-label={`Mostrar el avance del lote — ${texto}, ${porcentaje} %`}
          aria-expanded={false}
          title="Avance del lote"
          className="pointer-events-auto absolute right-0 top-3 flex h-14 w-10 flex-col items-center justify-center gap-0.5 rounded-l-xl border border-r-0 bg-card text-xs font-semibold tabular-nums shadow-[var(--shadow-card)] focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
          style={{
            backgroundImage: `linear-gradient(var(--badge-${tono}-bg), var(--badge-${tono}-bg))`,
            borderColor: `var(--badge-${tono}-border)`,
            color: `var(--badge-${tono}-fg)`,
          }}
        >
          <Icono className="h-4 w-4 shrink-0" aria-hidden="true" />
          <span aria-hidden="true">{porcentaje}%</span>
        </button>
      ) : null}
    </div>,
    document.body,
  );
}
