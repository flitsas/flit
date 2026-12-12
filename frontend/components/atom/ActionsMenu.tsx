"use client";

import { useEffect, useId, useLayoutEffect, useRef, useState, type KeyboardEvent } from "react";
import { createPortal } from "react-dom";
import { Icono } from "@flit/ui/Icono";
import type { ComponentType } from "react";

// Menú de acciones accesible "⋯ Acciones" (HU #10194 — consolidación de config OT en
// tabla). Genérico para columnas de acciones de cualquier tabla admin: botón disparador
// (aria-haspopup="menu", aria-expanded, aria-controls) + panel `role="menu"` con
// `role="menuitem"` navegable por teclado (flechas, Home/End, Escape, cierre al perder
// foco/clic fuera). Cada ítem puede deshabilitarse con un motivo (tooltip + aria-disabled).
//
// El panel se portaliza a `document.body` con posición fixed: así no lo tapa la fila
// siguiente (stacking) ni lo recorta un `overflow-x-auto` del contenedor de la tabla.
export interface ActionsMenuItem {
  key: string;
  label: string;
  icon?: ComponentType<{ className?: string; "aria-hidden"?: boolean | "true" | "false" }>;
  onSelect: () => void;
  disabled?: boolean;
  /** Motivo del deshabilitado; se usa como tooltip cuando `disabled` es true. */
  disabledReason?: string;
  /** Nombre accesible completo si el texto visible es corto (p. ej. «Editar» → «Editar mandatario Ana»). */
  ariaLabel?: string;
  /** `danger` pinta el ítem de naranja de marca (acciones destructivas: desactivar, eliminar). */
  tone?: "default" | "danger";
  /**
   * Destaca el ítem (punto ámbar) cuando el disparador tiene `attention` por esta acción
   * (p. ej. "Procesar" pendiente tras asignar placa).
   */
  attention?: boolean;
  /** `data-testid` del ítem (pruebas unitarias y E2E). */
  testId?: string;
}

export interface ActionsMenuProps {
  items: ActionsMenuItem[];
  /** Nombre accesible del botón disparador (p. ej. "Acciones para Secretaría de Movilidad Bogotá"). */
  ariaLabel: string;
  /** Texto visible del botón. Por defecto "Acciones". */
  triggerLabel?: string;
  className?: string;
  /**
   * Muestra un punto de alerta en el disparador (p. ej. hay una acción pendiente).
   * No cambia el menú; solo llama la atención visualmente.
   */
  attention?: boolean;
  /** Tooltip / título extra cuando `attention` es true. */
  attentionHint?: string;
  /**
   * `relleno`: el disparador va relleno de azul de acción (el único botón relleno de una barra de herramientas,
   * p. ej. «Acciones» del listado de trámites). Por defecto, la píldora con borde de las filas de tabla.
   */
  variante?: "default" | "relleno";
}

type MenuCoords = { top: number; left: number; minWidth: number; maxHeight: number };

const MARGEN_MENU = 8;
const HUECO_MENU = 4;

/** Cabe entero en la ventana: hacia abajo si hay sitio; si no, hacia arriba. Si no cabe en ningún lado, se recorta con scroll. */
function colocarMenu(btn: HTMLElement, menu: HTMLElement | null): MenuCoords {
  const rect = btn.getBoundingClientRect();
  const menuWidth = Math.max(240, rect.width);
  const left = Math.min(
    Math.max(MARGEN_MENU, rect.right - menuWidth),
    window.innerWidth - menuWidth - MARGEN_MENU,
  );
  // El borde del panel no entra en scrollHeight: sin ese margen la lista que sí cabe muestra una barra de scroll.
  const alto = menu ? menu.scrollHeight + 4 : 0;
  const abajo = window.innerHeight - rect.bottom - HUECO_MENU - MARGEN_MENU;
  const arriba = rect.top - HUECO_MENU - MARGEN_MENU;
  const abrirArriba = alto > abajo && arriba > abajo;
  const disponible = Math.max(120, Math.floor(abrirArriba ? arriba : abajo));
  const maxHeight = alto > 0 ? Math.min(alto, disponible) : disponible;
  const top = abrirArriba
    ? Math.max(MARGEN_MENU, rect.top - HUECO_MENU - maxHeight)
    : rect.bottom + HUECO_MENU;
  return { top, left, minWidth: menuWidth, maxHeight };
}

