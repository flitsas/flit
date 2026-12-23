"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { PESTANAS_LISTA_CLS, pestanaClass } from "@flit/ui/Pestanas";

const SECCIONES = [
  { href: "/configuracion/alertas", etiqueta: "Alertas y canales" },
  { href: "/configuracion/nits", etiqueta: "NITs y modalidad" },
  { href: "/configuracion/consultas", etiqueta: "Consultas externas" },
  { href: "/configuracion/webhooks", etiqueta: "Webhooks" },
  { href: "/configuracion/seguimiento", etiqueta: "Seguimiento y costos" },
];

/** Navegación oficial de Configuración con pestañas del Manual UI Kit 2026 (@flit/ui/Pestanas). */
export function BarraConfiguracion() {
  const pathname = usePathname() ?? "/configuracion/alertas";
  return (
    <nav aria-label="Secciones de configuración" className={PESTANAS_LISTA_CLS}>
      {SECCIONES.map(({ href, etiqueta }) => {
        const activa = pathname.startsWith(href);
        return (
          <Link key={href} href={href} aria-current={activa ? "page" : undefined} className={pestanaClass(activa)}>
            {etiqueta}
          </Link>
        );
      })}
    </nav>
  );
}
