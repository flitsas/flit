"use client";

import type { ReactNode } from "react";
import { SuiteShell, type NavCatalog, type ShellUser } from "@flit/shell/SuiteShell";
import { iconoComo } from "@flit/ui/iconoComo";

export interface UsuarioShell extends ShellUser {
  permissions: string[];
  roles: string[];
  isSuperAdmin: boolean;
}

/** Módulos del producto, en el dock. Cada entrada nombra el permiso que la muestra; la API vuelve a exigirlo. */
export const NAV: NavCatalog = {
  sections: [
    { id: "flota", label: "Flota", icon: iconoComo("placa"), side: "left" },
    { id: "activos", label: "Activos", icon: iconoComo("escudo"), side: "left" },
    { id: "contratos", label: "Contratos", icon: iconoComo("documento"), side: "left" },
    { id: "conductores", label: "Conductores", icon: iconoComo("placa"), side: "left" },
    { id: "pesv", label: "PESV", icon: iconoComo("reportes"), side: "left" },
  ],
  items: [
    { key: "flota", label: "Flota", href: "/flota", section: "flota", icon: iconoComo("placa"), permission: "flotas.flota.ver" },
    { key: "monitores", label: "Monitores", href: "/monitores", section: "flota", icon: iconoComo("reportes"), permission: "flotas.flota.ver" },
    { key: "alertas", label: "Alertas de vencimientos", href: "/alertas", section: "flota", icon: iconoComo("alerta"), permission: "flotas.flota.ver" },
    { key: "integraciones", label: "Integraciones", href: "/integraciones", section: "flota", icon: iconoComo("ajustes"), permission: "flotas.flota.ver" },
    { key: "activos", label: "Riesgo de activos", href: "/activos", section: "activos", icon: iconoComo("escudo"), permission: "flotas.activos.ver" },
    { key: "siniestros", label: "Siniestros", href: "/activos/siniestros", section: "activos", icon: iconoComo("alerta"), permission: "flotas.activos.ver" },
    { key: "mantenimientos", label: "Mantenimientos", href: "/activos/mantenimientos", section: "activos", icon: iconoComo("ajustes"), permission: "flotas.activos.ver" },
    { key: "contratos", label: "Contratos", href: "/contratos", section: "contratos", icon: iconoComo("documento"), permission: "flotas.contratos.ver" },
    { key: "recobro", label: "Recobro", href: "/contratos/recobro", section: "contratos", icon: iconoComo("pago"), permission: "flotas.contratos.ver" },
    { key: "cumplimiento", label: "Cumplimiento", href: "/contratos/cumplimiento", section: "contratos", icon: iconoComo("reportes"), permission: "flotas.contratos.ver" },
    { key: "conductores", label: "Conductores", href: "/conductores", section: "conductores", icon: iconoComo("placa"), permission: "flotas.conductores.ver" },
    { key: "pesv", label: "Plan de seguridad vial", href: "/pesv", section: "pesv", icon: iconoComo("escudo"), permission: "flotas.pesv.ver" },
    { key: "pesv-plan", label: "Metas y plan anual", href: "/pesv/plan", section: "pesv", icon: iconoComo("documento"), permission: "flotas.pesv.ver" },
    { key: "pesv-indicadores", label: "Indicadores", href: "/pesv/indicadores", section: "pesv", icon: iconoComo("reportes"), permission: "flotas.pesv.ver" },
  ],
};

/** Barra y dock de la suite para Flotas. */
export function FlotasShell({ user, tramitesUrl, children }: { user: UsuarioShell; tramitesUrl: string; children: ReactNode }) {
  return (
    <SuiteShell productCode="flotas" productName="Flotas" nav={NAV} user={user} accountUrl={tramitesUrl} layout="app" dockDistribucion="equilibrada">
      <div className="flex min-h-full flex-col gap-4 px-4 pt-6 text-flit-primary md:px-6">{children}</div>
    </SuiteShell>
  );
}
