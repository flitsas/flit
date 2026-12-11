"use client";

import { useEffect, useState } from "react";
import { ETIQUETA_PUNTO_CLS, etiquetaKit } from "@flit/ui/StatusBadge";
import { TOOLTIP_SECUNDARIO_CLS, Tooltip } from "@flit/ui/Tooltip";
import { FOCO_CLS } from "@/components/configuracion/estilos";
import { TEXTO_SECUNDARIO_CLS } from "@/components/tablero/vistasDetalle/comun";
import type { ReconsultaSaneamiento } from "@/lib/saneamiento/api";
import {
  PREFIJO_RECONSULTA,
  ROTULO_MOTIVO_RECONSULTA,
  SECUNDARIO_RECONSULTA_EN_CURSO,
  etiquetaReconsulta,
  lineaFuenteReconsulta,
  motivoComunReconsulta,
  reconsultaVigente,
} from "@/lib/saneamiento/estados";

export interface EtiquetaReconsultaProps {
  reconsulta: ReconsultaSaneamiento | null | undefined;
  /** Reloj del FE (`useRelojReconsulta`): una EN_CURSO con `vence_en` pasado se pinta NO_CONFIRMADO/VENCIDA. */
  ahora?: Date;
  /**
   * «tooltip» (grilla): el detalle por fuente al enfocar o pasar el puntero. «visible» (backoffice): lista bajo el chip.
   * «aparte» (panel): solo el chip; la lista la pinta quien la usa con {@link ListaFuentesReconsulta} en su propia fila.
   */
  detalle?: "tooltip" | "visible" | "aparte";
}

const NOMBRE_LISTA = "Reconsulta por fuente";
/** Máximo de setTimeout (2^31 − 1 ms); más allá el navegador lo dispara de inmediato. */
const MAXIMO_TEMPORIZADOR_MS = 2_147_483_647;
/** Adelanto tolerado del temporizador. */
const MARGEN_TEMPORIZADOR_MS = 50;

/**
 * Resultado de la reconsulta al marcar «Sanear» (HU #14811, spec-ui F14803 §2–§3): prefijo «Reconsulta:» + chip con la forma
 * de la etiqueta del kit y, debajo, el texto secundario (en curso o el motivo común). Va aparte del estado de la gestión
 * (`EtiquetaSaneamiento`) y nunca dentro de las celdas del semáforo. Sin `role="status"`: el anuncio lo hace la región viva
 * única de la pantalla. Textos y tonos salen de `lib/saneamiento/estados.ts`; sin reconsulta o con un estado desconocido no
 * pinta nada. Todo valor visual sale de tokens (`--badge-{tono}-*`).
 */
export function EtiquetaReconsulta({ reconsulta, ahora, detalle = "tooltip" }: EtiquetaReconsultaProps) {
  const vigente = reconsultaVigente(reconsulta, ahora);
  const etiqueta = etiquetaReconsulta(vigente);
  if (!vigente || !etiqueta) return null;
  const { texto, tono } = etiqueta;
  const motivo = motivoComunReconsulta(vigente);
  const corto = motivo ? ROTULO_MOTIVO_RECONSULTA[motivo].corto : null;
  const secundario = vigente.estado === "EN_CURSO" ? SECUNDARIO_RECONSULTA_EN_CURSO : corto;
  const nombre = `${PREFIJO_RECONSULTA} ${texto}${corto ? `, ${corto}` : ""}`;
  const lineas = vigente.fuentes.map(lineaFuenteReconsulta);
  const conTooltip = detalle === "tooltip" && lineas.length > 0;

  const grupo = (
    <span
      role="group"
      aria-label={nombre}
      tabIndex={conTooltip ? 0 : undefined}
      // Disparador enfocable del tooltip: anillo de foco del kit (el Tooltip no lo pone cuando el hijo ya es enfocable).
      className={`inline-flex flex-wrap items-center gap-1 rounded-full${conTooltip ? ` ${FOCO_CLS}` : ""}`}
    >
      <span className={TEXTO_SECUNDARIO_CLS}>{PREFIJO_RECONSULTA}</span>
      <span {...etiquetaKit({ c: `var(--badge-${tono}-border)`, ct: `var(--badge-${tono}-fg)` })}>
        <span className={`${ETIQUETA_PUNTO_CLS}${vigente.estado === "EN_CURSO" ? " motion-safe:animate-pulse" : ""}`} aria-hidden="true" />
        {texto}
      </span>
      {secundario && <span className={TEXTO_SECUNDARIO_CLS}>{secundario}</span>}
    </span>
  );

  if (conTooltip) {
    return (
      <Tooltip
        contenido={lineas.map((linea, i) => (
          <span key={i} className={i === 0 ? "block" : TOOLTIP_SECUNDARIO_CLS}>
            {linea}
          </span>
        ))}
      >
        {grupo}
      </Tooltip>
    );
  }
  if (detalle !== "visible") return grupo;
  return (
    <div className="flex flex-col items-start gap-1">
      {grupo}
      <ListaLineas lineas={lineas} />
    </div>
  );
}

