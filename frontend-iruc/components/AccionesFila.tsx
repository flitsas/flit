"use client";

import { ActionsMenu, type ActionsMenuItem } from "@flit/ui/ActionsMenu";

/**
 * Acciones de una fila en UN botón «Acciones» con menú desplegable, como en Trámites. Las acciones destructivas
 * (tono `danger`) van al final del menú.
 */
export function AccionesFila({ items, ariaLabel }: { items: ActionsMenuItem[]; ariaLabel: string }) {
  const ordenadas = [...items.filter((i) => i.tone !== "danger"), ...items.filter((i) => i.tone === "danger")];
  return (
    <div className="flex justify-end">
      <ActionsMenu ariaLabel={ariaLabel} className="w-28" estilo="acciones" items={ordenadas} />
    </div>
  );
}
