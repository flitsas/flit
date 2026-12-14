"use client";

// Barra de pestañas de Reportes: copia del patrón de Trámites (`frontend/components/atom/modules/_reportes/ReportesTabBar.tsx`).
// Solo cambia el origen: frontend-iruc no puede importar de `frontend/`. Las clases vienen de @flit/ui/Pestanas.
import { PESTANAS_LISTA_CLS, pestanaClass } from "@flit/ui/Pestanas";

export interface ReportesTabItem {
  id: string;
  label: string;
}

export interface ReportesTabBarProps {
  tabs: ReportesTabItem[];
  activeId: string;
  onChange: (id: string) => void;
  ariaLabel: string;
}

export function ReportesTabBar({ tabs, activeId, onChange, ariaLabel }: ReportesTabBarProps) {
  return (
    <div className={PESTANAS_LISTA_CLS} role="tablist" aria-label={ariaLabel}>
      {tabs.map((tab) => {
        const active = tab.id === activeId;
        return (
          <button key={tab.id} type="button" role="tab" aria-selected={active} onClick={() => onChange(tab.id)} className={pestanaClass(active)}>
            {tab.label}
          </button>
        );
      })}
    </div>
  );
}
