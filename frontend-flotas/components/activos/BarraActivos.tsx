"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { PESTANAS_LISTA_CLS, pestanaClass } from "@flit/ui/Pestanas";

const PESTANAS = [
  { href: "/activos", etiqueta: "Riesgo por vehículo", exacto: true },
  { href: "/activos/conciliacion", etiqueta: "Conciliación" },
  { href: "/activos/siniestros", etiqueta: "Siniestros" },
  { href: "/activos/mantenimientos", etiqueta: "Mantenimientos" },
  { href: "/contratos/cumplimiento", etiqueta: "Cumplimiento por contrato" },
];

/** Navegación interna de Activos con pestañas oficiales del Manual UI Kit 2026 (@flit/ui/Pestanas). */
export function BarraActivos() {
  const pathname = usePathname() ?? "/activos";
  return (
    <nav aria-label="Submenú de Activos" className={PESTANAS_LISTA_CLS}>
      {PESTANAS.map((p) => {
        const activa = p.exacto ? pathname === p.href : pathname.startsWith(p.href);
        return (
          <Link key={p.href} href={p.href} aria-current={activa ? "page" : undefined} className={pestanaClass(activa)}>
            {p.etiqueta}
          </Link>
        );
      })}
    </nav>
  );
}
