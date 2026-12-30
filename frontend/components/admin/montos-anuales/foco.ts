import type { MouseEvent } from "react";

/**
 * Para `onMouseDown`. Si el clic sacara el foco del campo, el error o el recuento que aparecen al salir podrían mover el
 * botón antes de soltar, y el clic se perdería. El botón toma el foco en su `onClick`.
 */
export const SIN_MOVER_FOCO = (e: MouseEvent) => e.preventDefault();

export const FOCO_VISIBLE_CLS =
  "focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--di-action)]";
