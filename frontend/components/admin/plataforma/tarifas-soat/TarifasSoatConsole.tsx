"use client";

import { useCallback, useState } from "react";
import type { EstadoEdicion } from "@/components/admin/montos-anuales/EditorMontos";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { SectionTabs, type SectionTab } from "@/components/atom/SectionTabs";
import { TarifasTab } from "./TarifasTab";
import { TramosTab } from "./TramosTab";

type TabId = "tarifas" | "tramos";

/**
 * Tarifas SOAT y sus tramos (HU #15300). Cada pestaña se monta en la primera visita y después se oculta: conserva
 * borradores, filtros y página. Lo que se guarda en una vuelve a leer la otra.
 */
export function TarifasSoatConsole({
  edicion,
  onEdicion,
}: {
  /** Cambios sin guardar de Tarifas; los lleva la página para preguntar antes de salir. */
  edicion: EstadoEdicion;
  onEdicion: (edicion: EstadoEdicion) => void;
}) {
  const [active, setActive] = useState<TabId>("tarifas");
  const [tramosVisitada, setTramosVisitada] = useState(false);
  const [versionTarifas, setVersionTarifas] = useState(0);
  const [versionTramos, setVersionTramos] = useState(0);
  const [pideNuevo, setPideNuevo] = useState(0);

  const alCambiar = useCallback((id: TabId) => {
    setActive(id);
    if (id === "tramos") setTramosVisitada(true);
  }, []);

  /** Valores escritos en un tramo que se perderían al inactivarlo; retirar un valor sigue siendo posible. */
  const sinGuardarDe = (tramoId: string) => edicion.cambios.filter((c) => !c.retira && c.clave.endsWith(`_${tramoId}`)).length;

  const pendientes = edicion.cambios.length;
  const tabs: SectionTab<TabId>[] = [
    {
      id: "tarifas",
      label: "Tarifas",
      count: pendientes > 0 ? pendientes : undefined,
      countLabel: "sin guardar",
      content: (
        <TarifasTab
          edicion={edicion}
          onEdicion={onEdicion}
          visible={active === "tarifas"}
          version={versionTarifas}
          onGuardadas={() => setVersionTramos((n) => n + 1)}
          onIrATramos={() => {
            alCambiar("tramos");
            setPideNuevo((n) => n + 1);
          }}
        />
      ),
    },
    {
      id: "tramos",
      label: "Tramos",
      content: tramosVisitada && (
        <TramosTab
          version={versionTramos}
          bloqueado={edicion.ocupado}
          sinGuardarDe={sinGuardarDe}
          pideNuevo={pideNuevo}
          onCambio={() => setVersionTarifas((n) => n + 1)}
        />
      ),
    },
  ];

  return (
    <div className="flex flex-col gap-6">
      <InlineAlert tone="info" vivo={false}>
        Estos valores se usan al cotizar cuando el SOAT está vencido. No son las tarifas de Persona Natural.
      </InlineAlert>
      <SectionTabs tabs={tabs} active={active} onChange={alCambiar} ariaLabel="Secciones de tarifas SOAT" />
    </div>
  );
}
