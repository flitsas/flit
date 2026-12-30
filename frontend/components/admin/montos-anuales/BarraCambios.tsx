"use client";

import { useId, useState } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { SIN_MOVER_FOCO } from "./foco";
import { plural } from "./textos";

export interface AvisoBarra {
  tono: "error" | "info";
  texto: string;
  nota?: string;
  /** Hay valores por corregir: ofrece ir al siguiente. */
  irSiguiente?: boolean;
}

export interface RecuentoCambios {
  total: number;
  retirados: number;
  /** Cambios que no están en la página o que oculta un filtro. */
  fueraDeVista: number;
}

function describirRecuento({ total, retirados, fueraDeVista }: RecuentoCambios): string {
  if (total === 0) return "No hay cambios por guardar.";
  return [
    `${total} ${plural(total, "cambio", "cambios")} sin guardar.`,
    retirados > 0 && `${retirados} ${plural(retirados, "se retira", "se retiran")}.`,
    fueraDeVista > 0 && `${fueraDeVista} ${plural(fueraDeVista, "está", "están")} en otra página o fuera del filtro.`,
  ]
    .filter(Boolean)
    .join(" ");
}

const mismoAviso = (a: AvisoBarra | null, b: AvisoBarra | null) =>
  a?.texto === b?.texto && a?.nota === b?.nota && a?.tono === b?.tono && a?.irSiguiente === b?.irSiguiente;

/**
 * Recuento de cambios, avisos generales y guardado; fija arriba al desplazar (spec #15299 §3.4). `Guardar` y `Recargar`
 * son el mismo botón: así conserva el foco al pasar de uno a otro.
 */
export function BarraCambios({
  recuento,
  escribiendo,
  guardando,
  recargando,
  debeRecargar,
  aviso,
  idPrincipal,
  onGuardar,
  onRecargar,
  onDescartar,
  onIrSiguiente,
}: {
  recuento: RecuentoCambios;
  /** Mientras se escribe, los textos esperan: no se anuncian en cada tecla. */
  escribiendo: boolean;
  guardando: boolean;
  recargando: boolean;
  debeRecargar: boolean;
  aviso: AvisoBarra | null;
  idPrincipal: string;
  onGuardar: () => void;
  onRecargar: () => void;
  onDescartar: () => void;
  onIrSiguiente: () => void;
}) {
  const idEstado = useId();
  const estado = guardando ? "Guardando…" : describirRecuento(recuento);
  const [visto, setVisto] = useState({ estado, aviso });
  if (!escribiendo && (visto.estado !== estado || !mismoAviso(visto.aviso, aviso))) setVisto({ estado, aviso });

  const inactivo = !debeRecargar && recuento.total === 0 && !guardando;

  return (
    <div
      role="group"
      aria-label="Cambios sin guardar"
      className="sticky top-0 z-20 flex max-h-[50dvh] flex-col gap-3 rounded-[14px] border border-border bg-card px-4 py-3 shadow-[var(--shadow-card)]"
    >
      {visto.aviso && (
        // Solo se desplaza el aviso: los botones quedan siempre a la vista.
        <div className="min-h-0 overflow-y-auto">
          <InlineAlert tone={visto.aviso.tono}>
            <p>{[visto.aviso.texto, visto.aviso.nota].filter(Boolean).join(" ")}</p>
            {visto.aviso.irSiguiente && (
              <Button variant="ghost" size="sm" className="mt-1 -ml-3" onMouseDown={SIN_MOVER_FOCO} onClick={onIrSiguiente}>
                Ir al siguiente
              </Button>
            )}
          </InlineAlert>
        </div>
      )}
      <div className="flex shrink-0 flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
        <p id={idEstado} role="status" className="text-sm font-medium text-[color:var(--di-text-primary)]">
          {visto.estado}
        </p>
        <div className="flex flex-wrap justify-end gap-2">
          {recuento.total > 0 && (
            <Button
              variant="secondary"
              size="sm"
              disabled={guardando || recargando}
              onMouseDown={SIN_MOVER_FOCO}
              onClick={(e) => {
                e.currentTarget.focus();
                onDescartar();
              }}
            >
              Descartar cambios
            </Button>
          )}
          <Button
            id={idPrincipal}
            size="sm"
            cargando={guardando || recargando}
            aria-disabled={inactivo || undefined}
            aria-describedby={idEstado}
            className="aria-disabled:cursor-not-allowed aria-disabled:bg-[color:var(--kit-gris)] aria-disabled:hover:brightness-100"
            onMouseDown={SIN_MOVER_FOCO}
            onClick={(e) => {
              e.currentTarget.focus();
              if (debeRecargar) onRecargar();
              else if (!inactivo) onGuardar();
            }}
          >
            {debeRecargar ? "Recargar" : "Guardar"}
          </Button>
        </div>
      </div>
    </div>
  );
}
