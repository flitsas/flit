"use client";

import type { ReactNode } from "react";
import { SuiteShell, type NavCatalog, type ShellUser } from "@flit/shell/SuiteShell";

export interface UsuarioShell extends ShellUser {
  permissions: string[];
  roles: string[];
  isSuperAdmin: boolean;
}

/**
 * Módulos del producto. El esqueleto no define ninguno todavía: el dock solo muestra el botón de inicio. Cada módulo
 * de negocio se agrega aquí como sección + ítem con el permiso que lo muestra (la API vuelve a exigirlo).
 */
export const NAV: NavCatalog = { sections: [], items: [] };

/** Barra y dock de la suite para IRUC. */
export function IrucShell({ user, tramitesUrl, children }: { user: UsuarioShell; tramitesUrl: string; children: ReactNode }) {
  return (
    <SuiteShell productCode="iruc" productName="IRUC" nav={NAV} user={user} accountUrl={tramitesUrl} layout="app">
      <div className="flex min-h-full flex-col gap-4 px-4 pt-6 text-flit-primary md:px-6">{children}</div>
    </SuiteShell>
  );
}
