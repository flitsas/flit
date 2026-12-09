"use client";

import { useEffect, useRef, useState, type RefObject } from "react";
import { Icono } from "@flit/ui/Icono";
import { useBloqueoScroll } from "@flit/ui/useBloqueoScroll";
import { formatoInsignia, type DockEntry, type DockGroup } from "../nav";
import { DockEntryLink, Insignia } from "./Dock";
import { DockGlyph } from "./DockGlyph";
import { useDockHomeMark } from "./DockHomeMark";

// Navegación de la suite en móvil y tableta (<lg), donde el dock horizontal no cabe (HU #10844, GUIA-DOCK §9): un
// lanzador redondo que abre una hoja con los mismos grupos del dock. Portado del Shell de Trámites de develop.

type Props = {
  groups: DockGroup[];
  homeIconSrc: string;
  /** Contenedor con scroll (layout `app`): el lanzador queda dentro de él; sin él, fijo en la ventana. */
  scrollRef?: RefObject<HTMLElement | null>;
};

/** Las entradas con hijos se aplanan: en la hoja no hay paneles desplegables. */
function flatten(entries: DockEntry[]): DockEntry[] {
  return entries.flatMap((it) => (it.children?.length ? it.children : [it]));
}

export function DockMobile({ groups, homeIconSrc, scrollRef }: Props) {
  const [open, setOpen] = useState(false);
  // Se oculta mientras la página baja (no tapa el contenido al leer) y vuelve al detenerse o al subir.
  const [oculto, setOculto] = useState(false);
  const launcherRef = useRef<HTMLButtonElement>(null);
  const position = scrollRef ? "absolute" : "fixed";
  const home = useDockHomeMark(homeIconSrc);
  // Insignia del lanzador (spec-ui §1.4): la suma de todos los grupos; la hoja repite la de cada entrada.
  const pendientes = groups.reduce((total, g) => total + (g.badge ?? 0), 0);
  const insignia = formatoInsignia(pendientes);

  const close = () => {
    setOpen(false);
    launcherRef.current?.focus();
  };

  // Escape cierra y devuelve el foco al lanzador (GUIA-DOCK §9).
  useEffect(() => {
    if (!open) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== "Escape") return;
      setOpen(false);
      launcherRef.current?.focus();
    };
    document.addEventListener("keydown", onKey);
    return () => document.removeEventListener("keydown", onKey);
  }, [open]);

  useEffect(() => {
    if (open) return;
    const el: HTMLElement | Window = scrollRef?.current ?? window;
    const leer = () => (el instanceof Window ? el.scrollY : (el as HTMLElement).scrollTop);
    let previo = leer();
    let pausa: ReturnType<typeof setTimeout> | undefined;
    const onScroll = () => {
      const y = leer();
      if (y > previo + 4 && y > 80) setOculto(true);
      else if (y < previo - 4) setOculto(false);
      previo = y;
      clearTimeout(pausa);
      pausa = setTimeout(() => setOculto(false), 900);
    };
    el.addEventListener("scroll", onScroll, { passive: true });
    return () => {
      el.removeEventListener("scroll", onScroll);
      clearTimeout(pausa);
    };
  }, [scrollRef, open]);

  // iOS: la página de atrás no se mueve al arrastrar dentro de la hoja.
  useBloqueoScroll(open);

  if (groups.length === 0) return null;

  return (
    <div className="lg:hidden">
      <button
        ref={launcherRef}
        type="button"
        onClick={() => setOpen(true)}
        onFocus={() => setOculto(false)}
        className={`dock-fab dock-fab--lanzador pointer-events-auto ${position} bottom-[calc(1.25rem+env(safe-area-inset-bottom))] left-1/2 z-40 -translate-x-1/2 transition-[opacity,transform] duration-200 ${oculto ? "pointer-events-none translate-y-3 opacity-0" : ""} ${home.shape === "pill" ? "dock-fab--pastilla" : ""}`}
        aria-label={insignia ? `Abrir menú de navegación, ${pendientes} pendientes` : "Abrir menú de navegación"}
        aria-expanded={open}
        aria-controls="dock-mobile-sheet"
      >
        {home.content}
        {insignia && <Insignia texto={insignia} flotante />}
      </button>

      {open && (
        <div
          className={`${position} inset-0 z-50 flex items-end justify-center p-2 pb-[calc(0.5rem+env(safe-area-inset-bottom))]`}
          style={{
            background: "var(--overlay, rgba(22, 39, 68, 0.45))",
            backdropFilter: "blur(4px)",
            WebkitBackdropFilter: "blur(4px)",
          }}
          onPointerDown={(e) => {
            if (e.target === e.currentTarget) close();
          }}
          role="dialog"
          aria-modal="true"
          aria-label="Navegación"
        >
          {/* Mismo lenguaje que el submenú del dock (HU #14479): franja tinta arriba, ilustración en el título de cada grupo y entradas con viñeta. */}
          <div id="dock-mobile-sheet" className="dock-menu dock-menu--hoja dock-sheet">
            <div className="dock-menu__cabeza">
              <span className="dock-menu__cabeza-texto">
                <strong>Navegación</strong>
              </span>
              <button type="button" onClick={close} className="dock-menu__cerrar" aria-label="Cerrar menú">
                <Icono nombre="cerrar" className="h-4 w-4" />
              </button>
            </div>
            <div className="dock-menu__lista">
              {groups.map((g) => {
                const titleId = `dock-mobile-${g.id}`;
                return (
                  <div key={g.id} role="group" aria-labelledby={titleId} className="dock-menu__seccion">
                    <p id={titleId} className="dock-menu__seccion-titulo">
                      <DockGlyph icon={g.icon} ilustracion={g.ilustracion} className="dock-menu__seccion-glifo" />
                      {g.label}
                    </p>
                    <ul className="dock-menu__entradas">
                      {flatten(g.items).map((it) => (
                        <li key={it.key}>
                          <DockEntryLink item={it} onNavigate={() => setOpen(false)} />
                        </li>
                      ))}
                    </ul>
                  </div>
                );
              })}
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
