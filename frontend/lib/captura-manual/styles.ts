/**
 * Botón azul de la página pública de captura manual: texto blanco, semibold/bold y >=16px.
 * Decisión del PO por fidelidad a Kyverum. El contraste del blanco sobre #557EFF es ~3,7:1:
 * excepción conocida a la línea base de diseño, SOLO para esta página (no tocar la app interna).
 */
export const BRAND_BTN = "bg-flit-brand text-white text-base font-bold kyv-btn";

/** Botón secundario («ghost») de la página pública; el aspecto lo da `.kyv-ghost` (app/verificacion/verificacion.css). */
export const GHOST_BTN = "kyv-ghost border-2 border-flit-brand text-base font-semibold text-flit-brand";
