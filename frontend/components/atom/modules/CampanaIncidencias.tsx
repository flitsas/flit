"use client";

import { useEffect, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { tramitesClient } from "@/lib/api/tramites-client";

/**
 * Bug #15224 — la campana de Identidad: cambia de color y muestra cuántas incidencias hay por atender. Los enlaces
 * vencidos no cuentan: se acumulan y la dejarían encendida siempre.
 */
export function CampanaIncidencias({
  tenantId,
  atascadas,
  cargando,
  actualizado,
  onClick,
}: {
  tenantId?: string;
  atascadas: number;
  cargando: boolean;
  /** Cambia cada vez que la pantalla se refresca: vuelve a contar. */
  actualizado?: unknown;
  onClick: () => void;
}) {
  const [porAtender, setPorAtender] = useState(0);

  useEffect(() => {
    let cancelado = false;
    void (async () => {
      try {
        const total = await tramitesClient.contarValidacionesPorAtender(tenantId);
        if (!cancelado) setPorAtender(total);
      } catch {
        // Sin conteo se conserva el anterior; la ventana muestra el error y permite reintentar.
      }
    })();
    return () => {
      cancelado = true;
    };
  }, [tenantId, actualizado]);

  const total = atascadas + porAtender;
  const alerta = total > 0;

  return (
    <button
      type="button"
      onClick={onClick}
      aria-label="Ver alertas de validación"
      aria-describedby={alerta ? "campana-incidencias-detalle" : undefined}
      aria-busy={cargando}
      title={alerta ? `${total} por atender` : "Sin incidencias por atender"}
      className={`relative grid h-7 w-7 place-items-center rounded-lg border transition focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-flit-brand ${
        alerta
          ? "border-[color:var(--badge-danger-border)] bg-[color:var(--badge-danger-bg)] text-[color:var(--badge-danger-fg)]"
          : "border-border bg-card hover:bg-secondary"
      }`}
    >
      <Icono nombre="campana" className={`h-3.5 w-3.5 ${alerta ? "motion-safe:animate-pulse" : ""}`} />
      {alerta ? (
        <>
          <span aria-hidden="true" className="absolute -right-2 -top-2 grid h-5 min-w-5 place-items-center rounded-full bg-flit-alert px-1 text-[12px] font-bold leading-none text-white">
            {total > 99 ? "99+" : total}
          </span>
          <span id="campana-incidencias-detalle" className="sr-only">
            {total} por atender
          </span>
        </>
      ) : null}
    </button>
  );
}