function ListaLineas({ lineas }: { lineas: string[] }) {
  return (
    <ul aria-label={NOMBRE_LISTA} className="flex flex-col gap-0.5">
      {lineas.map((linea, i) => (
        <li key={i} className={TEXTO_SECUNDARIO_CLS}>
          {linea}
        </li>
      ))}
    </ul>
  );
}

/**
 * Detalle por fuente de la reconsulta («Reconsulta por fuente») para pintarlo en su propia fila, debajo de la etiqueta con
 * `detalle="aparte"` (panel de deuda, spec-ui F14803 §1). Mismo reloj y mismas líneas que la etiqueta; sin reconsulta vigente
 * o sin fuentes no pinta nada.
 */
export function ListaFuentesReconsulta({ reconsulta, ahora }: Pick<EtiquetaReconsultaProps, "reconsulta" | "ahora">) {
  const vigente = reconsultaVigente(reconsulta, ahora);
  if (!vigente || !etiquetaReconsulta(vigente) || vigente.fuentes.length === 0) return null;
  return <ListaLineas lineas={vigente.fuentes.map(lineaFuenteReconsulta)} />;
}

/**
 * Reloj de la reconsulta: devuelve la hora con la que se pintan las etiquetas y programa un `setTimeout` al `vence_en` más
 * próximo de las que siguen EN_CURSO, para que una vencida pase a «No se pudo confirmar» aunque no llegue otro sondeo
 * (`hayPendientes` ya no sondea las vencidas). Sin reconsultas en curso no programa nada.
 */
export function useRelojReconsulta(reconsultas: ReadonlyArray<ReconsultaSaneamiento | null | undefined>): Date {
  const [ahora, setAhora] = useState(() => new Date());
  const proximo = proximoVencimiento(reconsultas, ahora.getTime());
  useEffect(() => {
    if (proximo === null) return;
    // La espera se acota al máximo de setTimeout (un valor mayor dispararía de inmediato). Al llegar, la hora nunca queda
    // antes del vencimiento aunque el temporizador se adelante unos milisegundos; si se acotó, solo avanza el reloj.
    const espera = Math.min(Math.max(0, proximo - Date.now()), MAXIMO_TEMPORIZADOR_MS);
    const temporizador = setTimeout(() => {
      const t = Date.now();
      setAhora(new Date(proximo - t <= MARGEN_TEMPORIZADOR_MS ? Math.max(t, proximo) : t));
    }, espera);
    return () => clearTimeout(temporizador);
  }, [proximo]);
  return ahora;
}

/** `vence_en` más próximo, posterior a `limite`, de las reconsultas EN_CURSO; null si no hay ninguna. */
function proximoVencimiento(reconsultas: ReadonlyArray<ReconsultaSaneamiento | null | undefined>, limite: number): number | null {
  let proximo: number | null = null;
  for (const r of reconsultas) {
    if (r?.estado !== "EN_CURSO") continue;
    const vence = Date.parse(r.vence_en);
    if (!Number.isNaN(vence) && vence > limite && (proximo === null || vence < proximo)) proximo = vence;
  }
  return proximo;
}
