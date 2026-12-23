"use client";

import { PESTANAS_LISTA_CLS, pestanaClass } from "@flit/ui/Pestanas";
import type { AlertasPorFrente } from "@/lib/flota/monitores";

export type VistaMonitor = "gerencial" | "flota360" | "soat" | "rtm" | "impuestos" | "multas";

interface DefinicionPildora {
  clave: VistaMonitor;
  etiqueta: string;
  badgeDe?: (a: AlertasPorFrente) => number;
  tono?: "danger" | "warning";
}

const PILDORAS: DefinicionPildora[] = [
  { clave: "gerencial", etiqueta: "Gerencial" },
  { clave: "flota360", etiqueta: "Flota 360°", badgeDe: (a) => a.bloqueados, tono: "danger" },
  { clave: "soat", etiqueta: "Seguros", badgeDe: (a) => a.soat, tono: "warning" },
  { clave: "rtm", etiqueta: "RTM", badgeDe: (a) => a.rtm, tono: "warning" },
  { clave: "impuestos", etiqueta: "Impuestos", badgeDe: (a) => a.impuestos, tono: "danger" },
  { clave: "multas", etiqueta: "Multas", badgeDe: (a) => a.multas, tono: "danger" },
];

export function normalizarVista(raw: string | null | undefined): VistaMonitor {
  if (raw === "flota360" || raw === "soat" || raw === "rtm" || raw === "impuestos" || raw === "multas") return raw;
  if (raw === "comparendos") return "multas";
  if (raw === "impuesto") return "impuestos";
  return "gerencial";
}

/** Barra de pestañas oficial del Manual UI Kit 2026 (@flit/ui/Pestanas) para los 6 lentes de monitoreo con contadores vivos. */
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
    <div role="tablist" aria-label="Monitores de flota" className={PESTANAS_LISTA_CLS}>
      {PILDORAS.map(({ clave, etiqueta, badgeDe, tono }) => {
        const seleccionada = activa === clave;
        const cuenta = alertas && badgeDe ? badgeDe(alertas) : 0;
        return (
          <button
            key={clave}
            role="tab"
            type="button"
            aria-selected={seleccionada}
            onClick={() => onCambiar(clave)}
            className={pestanaClass(seleccionada, "inline-flex items-center gap-2")}
          >
            <span>{etiqueta}</span>
            {cuenta > 0 && (
              <span
                className="inline-flex min-w-5 items-center justify-center rounded-full px-1.5 py-0.5 text-[11px] font-semibold normal-case tracking-normal tabular-nums"
                style={{
                  background: tono === "danger" ? "var(--badge-danger-bg)" : "var(--badge-warning-bg)",
                  color: tono === "danger" ? "var(--badge-danger-fg)" : "var(--badge-warning-fg)",
                  border: `1px solid ${tono === "danger" ? "var(--badge-danger-border)" : "var(--badge-warning-border)"}`,
                }}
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
