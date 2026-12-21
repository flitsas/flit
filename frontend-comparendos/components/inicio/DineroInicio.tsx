"use client";

import { Cargador } from "@flit/ui/Loader";
import { TarjetaPlegable } from "@flit/ui/TarjetaPlegable";
import { METRICAS_GRID_CLS, TarjetaMetrica } from "@flit/ui/TarjetaMetrica";
import { formatoPesos } from "@/lib/format/date";
import { ahorroPorConfirmarCorto, pesosCorto, textoPeriodo, type RespuestaDineroInicio } from "@/lib/reportes";

/**
 * La franja de dinero del Inicio (rediseño R2; segunda desde R4): cuatro tarjetas en un bloque plegable y abierto, para
 * que la plata no compita con la operación. La tendencia, la dona, el dinero por organismo y el cobro coactivo están en Reportes.
 */
export function DineroInicio({ datos }: { datos: RespuestaDineroInicio | null }) {
  if (!datos)
    return (
      <TarjetaPlegable titulo="Dinero" abiertaInicial nivelTitulo={2}>
        {/* Cuatro tarjetas fantasma en la misma grilla y con el alto real de una TarjetaMetrica (120 px, medido): la
            reserva cuadra en todos los anchos (en celular se apilan como las reales) y la operación no salta. */}
        <div className={METRICAS_GRID_CLS} aria-busy="true" aria-label="Cargando el dinero">
          {[0, 1, 2, 3].map((i) => (
            <div key={i} className="flex h-[120px] items-center justify-center rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)]">
              {i === 0 && <Cargador />}
            </div>
          ))}
        </div>
      </TarjetaPlegable>
    );
  const d = datos.dinero;
  const periodo = textoPeriodo(datos.alcance.desde, datos.alcance.hasta);
  return (
    <TarjetaPlegable titulo="Dinero" abiertaInicial nivelTitulo={2}>
      <div className={METRICAS_GRID_CLS} data-testid="kpis-dinero">
        <TarjetaMetrica
          etiqueta="Deuda que se puede cobrar"
          cifra={pesosCorto(d.exigible.valor)}
          title={formatoPesos(d.exigible.valor)}
          pie={`${d.exigible.cantidad.toLocaleString("es-CO")} comparendos sin notificar, en tiempo o vencidos`}
        />
        <TarjetaMetrica
          etiqueta="Caducada o prescrita"
          cifra={pesosCorto(d.noExigible.valor)}
          colorCifra="var(--di-text-secondary)"
          title={formatoPesos(d.noExigible.valor)}
          pie={`${d.noExigible.cantidad.toLocaleString("es-CO")} comparendos que el organismo ya no puede cobrar`}
        />
        <TarjetaMetrica
          etiqueta="Ahorro confirmado"
          cifra={pesosCorto(d.ahorroLogrado)}
          colorCifra="var(--flit-success-ink)"
          title={[formatoPesos(d.ahorroLogrado), d.ahorroPorConfirmar ? `${formatoPesos(d.ahorroPorConfirmar)} por confirmar` : ""].filter(Boolean).join(" · ")}
          pie={[ahorroPorConfirmarCorto(d.ahorroPorConfirmar), `Derechos de petición favorables · ${periodo}`].filter(Boolean).join(" · ")}
        />
        <TarjetaMetrica
          etiqueta="Pagado"
          cifra={pesosCorto(d.pagado.total)}
          title={`${formatoPesos(d.pagado.total)} · CC ${formatoPesos(d.pagado.cc)} · PC ${formatoPesos(d.pagado.pc)} · BC ${formatoPesos(d.pagado.bc)}`}
          pie={`${d.pagado.cantidad.toLocaleString("es-CO")} pagos · ${periodo}`}
        />
        </div>
    </TarjetaPlegable>
  );
}
