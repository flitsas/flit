"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";

const PESTAÑAS = [
  { href: "/activos", etiqueta: "Riesgo por vehículo", exacto: true },
  { href: "/activos/conciliacion", etiqueta: "Conciliación del inventario" },
  { href: "/activos/siniestros", etiqueta: "Siniestros" },
  { href: "/activos/mantenimientos", etiqueta: "Mantenimientos" },
  { href: "/contratos/cumplimiento", etiqueta: "Cumplimiento por contrato" },
];

/** Navegación interna de los 5 submenús de Activos. */
export function BarraActivos() {
  const pathname = usePathname() ?? "/activos";
  return (
    <nav aria-label="Submenú de Activos" className="flex flex-wrap gap-2 rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-1.5">
      {PESTAÑAS.map((p) => {
        const activa = p.exacto ? pathname === p.href : pathname.startsWith(p.href);
        return (
          <Link
            key={p.href}
            href={p.href}
            className={`rounded-xl px-3.5 py-2 text-xs font-medium transition ${
              activa
                ? "bg-[var(--di-action,#0b3d6e)] text-white shadow-sm"
                : "text-[color:var(--di-text-secondary)] hover:bg-[color:var(--di-accent-soft)] hover:text-[color:var(--di-text-primary)]"
            }`}
          >
            {p.etiqueta}
          </Link>
        );
      })}
    </nav>
  );
}