export function ActionsMenu({
  items,
  ariaLabel,
  triggerLabel = "Acciones",
  className = "",
  attention = false,
  attentionHint,
  variante = "default",
}: ActionsMenuProps) {
  const [open, setOpen] = useState(false);
  const [coords, setCoords] = useState<MenuCoords | null>(null);
  const buttonRef = useRef<HTMLButtonElement>(null);
  const menuRef = useRef<HTMLDivElement>(null);
  const itemRefs = useRef<(HTMLButtonElement | null)[]>([]);
  const menuId = useId();

  useLayoutEffect(() => {
    if (!open) {
      // Coordenadas solo importan con el menú abierto; al cerrar se limpian fuera del effect
      // (ver setOpen(false) handlers) para no disparar set-state-in-effect.
      return;
    }
    const aplicar = () => {
      const btn = buttonRef.current;
      if (!btn) return;
      const next = colocarMenu(btn, menuRef.current);
      setCoords((prev) =>
        prev &&
        prev.top === next.top &&
        prev.left === next.left &&
        prev.minWidth === next.minWidth &&
        prev.maxHeight === next.maxHeight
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
  }, [open, items.length]);

  useEffect(() => {
    if (!open) {
      return;
    }
    const firstEnabled = items.findIndex((item) => !item.disabled);
    itemRefs.current[firstEnabled]?.focus();

    const onDocMouseDown = (e: MouseEvent) => {
      const target = e.target as Node;
      if (menuRef.current?.contains(target) || buttonRef.current?.contains(target)) {
        return;
      }
      setOpen(false);
      setCoords(null);
    };
    document.addEventListener("mousedown", onDocMouseDown);
    return () => document.removeEventListener("mousedown", onDocMouseDown);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open]);

  const close = (refocusTrigger = true) => {
    setOpen(false);
    setCoords(null);
    if (refocusTrigger) {
      buttonRef.current?.focus();
    }
  };

  const onMenuKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    const enabledIndexes = items
      .map((item, i) => (!item.disabled ? i : -1))
      .filter((i) => i >= 0);
    if (enabledIndexes.length === 0) {
      return;
    }
    const currentIndex = itemRefs.current.findIndex((el) => el === document.activeElement);
    const moveTo = (idx: number) => itemRefs.current[idx]?.focus();

    switch (e.key) {
      case "ArrowDown": {
        e.preventDefault();
        const pos = enabledIndexes.indexOf(currentIndex);
        moveTo(enabledIndexes[(pos + 1) % enabledIndexes.length]);
        break;
      }
      case "ArrowUp": {
        e.preventDefault();
        const pos = enabledIndexes.indexOf(currentIndex);
        moveTo(enabledIndexes[(pos - 1 + enabledIndexes.length) % enabledIndexes.length]);
        break;
      }
      case "Home":
        e.preventDefault();
        moveTo(enabledIndexes[0]);
        break;
      case "End":
        e.preventDefault();
        moveTo(enabledIndexes[enabledIndexes.length - 1]);
        break;
      case "Escape":
        e.preventDefault();
        close();
        break;
      case "Tab":
        close(false);
        break;
      default:
        break;
    }
  };

  const menu =
    open &&
    typeof document !== "undefined" &&
    createPortal(
      <div
        ref={menuRef}
        id={menuId}
        role="menu"
        aria-label={ariaLabel}
        onKeyDown={onMenuKeyDown}
        style={
          coords
            ? { top: coords.top, left: coords.left, minWidth: coords.minWidth, maxHeight: coords.maxHeight }
            : { top: 0, left: 0, visibility: "hidden" }
        }
        className="fixed z-[200] overflow-y-auto overscroll-contain rounded-[9px] border bg-card px-4 py-1 shadow-[var(--kit-sombra)] dark:bg-card"
      >
        {items.map((item, i) => {
          const Icon = item.icon;
          return (
            <button
              key={item.key}
              ref={(el) => {
                itemRefs.current[i] = el;
              }}
              type="button"
              role="menuitem"
              data-testid={item.testId}
              disabled={item.disabled}
              aria-disabled={item.disabled || undefined}
              aria-label={item.ariaLabel}
              title={item.disabled ? (item.disabledReason ?? item.ariaLabel ?? item.label) : (item.ariaLabel ?? item.label)}
              onClick={() => {
                if (item.disabled) {
                  return;
                }
                close();
                item.onSelect();
              }}
              // `.menu-acciones` del kit: ítems de 40 px separados por una línea; al pasar el puntero, el texto en azul.
              className={`flex min-h-10 w-full items-center gap-2 border-t border-[color:var(--di-border)] px-0 py-2 text-left text-sm font-medium transition first:border-t-0 hover:text-[color:var(--kit-azul-texto)] disabled:cursor-not-allowed disabled:opacity-40 ${
                item.attention
                  ? "bg-[var(--badge-warning-bg)] text-[var(--badge-warning-fg)] hover:brightness-95 dark:bg-[var(--badge-warning-bg)] dark:text-[var(--badge-warning-fg)]"
                  : item.tone === "danger"
                    ? "text-[var(--badge-warning-fg)]"
                    : ""
              }`}
            >
              {Icon && <Icon className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />}
              <span className="flex-1">{item.label}</span>
              {item.attention ? (
                <span
                  className="inline-flex h-2 w-2 shrink-0 rounded-full bg-flit-alert"
                  aria-hidden="true"
                  title="Acción pendiente"
                />
              ) : null}
            </button>
          );
        })}
      </div>,
      document.body,
    );

  return (
    // El contenedor no lleva fondo propio (aunque el llamador pase uno): en una fila con fondo al pasar el puntero, un
    // fondo aquí dibujaba un recuadro detrás de la píldora.
    <div className={`relative inline-block text-left ${className.replace(/(^|\s)(dark:)?bg-[^\s]+/g, "")}`}>
      <button
        ref={buttonRef}
        type="button"
        aria-haspopup="menu"
        aria-expanded={open}
        aria-controls={open ? menuId : undefined}
        aria-label={attention && attentionHint ? `${ariaLabel}. ${attentionHint}` : ariaLabel}
        title={attention && attentionHint ? attentionHint : ariaLabel}
        onClick={() => {
          setOpen((o) => {
            if (o) setCoords(null);
            return !o;
          });
        }}
        // Forma del diseño: rótulo a la izquierda y chevron a la derecha, sobre un botón con
        // borde neutro y texto de marca. El kebab de tres puntos que había antes se lee como "más
        // opciones" —algo accesorio— cuando aquí vive la acción principal de la fila: aprobar,
        // rechazar, asignar placa. El chevron dice lo que de verdad pasa: se despliega una lista.
        // UI Kit 2026 (`.acciones-btn`): píldora de 32 px con borde de línea, texto de acción y chevron de 16 px.
        className={`relative flex min-h-8 w-full items-center justify-between gap-1 rounded-full border py-0 pl-4 pr-2 text-sm font-semibold transition ${
          variante === "relleno"
            ? "h-9 border-transparent bg-[color:var(--kit-azul-relleno)] text-white hover:brightness-90 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--kit-azul-relleno)] focus-visible:ring-offset-2 max-lg:min-h-11! max-lg:min-w-11!"
            : `hover:bg-[var(--kit-hover)] ${
                attention
                  ? "border-[var(--badge-warning-border)] bg-[var(--badge-warning-bg)] text-[var(--badge-warning-fg)] hover:brightness-95 dark:bg-[var(--badge-warning-bg)] dark:text-[var(--badge-warning-fg)] dark:hover:brightness-110"
                  : "border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] text-[color:var(--di-action)]"
              }`
        }`}
      >
        {triggerLabel}
        <Icono nombre="abajo" className={`h-4 w-4 shrink-0 transition ${open ? "rotate-180" : ""}`} />
        {attention ? (
          <span className="pointer-events-none absolute -right-0.5 -top-0.5 flex h-2.5 w-2.5" aria-hidden="true">
            <span className="absolute inline-flex h-full w-full animate-ping rounded-full bg-flit-alert opacity-60" />
            <span className="relative inline-flex h-2.5 w-2.5 rounded-full bg-flit-alert ring-2 ring-white dark:ring-card" />
          </span>
        ) : null}
      </button>
      {menu}
    </div>
  );
}
