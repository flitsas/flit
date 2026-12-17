"use client";

import type { ReactNode } from "react";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { NIVEL_TEXTO, type Nivel } from "@/lib/activos/catalogos";

export const CAMPO = "min-h-11 w-full rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] px-3 text-sm";

export const TONO_NIVEL: Record<Nivel, StatusTone> = { alto: "danger", medio: "warning", bajo: "success" };

export const BadgeNivel = ({ nivel }: { nivel: Nivel }) => <StatusBadge tone={TONO_NIVEL[nivel]} label={NIVEL_TEXTO[nivel]} />;

export function Campo({ etiqueta, children, ayuda }: { etiqueta: string; children: ReactNode; ayuda?: string }) {
  return (
    <label className="flex flex-col gap-1 text-sm">
      {etiqueta}
      {children}
      {ayuda && <span className="text-xs text-[color:var(--di-text-tertiary)]">{ayuda}</span>}
    </label>
  );
}

export const pesos = (n: number | null) => (n === null ? "—" : new Intl.NumberFormat("es-CO", { style: "currency", currency: "COP", maximumFractionDigits: 0 }).format(n));
export const numero = (n: number | null) => (n === null ? "—" : new Intl.NumberFormat("es-CO").format(n));
export function fecha(iso: string | null): string {
  if (!iso) return "—";
  const [a, m, d] = iso.slice(0, 10).split("-");
  return `${d}/${m}/${a}`;
}
/** Texto de un campo numérico a número, o null si está vacío. */
export const aNumero = (t: string) => (t.trim() === "" ? null : Number(t.replace(/[^\d.]/g, "")));
export const hoyISO = () => new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());
