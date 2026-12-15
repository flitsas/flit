"use client";

import { Icono } from "@flit/ui/Icono";
import { etiquetaKit } from "@flit/ui/StatusBadge";
import type { ClaveEtiqueta, EtiquetaFiltro, OrigenBandeja } from "@/lib/filtros";

const TEXTO_ORIGEN: Record<OrigenBandeja, string> = { reportes: "Viene filtrada desde Reportes", inicio: "Viene filtrada desde el Inicio" };

/**
 * HU #13868: la tira de lo que está filtrando la bandeja ahora (lo aplicado, no lo que se está armando en el menú), como
 * la de Trámites. «Activos» lleva borde punteado porque viene de fábrica, pero se quita con la × igual que las demás.
 */
export function EtiquetasFiltros({
  etiquetas,
  onQuitar,
  onLimpiarTodo,
  origen = null,
}: {
  etiquetas: EtiquetaFiltro[];
  onQuitar: (clave: ClaveEtiqueta) => void;
  onLimpiarTodo?: () => void;
  /** Epic #14971: la bandeja abrió desde una cifra; se dice mientras los filtros sean los de esa cifra. No se quita: se va sola. */
  origen?: OrigenBandeja | null;
}) {
  if (etiquetas.length === 0 && !onLimpiarTodo && !origen) return null;
  return (
    <div className="flex flex-wrap items-center gap-2" aria-label="Filtros aplicados" role="group">
      {origen && (
        <span {...etiquetaKit("info", { icono: true })} title="Muestra los mismos comparendos que la cifra en la que hiciste clic">
          <Icono nombre="reportes" className="h-3.5 w-3.5" />
          {TEXTO_ORIGEN[origen]}
        </span>
      )}
      {etiquetas.map((e) => (
        <span
          key={e.clave}
          {...etiquetaKit(e.porDefecto ? "neutral" : { c: "var(--color-flit-brand)", ct: "var(--flit-brand-ink)" })}
          title={e.porDefecto ? "Filtro por defecto de la bandeja" : undefined}
        >
          {e.texto}
          <button
            type="button"
            onClick={() => onQuitar(e.clave)}
            aria-label={`Quitar filtro ${e.texto}`}
            className="rounded-full transition hover:opacity-70 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2"
          >
            <Icono nombre="cerrar" className="h-3 w-3" />
          </button>
        </span>
      ))}
      {onLimpiarTodo && (
        <button
          type="button"
          onClick={onLimpiarTodo}
          className="rounded-full px-2 py-1 text-xs font-semibold text-muted-foreground underline-offset-2 transition hover:underline focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
        >
          Limpiar todo
        </button>
      )}
    </div>
  );
}
