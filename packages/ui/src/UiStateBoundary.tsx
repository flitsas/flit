"use client";

import type { ReactNode } from "react";
import { Icono } from "@flit/ui/Icono";
import { cn } from "./cn";
import { IconoAviso } from "./IconoAviso";
import { VehicleLoader } from "./Loader";

// Wrapper reutilizable de los 4 estados UI (HU #10194, AC7): cargando (skeleton),
// vacío (con CTA opcional), error (con reintentar) y contenido lleno.
export type UiStatus = "loading" | "empty" | "error" | "ready";

export interface UiStateBoundaryProps {
  status: UiStatus;
  children?: ReactNode;
  /** Texto del estado vacío. */
  emptyMessage?: string;
  /** CTA opcional del estado vacío. */
  emptyCta?: ReactNode;
  /** Mensaje del estado de error. */
  errorMessage?: string;
  /** Handler de reintento (estado error). */
  onRetry?: () => void;
  /** Número de filas del skeleton de carga. */
  skeletonRows?: number;
  className?: string;
}

export function UiStateBoundary({
  status,
  children,
  emptyMessage = "No hay información para mostrar.",
  emptyCta,
  errorMessage = "Ocurrió un error al cargar la información.",
  onRetry,
  className,
}: UiStateBoundaryProps) {
  if (status === "loading") {
    return (
      // Mismo cargador que Trámites (pista azul + línea y vehículo girando). `skeletonRows` se conserva por
      // compatibilidad de la API; ya no pinta barras.
      <div className={className} aria-busy="true" aria-live="polite" data-testid="ui-loading">
        <VehicleLoader label="Cargando…" />
      </div>
    );
  }

  if (status === "error") {
    return (
      <div
        className={cn(
          "flex flex-col items-center justify-center gap-3 rounded-2xl border p-8 text-center",
          className,
        )}
        role="alert"
        data-testid="ui-error"
      >
        <IconoAviso tipo="error" className="h-8 w-8" />
        <p className="text-sm font-medium">{errorMessage}</p>
        {onRetry && (
          <button
            type="button"
            onClick={onRetry}
            className="flex items-center gap-2 rounded-xl px-4 py-2 text-xs font-semibold text-white"
            style={{ background: "var(--gradient-action)", boxShadow: "var(--shadow-button)" }}
          >
            <Icono nombre="reintento" className="h-3.5 w-3.5" /> Reintentar
          </button>
        )}
      </div>
    );
  }

  if (status === "empty") {
    return (
      <div
        className={cn(
          "flex flex-col items-center justify-center gap-3 rounded-2xl border p-8 text-center",
          className,
        )}
        data-testid="ui-empty"
      >
        <Icono nombre="radicacion" className="h-8 w-8 opacity-50" />
        <p className="text-sm opacity-70">{emptyMessage}</p>
        {emptyCta}
      </div>
    );
  }

  return <>{children}</>;
}
