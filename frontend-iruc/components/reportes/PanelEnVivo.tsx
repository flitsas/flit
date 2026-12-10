"use client";

import { useCallback } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { formatearNumero } from "@/lib/formato";
import { porcentaje } from "@/lib/reportes/calculos";
import { textoHace } from "@/lib/reportes/frescura";
import type { ReportesRepositorio } from "@/lib/reportes/repositorio";
import type { AlcanceReporte } from "@/lib/reportes/tipos";
import { useEnVivo } from "@/lib/reportes/useEnVivo";
import { BarList } from "./BarList";

const PANEL = "flex flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4";

/**
 * Actividad de la última hora. Se refresca sola cada 10 segundos y se pausa con la pestaña oculta; el texto de arriba
 * dice cuándo fue la última lectura.
 */
export function PanelEnVivo({ repo, alcance, intervaloMs }: { repo: ReportesRepositorio; alcance: AlcanceReporte; intervaloMs?: number }) {
  const cargar = useCallback(() => repo.enVivo(alcance), [repo, alcance]);
  const vivo = useEnVivo(cargar, alcance, intervaloMs);
  const status: UiStatus = vivo.estado === "cargando" ? "loading" : vivo.estado === "error" ? "error" : "ready";

  return (
    <div className="flex flex-col gap-4">
      <UiStateBoundary status={status} errorMessage="No se pudo leer la actividad en vivo." onRetry={vivo.reintentar}>
        {vivo.datos ? (
          <>
            <div className="flex flex-wrap items-center justify-between gap-3">
              <p className="text-sm text-[color:var(--di-text-secondary)]" data-testid="frescura">
                Actualizado {textoHace(vivo.segundos)}
              </p>
              <Button variant="primary" onClick={vivo.reintentar}>
                Actualizar ahora
              </Button>
            </div>
            <p className="text-sm text-[color:var(--di-text-secondary)]">
              «Última hora» son las consultas de los últimos 60 minutos. La pantalla se actualiza sola cada 10 segundos.
            </p>
            {vivo.pausado ? <InlineAlert tone="info">La actualización está en pausa mientras la pestaña está oculta.</InlineAlert> : null}
            <div className={METRICAS_GRID_CLS}>
              <TarjetaMetrica etiqueta="Consultas en la última hora" cifra={formatearNumero(vivo.datos.consultasUltimaHora)} pie="Exitosas y fallidas juntas" icono="rapido" />
              <TarjetaMetrica
                etiqueta="Fallos en la última hora"
                cifra={formatearNumero(vivo.datos.fallosUltimaHora)}
                pie={
                  vivo.datos.consultasUltimaHora > 0
                    ? `${porcentaje(vivo.datos.fallosUltimaHora, vivo.datos.consultasUltimaHora)} % de las consultas de la última hora`
                    : "Sin consultas en la última hora"
                }
                icono="pendientes"
                pendiente={vivo.datos.fallosUltimaHora > 0}
              />
            </div>
            <section aria-labelledby="titulo-vivo-servicios" className={PANEL}>
              <h2 id="titulo-vivo-servicios" className="text-base font-bold text-[color:var(--di-text-primary)]">
                ¿Qué se está consultando ahora?
              </h2>
              <BarList
                items={vivo.datos.porServicio.map((s) => ({
                  key: s.id,
                  label: s.nombre,
                  value: s.consultas,
                  valueLabel: `${formatearNumero(s.consultas)} · ${porcentaje(s.consultas, vivo.datos?.consultasUltimaHora ?? 0)} %`,
                  hint: `${formatearNumero(s.exitosas)} ${s.exitosas === 1 ? "exitosa" : "exitosas"} · ${formatearNumero(s.fallidas)} ${s.fallidas === 1 ? "fallida" : "fallidas"}`,
                }))}
                testId="barras-vivo"
                emptyMessage="Sin consultas en la última hora."
              />
            </section>
          </>
        ) : null}
      </UiStateBoundary>
    </div>
  );
}
