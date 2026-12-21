"use client";

import type { ReactNode } from "react";
import { SuiteShell, type NavCatalog, type ShellUser } from "@flit/shell/SuiteShell";
import { DrFlitMount, cerrarSesionConDrFlit } from "@/components/DrFlitMount";
import { iconoComo } from "@flit/ui/iconoComo";

export interface UsuarioShell extends ShellUser {
  permissions: string[];
  roles: string[];
  isSuperAdmin: boolean;
  tenantId?: string | null;
  entityType?: string | null;
}

/**
 * Módulos del producto, en el dock. Cada entrada nombra el permiso que la muestra; la API vuelve a exigirlo.
 * - Catálogo y Plantilla de avisos: solo Super Admin (la política iruc.superadmin del backend). El permiso
 *   `iruc.catalogo.gestionar` no lo tiene nadie: el Super Admin ve todo por @flit/shell, los demás no lo ven.
 * - Consulta rápida, Historial y Reportes: cualquier usuario del producto. Reportes se restringe por compañía en la API.
 */
export const NAV: NavCatalog = {
  sections: [
    { id: "consulta", label: "Consulta rápida", icon: iconoComo("escudo"), side: "left" },
    { id: "historial", label: "Historial", icon: iconoComo("reloj"), side: "left" },
    { id: "reportes", label: "Reportes", icon: iconoComo("reportes"), side: "left" },
    { id: "catalogo", label: "Catálogo", icon: iconoComo("documento"), side: "right" },
    { id: "avisos", label: "Avisos", icon: iconoComo("correo"), side: "right" },
    { id: "habilitaciones", label: "Clientes", icon: iconoComo("usuarios"), side: "right" },
  ],
  items: [
    { key: "catalogo", label: "Catálogo de servicios", href: "/catalogo", section: "catalogo", icon: iconoComo("documento"), permission: "iruc.catalogo.gestionar" },
    { key: "consulta", label: "Consulta rápida", href: "/consulta", section: "consulta", icon: iconoComo("escudo") },
    { key: "historial", label: "Historial de consultas", href: "/historial", section: "historial", icon: iconoComo("reloj") },
    { key: "avisos", label: "Plantilla de avisos", href: "/avisos", section: "avisos", icon: iconoComo("correo"), permission: "iruc.catalogo.gestionar" },
    { key: "habilitaciones", label: "Clientes habilitados", href: "/habilitaciones", section: "habilitaciones", icon: iconoComo("usuarios"), permission: "iruc.catalogo.gestionar" },
    { key: "integracion", label: "Integración API", href: "/integracion", section: "habilitaciones", icon: iconoComo("integraciones"), permission: "iruc.integracion.ver" },
    { key: "reportes", label: "Reportes", href: "/reportes", section: "reportes", icon: iconoComo("reportes") },
  ],
};

/** Barra y dock de la suite para IRUC. */
export function IrucShell({ user, tramitesUrl, children }: { user: UsuarioShell; tramitesUrl: string; children: ReactNode }) {
  return (
    <SuiteShell
      productCode="iruc"
      productName="IRUC"
      nav={NAV}
      user={user}
      accountUrl={tramitesUrl}
      layout="app"
      dockDistribucion="equilibrada"
      onLogout={cerrarSesionConDrFlit}
      overlay={<DrFlitMount user={user} />}
    >
      <div className="flex min-h-full flex-col gap-4 px-4 pt-6 text-flit-primary md:px-6">{children}</div>
    </SuiteShell>
  );
}
