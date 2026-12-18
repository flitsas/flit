"use client";

import {
  useEffect,
  useLayoutEffect,
  useRef,
  useState,
  type CSSProperties,
  type ReactNode,
  type RefObject,
} from "react";
import { createPortal } from "react-dom";

/**
 * Ventanita anclada a un botón, pintada en un portal a `document.body` con `position: fixed`
 * (mismo patrón que `ActionsMenu`): ninguna tabla con `overflow` la recorta. Abre hacia abajo y, si
 * no cabe, hacia arriba; ajusta en horizontal para no salirse de la pantalla; se reposiciona en
 * scroll/resize; cierra con Escape y con clic fuera. Debajo de los modales (z-[200] < z-[1200]).
 */
export interface PopoverFlotanteProps {
  /** Botón disparador: ancla la posición y no cuenta como «clic fuera». */
  anchorRef: RefObject<HTMLElement | null>;
  /** `devolverFoco` es true con Escape (el foco vuelve al disparador) y false con clic fuera. */
  onClose: (devolverFoco: boolean) => void;
  ariaLabel: string;
  id?: string;
  /** Ancho en px (se acota al viewport). Por defecto 288 (= w-72). */
  ancho?: number;
  className?: string;
  style?: CSSProperties;
  children: ReactNode;
}

const MARGEN = 8;
const HUECO = 4;

type Coords = { top: number; left: number; maxHeight: number; width: number };

function colocar(anchor: HTMLElement, panel: HTMLElement | null, anchoDeseado: number): Coords {
  const rect = anchor.getBoundingClientRect();
  const width = Math.min(anchoDeseado, window.innerWidth - MARGEN * 2);
  const left = Math.max(MARGEN, Math.min(rect.left, window.innerWidth - width - MARGEN));
  const alto = panel ? panel.scrollHeight + 2 : 0;
  const abajo = window.innerHeight - rect.bottom - HUECO - MARGEN;
  const arriba = rect.top - HUECO - MARGEN;
  const abrirArriba = alto > abajo && arriba > abajo;
  const disponible = Math.max(120, Math.floor(abrirArriba ? arriba : abajo));
  const maxHeight = alto > 0 ? Math.min(alto, disponible) : disponible;
  const top = abrirArriba
    ? Math.max(MARGEN, rect.top - HUECO - maxHeight)
    : rect.bottom + HUECO;
  return { top, left, maxHeight, width };
}

export function PopoverFlotante({
  anchorRef,
  onClose,
  ariaLabel,
  id,
  ancho = 288,
  className = "",
  style,
  children,
}: PopoverFlotanteProps) {
  const panelRef = useRef<HTMLDivElement>(null);
  const [coords, setCoords] = useState<Coords | null>(null);
  const onCloseRef = useRef(onClose);
  useEffect(() => {
    onCloseRef.current = onClose;
  });

  useLayoutEffect(() => {
    const aplicar = () => {
      const anchor = anchorRef.current;
      if (!anchor) return;
      const next = colocar(anchor, panelRef.current, ancho);
      setCoords((prev) =>
        prev &&
        prev.top === next.top &&
        prev.left === next.left &&
        prev.maxHeight === next.maxHeight &&
        prev.width === next.width
          ? prev
          : next,
      );
    };
    aplicar();
    window.addEventListener("resize", aplicar);
    window.addEventListener("scroll", aplicar, true);
    return () => {
      window.removeEventListener("resize", aplicar);
      window.removeEventListener("scroll", aplicar, true);
    };
  }, [anchorRef, ancho]);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        e.stopPropagation();
        onCloseRef.current(true);
      }
    };
    const onPointer = (e: MouseEvent) => {
      const t = e.target as Node;
      if (panelRef.current?.contains(t) || anchorRef.current?.contains(t)) return;
      onCloseRef.current(false);
    };
    document.addEventListener("keydown", onKey);
    document.addEventListener("mousedown", onPointer);
    return () => {
      document.removeEventListener("keydown", onKey);
      document.removeEventListener("mousedown", onPointer);
    };
  }, [anchorRef]);

  if (typeof document === "undefined") return null;

  return createPortal(
    <div
      ref={panelRef}
      id={id}
      role="dialog"
      aria-label={ariaLabel}
      data-popover-flotante=""
      className={`fixed z-[200] overflow-y-auto overscroll-contain rounded-xl border bg-card p-3 shadow-[var(--kit-sombra)] ${className}`}
      style={{
        top: coords?.top ?? 0,
        left: coords?.left ?? 0,
        width: coords?.width ?? ancho,
        maxHeight: coords?.maxHeight,
        visibility: coords ? "visible" : "hidden",
        ...style,
      }}
      onClick={(e) => e.stopPropagation()}
    >
      {children}
    </div>,
    document.body,
  );
}
