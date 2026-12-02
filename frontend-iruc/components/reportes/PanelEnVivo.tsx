"use client";

import { useCallback } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { formatearNumero } from "@/lib/formato";
import { textoHace } from "@/lib/reportes/frescura";
import type { ReportesRepositorio } from "@/lib/reportes/repositorio";
import type { AlcanceReporte } from "@/lib/reportes/tipos";
import { useEnVivo } from "@/lib/reportes/useEnVivo";
import { BarList } from "./BarList";

/** Actividad de la última hora que se refresca sola, con el «hace N segundos» de la última lectura. Se pausa con la pestaña oculta. */
export function PanelEnVivo({ repo, alcance, intervaloMs }: { repo: ReportesRepositorio; alcance: AlcanceReporte; intervaloMs?: number }) {
  const cargar = useCallback(() => repo.enVivo(alcance), [repo, alcance]);
  const vivo = useEnVivo(cargar, alcance, intervaloMs);
  const status: UiStatus = vivo.estado === "cargando" ? "loading" : vivo.estado === "error" ? "error" : "ready";

  return (
    <div className="flex flex-col gap-4">
      <UiStateBoundary status={status} errorMessage="No se pudo leer la actividad en vivo." onRetry={vivo.reintentar}>
        {vivo.datos ? (
          <>
            <p className="text-xs text-[color:var(--di-text-tertiary)]" data-testid="frescura">
              Actualizado {textoHace(vivo.segundos)}
            </p>
            {vivo.pausado ? <InlineAlert tone="info">La actualización está en pausa mientras la pestaña está oculta.</InlineAlert> : null}
            <div className={METRICAS_GRID_CLS}>
              <TarjetaMetrica etiqueta="Consultas en la última hora" cifra={formatearNumero(vivo.datos.consultasUltimaHora)} icono="rapido" />
              <TarjetaMetrica etiqueta="Fallos en la última hora" cifra={formatearNumero(vivo.datos.fallosUltimaHora)} icono="pendientes" pendiente={vivo.datos.fallosUltimaHora > 0} />
            </div>
            <section aria-labelledby="titulo-vivo-servicios" className="flex flex-col gap-2">
              <h2 id="titulo-vivo-servicios" className="text-base font-semibold text-[color:var(--di-text-primary)]">
                Consultas por servicio
              </h2>
              <BarList items={vivo.datos.porServicio.map((s) => ({ key: s.id, label: s.nombre, value: s.consultas }))} testId="barras-vivo" emptyMessage="Sin consultas en la última hora." />
            </section>
            <div>
              <Button variant="secondary" onClick={vivo.reintentar}>
                Actualizar ahora
              </Button>
            </div>
          </>
        ) : null}
      </UiStateBoundary>
    </div>
  );
}
