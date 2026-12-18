"use client";

import { CircleDollarSign, FileWarning, LayoutGrid, Shield, Truck, Wrench, type LucideIcon } from "lucide-react";
import type { AlertasPorFrente } from "@/lib/flota/monitores";

export type VistaMonitor = "gerencial" | "flota360" | "soat" | "rtm" | "impuestos" | "multas";

interface DefinicionPildora {
  clave: VistaMonitor;
  etiqueta: string;
  Icono: LucideIcon;
  badgeDe?: (a: AlertasPorFrente) => number;
  tono?: "danger" | "warning";
}

const PILDORAS: DefinicionPildora[] = [
  { clave: "gerencial", etiqueta: "Gerencial", Icono: LayoutGrid },
  { clave: "flota360", etiqueta: "Flota 360°", Icono: Truck, badgeDe: (a) => a.bloqueados, tono: "danger" },
  { clave: "soat", etiqueta: "Seguros", Icono: Shield, badgeDe: (a) => a.soat, tono: "warning" },
  { clave: "rtm", etiqueta: "RTM", Icono: Wrench, badgeDe: (a) => a.rtm, tono: "warning" },
  { clave: "impuestos", etiqueta: "Impuestos", Icono: CircleDollarSign, badgeDe: (a) => a.impuestos, tono: "danger" },
  { clave: "multas", etiqueta: "Multas", Icono: FileWarning, badgeDe: (a) => a.multas, tono: "danger" },
];

export function normalizarVista(raw: string | null | undefined): VistaMonitor {
  if (raw === "flota360" || raw === "soat" || raw === "rtm" || raw === "impuestos" || raw === "multas") return raw;
  if (raw === "comparendos") return "multas";
  if (raw === "impuesto") return "impuestos";
  return "gerencial";
}

/** Barra de píldoras interactiva de los 6 lentes de monitoreo con badges vivos. */
export function BarraMonitores({
  activa,
  alertas,
  onCambiar,
}: {
  activa: VistaMonitor;
  alertas?: AlertasPorFrente;
  onCambiar: (v: VistaMonitor) => void;
}) {
  return (
    <div
      role="tablist"
      aria-label="Monitores de flota"
      className="flex flex-wrap items-center gap-2 rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-1.5"
    >
      {PILDORAS.map(({ clave, etiqueta, Icono, badgeDe, tono }) => {
        const seleccionada = activa === clave;
        const cuenta = alertas && badgeDe ? badgeDe(alertas) : 0;
        return (
          <button
            key={clave}
            role="tab"
            type="button"
            aria-selected={seleccionada}
            onClick={() => onCambiar(clave)}
            className={`inline-flex items-center gap-2 rounded-xl px-3.5 py-2 text-sm font-medium transition-colors focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--di-action)] ${
              seleccionada
                ? "bg-[var(--di-action,#0b3d6e)] text-white shadow-sm"
                : "text-[color:var(--di-text-secondary)] hover:bg-[color:var(--di-accent-soft)] hover:text-[color:var(--di-text-primary)]"
            }`}
          >
            <Icono className="size-4 shrink-0" aria-hidden="true" />
            <span>{etiqueta}</span>
            {cuenta > 0 && (
              <span
                className={`inline-flex min-w-5 items-center justify-center rounded-full px-1.5 py-0.5 text-[11px] font-semibold tabular-nums ${
                  seleccionada
                    ? "bg-white/20 text-white"
                    : tono === "danger"
                      ? "bg-red-100 text-red-700"
                      : "bg-amber-100 text-amber-800"
                }`}
              >
                {cuenta > 999 ? "999+" : cuenta.toLocaleString("es-CO")}
              </span>
            )}
          </button>
        );
      })}
    </div>
  );
}
