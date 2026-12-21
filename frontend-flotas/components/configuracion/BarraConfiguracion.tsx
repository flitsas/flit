"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { Activity, Bell, Building2, Globe, Webhook } from "lucide-react";

const SECCIONES = [
  { href: "/configuracion/alertas", etiqueta: "Alertas y canales", Icono: Bell },
  { href: "/configuracion/nits", etiqueta: "NITs y modalidad", Icono: Building2 },
  { href: "/configuracion/consultas", etiqueta: "Consultas externas (Solo Flotas)", Icono: Globe },
  { href: "/configuracion/webhooks", etiqueta: "Integraciones y Webhooks", Icono: Webhook },
  { href: "/configuracion/seguimiento", etiqueta: "Seguimiento y costos", Icono: Activity },
];

/** Panel unificado de navegación dentro de Configuración (Oleada 1 — Entregable 1.3). */
export function BarraConfiguracion() {
  const pathname = usePathname() ?? "/configuracion/alertas";
  return (
    <nav
      aria-label="Secciones de configuración"
      className="flex flex-wrap gap-2 rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-1.5"
    >
      {SECCIONES.map(({ href, etiqueta, Icono }) => {
        const activa = pathname.startsWith(href);
        return (
          <Link
            key={href}
            href={href}
            aria-current={activa ? "page" : undefined}
            className={`inline-flex items-center gap-2 rounded-xl px-3.5 py-2 text-xs font-medium transition ${
              activa
                ? "bg-[var(--di-action,#0b3d6e)] text-white shadow-sm"
                : "text-[color:var(--di-text-secondary)] hover:bg-[color:var(--di-accent-soft)] hover:text-[color:var(--di-text-primary)]"
            }`}
          >
            <Icono className="size-3.5 shrink-0" aria-hidden="true" />
            <span>{etiqueta}</span>
          </Link>
        );
      })}
    </nav>
  );
}
