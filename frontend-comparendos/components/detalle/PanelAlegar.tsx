"use client";

import { Icono } from "@flit/ui/Icono";
import { InlineAlert } from "@flit/ui";
import type { ContextoDetalle } from "@/components/detalle/extensiones";
import { BOTON_PRIMARIO_CLS } from "@/components/ui/estilos";
import { cartasDp } from "@/lib/cartasDp";
import { infraccionConDescripcion, mensajeMotivo, razonLegible } from "@/lib/decisionDp";
import { useCarga } from "@/lib/useCarga";

/**
 * «Qué se puede alegar» (HU #14613) con los argumentos de DP 2.0: sale de la misma revisión que arma la carta, así el panel y
 * la carta nunca dicen cosas distintas. Solo lee; `onArmar` abre la carta.
 */
export function PanelAlegar({ ctx, onArmar }: { ctx: ContextoDetalle; onArmar?: () => void }) {
  const d = ctx.detalle;
  const cerrado = !d.activo ? "Inactivo" : d.pagado ? "Pagado" : null;
  const carga = useCarga(cerrado ? null : `carta-de:${d.id}`, (signal) => cartasDp.preparar({ comparendoIds: [d.id] }, signal));
  const argumentos = carga.datos?.cartas[0]?.comparendos[0]?.argumentos ?? [];
  const fuera = carga.datos?.fuera[0] ?? null;
  const infraccion = infraccionConDescripcion(d.infraccion.codigo, d.infraccion.descripcion);
  const conDescuento = d.situacion.ventanaDescuento.startsWith("Descuento");
  const aviso = cerrado ? mensajeMotivo(cerrado) : conDescuento && argumentos.length > 0 ? mensajeMotivo("VentanaDescuento") : null;

  return (
    <section aria-label="Qué se puede alegar" className="flex min-w-0 flex-col gap-3">
      <h4 className="text-xs font-semibold">Qué se puede alegar</h4>
      {infraccion && <p className="break-words text-xs text-muted-foreground">Infracción: {infraccion}</p>}
      {carga.estado === "loading" && <p className="text-xs text-muted-foreground">Revisando qué se puede alegar…</p>}
      {carga.estado === "error" && (
        <InlineAlert tone="error" action={<button type="button" className="text-sm font-semibold underline" onClick={carga.recargar}>Reintentar</button>}>
          {carga.error}
        </InlineAlert>
      )}
      {argumentos.length > 0 && (
        <ul className="flex flex-col divide-y divide-border rounded-md border border-border">
          {argumentos.map((a) => (
            <li key={a.letra} className="flex min-w-0 flex-col gap-0.5 px-3 py-2 text-xs">
              <span className="break-words font-semibold">{a.nombre}</span>
              <span className="break-words text-muted-foreground">{razonLegible(a.razon, d.infraccion)}</span>
            </li>
          ))}
        </ul>
      )}
      {fuera && (
        <InlineAlert tone="info" compact>
          {fuera.motivo}
        </InlineAlert>
      )}
      {aviso && (
        <InlineAlert tone="info" title={aviso.titulo} compact>
          {aviso.detalle}
        </InlineAlert>
      )}
      {onArmar && argumentos.length > 0 && (
        <button type="button" className={`${BOTON_PRIMARIO_CLS} self-start`} onClick={onArmar}>
          <Icono nombre="radicacion" className="h-3.5 w-3.5" />
          Armar la carta
        </button>
      )}
    </section>
  );
}
