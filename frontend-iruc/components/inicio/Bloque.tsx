"use client";

import type { ReactNode } from "react";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { usePeriodoTexto } from "./PeriodoTexto";

/** Mismo borde y fondo que las demás tarjetas del Inicio. */
export const PANEL = "rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4";
export const AYUDA = "text-sm text-[color:var(--di-text-secondary)]";

/**
 * Tarjeta del Inicio con sus 4 estados (cargando, error con reintento, vacío y lleno). Un bloque que falla no tumba a
 * los demás: muestra su propio mensaje corto.
 */
export function Bloque({
  id,
  titulo,
  ayuda,
  status = "ready",
  vacio,
  errorMessage,
  onRetry,
  className = "",
  children,
}: {
  id: string;
  titulo: string;
  ayuda?: string;
  status?: UiStatus;
  /** Mensaje cuando no hay nada que mostrar (reemplaza al contenido). */
  vacio?: string | null;
  errorMessage?: string;
  onRetry?: () => void;
  className?: string;
  children?: ReactNode;
}) {
  const tp = usePeriodoTexto();
  return (
    <section aria-labelledby={id} className={`${PANEL} ${className}`}>
      <h2 id={id} className="text-base font-semibold">
        {tp(titulo)}
      </h2>
      {ayuda ? <p className={`mt-1 ${AYUDA}`}>{tp(ayuda)}</p> : null}
      <div className="mt-3">
        <UiStateBoundary status={status} errorMessage={errorMessage ?? "No se pudo cargar este bloque."} onRetry={onRetry}>
          {vacio ? <p className="text-sm text-[color:var(--di-text-tertiary)]">{tp(vacio)}</p> : children}
        </UiStateBoundary>
      </div>
    </section>
  );
}
