"use client";

/**
 * Entrada siempre cargada de DR. FLIT (`@flit/dr-flit/assistant`): el botón, abrir/cerrar y el foco. El
 * panel, el chat, la conversación y el manual van en un chunk diferido que se descarga al pasar el puntero,
 * enfocar o tocar el botón, y se monta al abrirlo por primera vez.
 */
import "./dr-flit.css";
import dynamic from "next/dynamic";
import { useCallback, useEffect, useId, useRef, useState } from "react";
import type { DrFlitAssistantProps } from "./contracts";
import { DrFlitFab } from "./DrFlitFab";
import { isManualPort, loadManualOnce, type DrFlitGestionCapability } from "./ports";

const loadPanel = () => import("./DrFlitPanelHost");

/** Precarga el chunk del panel (idempotente: el empaquetador reutiliza la misma promesa). */
export function preloadDrFlitPanel(): void {
  void loadPanel().catch(() => undefined);
}

/** Mientras llega el chunk en el primer clic: el marco del panel, para que no quede un hueco. */
function PanelPlaceholder() {
  return (
    <div
      aria-busy="true"
      className="dr-flit dr-flit-panel-enter fixed inset-y-0 right-0 z-50 h-dvh w-full max-w-md"
      style={{
        background: "var(--dr-flit-panel-bg)",
        borderTopLeftRadius: "var(--dr-flit-radius-widget)",
        borderBottomLeftRadius: "var(--dr-flit-radius-widget)",
        boxShadow: "var(--dr-flit-shadow-panel)",
      }}
    >
      <div className="h-[68px]" style={{ background: "var(--dr-flit-gradient-header)" }} />
    </div>
  );
}

const DrFlitPanelHost = dynamic(() => loadPanel().then((m) => m.DrFlitPanelHost), {
  ssr: false,
  loading: PanelPlaceholder,
});

/** Extras opcionales sobre `DrFlitAssistantProps` (contrato): no cambian el montaje mínimo. */
export interface DrFlitAssistantExtras {
  capabilities?: DrFlitGestionCapability[];
  /** Ejemplo del compositor cuando se puede preguntar libremente. */
  composerExample?: string;
  /** Módulo afectado del caso de soporte según `routeScope`. */
  resolveAffectedModule?: (routeScope: string | undefined) => string | null;
}

export function DrFlitAssistant(props: DrFlitAssistantProps & DrFlitAssistantExtras) {
  const [open, setOpen] = useState(false);
  // El panel se monta la primera vez que se abre y queda montado (conserva estado y efectos).
  const [mounted, setMounted] = useState(false);
  const fabRef = useRef<HTMLButtonElement>(null);
  const panelId = useId();
  const prevRouteScope = useRef(props.routeScope);

  // Intención de abrir: se adelanta el chunk del panel y el manual (si la app lo da en diferido).
  const manualPort = props.manual;
  const onIntent = useCallback(() => {
    preloadDrFlitPanel();
    if (isManualPort(manualPort)) void loadManualOnce(manualPort).catch(() => undefined);
  }, [manualPort]);

  const openPanel = useCallback(() => {
    setMounted(true);
    setOpen(true);
  }, []);

  const closePanel = useCallback(() => {
    setOpen(false);
    queueMicrotask(() => fabRef.current?.focus());
  }, []);

  /** Al cambiar de módulo/ruta: ocultar el panel, conservar la conversación. */
  useEffect(() => {
    if (props.routeScope == null || prevRouteScope.current === props.routeScope) return;
    prevRouteScope.current = props.routeScope;
    setOpen(false);
  }, [props.routeScope]);

  return (
    <>
      <div className={open ? "invisible pointer-events-none" : undefined} aria-hidden={open}>
        <DrFlitFab
          open={open}
          onClick={openPanel}
          onIntent={onIntent}
          buttonRef={fabRef}
          controlsId={panelId}
        />
      </div>
      {mounted && <DrFlitPanelHost {...props} open={open} panelId={panelId} onClose={closePanel} />}
    </>
  );
}
