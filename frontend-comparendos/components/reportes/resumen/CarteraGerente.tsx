"use client";

import { InlineAlert } from "@flit/ui";
import { Cargador } from "@flit/ui/Loader";
import { BarrasSimples } from "@/components/inicio/BarrasSimples";
import { PanelInicio } from "@/components/inicio/PanelInicio";
import { formatoPesos } from "@/lib/format/date";
import { hrefEnlace, porcentajeCorto, type AlcanceEnlace, type CarteraGerente as Cartera, type ParteCartera } from "@/lib/gerente";
import { pesosCorto } from "@/lib/reportes";
import type { Carga } from "@/lib/useCarga";

const n = (x: number) => x.toLocaleString("es-CO");

/**
 * «De qué está hecha la cartera» (Epic #14971): qué parte de lo pendiente se detectó por cámara, cuánto se pudo evitar y
 * cuánto está en cobro coactivo, más la deuda promedio por vehículo con pendientes. Toda cifra dice su base.
 */
export function CarteraGerente({ carga, alcance }: { carga: Carga<Cartera>; alcance: AlcanceEnlace }) {
  const c = carga.estado === "ready" ? carga.datos : null;
  const fila = (clave: string, etiqueta: string, p: ParteCartera, color: string) => {
    // Sin porcentaje (el coactivo cuenta también lo pagado: no es una parte de los pendientes): solo cantidad y valor.
    const conParte = p.porcentaje !== null;
    const cantidad = `${n(p.cantidad)} ${p.cantidad === 1 ? "comparendo" : "comparendos"}`;
    return {
      clave,
      etiqueta,
      // La barra es el porcentaje (0–1) sobre los pendientes.
      valor: Math.round((p.porcentaje ?? 0) * 1000),
      sinBarra: !conParte,
      cifra: conParte ? `${porcentajeCorto(p.porcentaje)} · ${n(p.cantidad)}` : n(p.cantidad),
      detalle: pesosCorto(p.valor),
      href: p.enlace && p.cantidad > 0 ? hrefEnlace(p.enlace, alcance) : undefined,
      ariaLabel: conParte
        ? `${etiqueta}: ${porcentajeCorto(p.porcentaje)} de los pendientes, ${cantidad} por ${formatoPesos(p.valor)}. Ver en la bandeja`
        : `${etiqueta}: ${cantidad} por ${formatoPesos(p.valor)}. Ver en la bandeja`,
      color,
    };
  };
  return (
    <PanelInicio
      titulo="De qué está hecha la cartera"
      subtitulo={c ? `Sobre ${n(c.pendientes)} ${c.pendientes === 1 ? "comparendo pendiente" : "comparendos pendientes"} de ${n(c.vehiculos)} ${c.vehiculos === 1 ? "vehículo" : "vehículos"}, a hoy.` : "Lo pendiente a hoy."}
      icono="reportes"
      data-testid="cartera"
    >
      {carga.estado === "loading" && (
        <div className="flex min-h-40 items-center justify-center" role="status" aria-label="Cargando la cartera">
          <Cargador />
        </div>
      )}
      {carga.estado === "error" && (
        <InlineAlert tone="error" compact>
          No se pudo cargar la composición de la cartera. {carga.error}{" "}
          <button type="button" className="font-semibold underline" onClick={carga.recargar}>
            Reintentar
          </button>
        </InlineAlert>
      )}
      {c && c.pendientes === 0 && <p className="text-sm text-[color:var(--di-text-tertiary)]">No hay comparendos pendientes.</p>}
      {c && c.pendientes > 0 && (
        <div className="flex flex-col gap-4">
          <BarrasSimples
            maximo={1000}
            filas={[
              fila("camara", "Detectados por cámara", c.camara, "var(--kit-azul)"),
              fila("evitables", "Evitables (SOAT y técnico-mecánica)", c.evitables, "var(--kit-amarillo)"),
              fila("coactivo", "En cobro coactivo", c.coactivo, "var(--kit-naranja)"),
            ]}
          />
          {c.promedioPorVehiculo !== null && (
            <p className="m-0 flex items-baseline justify-between gap-3 text-sm">
              <span className="font-medium text-[color:var(--di-text-primary)]">Deuda promedio por vehículo con pendientes</span>
              <span className="shrink-0 font-semibold tabular-nums" title={formatoPesos(c.promedioPorVehiculo)}>
                {pesosCorto(c.promedioPorVehiculo)}
              </span>
            </p>
          )}
        </div>
      )}
    </PanelInicio>
  );
}
