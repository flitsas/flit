"use client";

import type { ReactNode } from "react";
import { SuiteShell, type NavCatalog, type ShellUser } from "@flit/shell/SuiteShell";
import { DrFlitMount, cerrarSesionConDrFlit } from "@/components/DrFlitMount";
import { iconoComo } from "@flit/ui/iconoComo";
import { rutaKit } from "@flit/ui/iconos-mapas";
import { CampanaAvisosFlotas } from "@/components/CampanaAvisosFlotas";

export interface UsuarioShell extends ShellUser {
  permissions: string[];
  roles: string[];
  isSuperAdmin: boolean;
  tenantId?: string | null;
  entityType?: string | null;
}

/**
 * Módulos de Flotas en el dock equilibrado (estándar Suite FLIT):
 * Izquierda (operación): Flota/Monitores, Activos, Contratos.
 * Derecha (gestión y parametrización): Conductores, PESV, Configuración.
 */
export const NAV: NavCatalog = {
  sections: [
    { id: "flota", label: "Flota", icon: iconoComo("placa"), side: "left", ilustracion: rutaKit("modulo/consulta-placa") },
    { id: "activos", label: "Activos", icon: iconoComo("escudo"), side: "left", ilustracion: rutaKit("modulo/diagnostico") },
    { id: "contratos", label: "Contratos", icon: iconoComo("documento"), side: "left", ilustracion: rutaKit("modulo/pagos") },
    { id: "conductores", label: "Conductores", icon: iconoComo("usuarios"), side: "right", ilustracion: rutaKit("modulo/colaboradores") },
    { id: "pesv", label: "PESV", icon: iconoComo("reportes"), side: "right", ilustracion: rutaKit("modulo/reportes") },
    { id: "configuracion", label: "Configuración", icon: iconoComo("ajustes"), side: "right", ilustracion: rutaKit("modulo/configuracion") },
  ],
  items: [
    { key: "monitores", label: "Flota y Monitores", href: "/monitores", section: "flota", icon: iconoComo("placa"), ilustracion: rutaKit("modulo/consulta-placa"), permission: "flotas.flota.ver" },
    { key: "activos", label: "Riesgo de activos", href: "/activos", section: "activos", icon: iconoComo("escudo"), permission: "flotas.activos.ver" },
    { key: "activos-conciliacion", label: "Conciliación del inventario", href: "/activos/conciliacion", section: "activos", icon: iconoComo("documento"), permission: "flotas.activos.ver" },
    { key: "siniestros", label: "Siniestros", href: "/activos/siniestros", section: "activos", icon: iconoComo("alerta"), permission: "flotas.activos.ver" },
    { key: "mantenimientos", label: "Mantenimientos", href: "/activos/mantenimientos", section: "activos", icon: iconoComo("ajustes"), permission: "flotas.activos.ver" },
    { key: "contratos", label: "Contratos", href: "/contratos", section: "contratos", icon: iconoComo("documento"), permission: "flotas.contratos.ver" },
    { key: "recobro", label: "Recobro", href: "/contratos/recobro", section: "contratos", icon: iconoComo("pago"), permission: "flotas.contratos.ver" },
    { key: "cumplimiento", label: "Cumplimiento", href: "/contratos/cumplimiento", section: "contratos", icon: iconoComo("reportes"), permission: "flotas.contratos.ver" },
    { key: "conductores", label: "Conductores", href: "/conductores", section: "conductores", icon: iconoComo("usuarios"), ilustracion: rutaKit("modulo/colaboradores"), permission: "flotas.conductores.ver" },
    { key: "pesv", label: "Plan de seguridad vial", href: "/pesv", section: "pesv", icon: iconoComo("escudo"), permission: "flotas.pesv.ver" },
    { key: "pesv-plan", label: "Metas y plan anual", href: "/pesv/plan", section: "pesv", icon: iconoComo("documento"), permission: "flotas.pesv.ver" },
    { key: "pesv-indicadores", label: "Indicadores", href: "/pesv/indicadores", section: "pesv", icon: iconoComo("reportes"), permission: "flotas.pesv.ver" },
    { key: "config-alertas", label: "Reglas y canales de alertas", href: "/configuracion/alertas", section: "configuracion", icon: iconoComo("alerta"), permission: "flotas.flota.ver" },
    { key: "config-nits", label: "NITs y modalidad de flota", href: "/configuracion/nits", section: "configuracion", icon: iconoComo("documento"), permission: "flotas.flota.ver" },
    { key: "config-consultas", label: "Consultas externas (Solo Flotas)", href: "/configuracion/consultas", section: "configuracion", icon: iconoComo("consulta"), permission: "flotas.flota.ver" },
    { key: "config-webhooks", label: "Integraciones y Webhooks", href: "/configuracion/webhooks", section: "configuracion", icon: iconoComo("ajustes"), permission: "flotas.flota.gestionar" },
    { key: "config-seguimiento", label: "Seguimiento y costos", href: "/configuracion/seguimiento", section: "configuracion", icon: iconoComo("reportes"), permission: "flotas.flota.ver" },
  ],
};

/** Barra y dock de la suite para Flotas. */
export function FlotasShell({ user, tramitesUrl, children }: { user: UsuarioShell; tramitesUrl: string; children: ReactNode }) {
  return (
    <SuiteShell
      productCode="flotas"
      productName="Flotas"
      nav={NAV}
      user={user}
      accountUrl={tramitesUrl}
      layout="app"
      dockDistribucion="equilibrada"
      headerActions={<CampanaAvisosFlotas />}
      onLogout={cerrarSesionConDrFlit}
      overlay={<DrFlitMount user={user} />}
    >
      <div className="flex min-h-full flex-col gap-4 px-4 pt-6 text-flit-primary md:px-6">{children}</div>
    </SuiteShell>
  );
}
