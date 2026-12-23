import { useId, type ReactNode } from "react";
import { BarraProgreso } from "@flit/ui/BarraProgreso";
import { StatusBadge, type StatusBadgeTone } from "@flit/ui/StatusBadge";
import { TARJETA_CLS, TEXTO_SECUNDARIO_CLS } from "@/components/comun/estilos";
import { formatoCantidad } from "@/lib/flota/formatoGerencial";
import { formatoFecha } from "@/lib/estadisticas/formato";
import { formatoFechaDia } from "@/lib/liquidaciones/formato";

// Narrativa del reporte gerencial (HU #14960, D-8, G-7): historia por vista («story hero» del diseño), recuadros
// «Lectura clave» y tarjetas-pregunta (KPI del kit §4.7 con badge, barra de progreso y texto explicativo). Patrón nuevo:
// queda local, listo para que el ui-agent lo promueva a packages/ui (TarjetaMetrica no tiene variante con barra y badge).

/** Cifra resaltada dentro de un texto: azul de acción o naranja de alerta (nunca solo color: va en negrita). */
export function Cifra({ children, tono = "normal" }: { children: ReactNode; tono?: "normal" | "accion" | "alerta" }) {
  const color = tono === "accion" ? "text-[color:var(--kit-azul-texto)]" : tono === "alerta" ? "text-[color:var(--badge-warning-fg)]" : "text-[color:var(--di-text-primary)]";
  return <strong className={`font-semibold ${color}`}>{children}</strong>;
}

/** «Corte al 10/12/2026 · 120 vehículos · 2 departamentos»; las partes que no llegaron se omiten. */
export function textoCorte(fechaCorte: string | null | undefined, totalPlacas: number | null | undefined, departamentos?: number | null): string {
  return [
    // fechaCorte es date-time (FechaCorteGerencial): el día se toma en hora de Bogotá; una fecha sola va tal cual.
    fechaCorte ? `Corte al ${/^\d{4}-\d{2}-\d{2}$/.test(fechaCorte) ? formatoFechaDia(fechaCorte) : formatoFecha(fechaCorte)}` : null,
    typeof totalPlacas === "number" ? `${formatoCantidad(totalPlacas)} ${totalPlacas === 1 ? "vehículo" : "vehículos"}` : null,
    typeof departamentos === "number" ? `${formatoCantidad(departamentos)} ${departamentos === 1 ? "departamento" : "departamentos"}` : null,
  ]
    .filter(Boolean)
    .join(" · ");
}

/** Historia de la vista: «Vista n de 5 · …», corte, pregunta (h2) y una o dos frases con cifras dinámicas. */
export function HistoriaVista({
  numero,
  contexto,
  corte,
  titulo,
  children,
  testId,
}: {
  numero: number;
  contexto: string;
  corte?: string;
  titulo: string;
  children: ReactNode;
  testId?: string;
}) {
  const id = useId();
  return (
    <section aria-labelledby={`${id}-titulo`} className={`${TARJETA_CLS} border-l-4 border-l-[color:var(--kit-azul)] flex flex-col gap-1.5`}>
      <p className="text-xs font-semibold uppercase tracking-wider text-[color:var(--kit-azul-texto)]">{`Vista ${numero} de 5 · ${contexto}`}</p>
      {corte ? <p className={TEXTO_SECUNDARIO_CLS}>{corte}</p> : null}
      <h2 id={`${id}-titulo`} className="text-lg font-bold text-flit-primary">
        {titulo}
      </h2>
      <p data-testid={testId} className="text-sm leading-relaxed text-[color:var(--di-text-secondary)]">
        {children}
      </p>
    </section>
  );
}

/** Recuadro «Lectura clave» bajo un gráfico; `alerta` para decisiones o puntos de atención. */
export function LecturaClave({ children, etiqueta = "Lectura clave:", alerta = false }: { children: ReactNode; etiqueta?: string; alerta?: boolean }) {
  return (
    <p
      className={`rounded-[9px] border-l-4 px-3 py-2 text-xs leading-relaxed text-[color:var(--di-text-primary)] ${
        alerta ? "border-l-[color:var(--kit-naranja)] bg-[var(--di-warning-soft)]" : "border-l-[color:var(--kit-azul)] bg-[var(--di-accent-soft)]"
      }`}
    >
      <span className={`mr-1 font-bold ${alerta ? "text-[color:var(--badge-warning-fg)]" : "text-[color:var(--kit-azul-texto)]"}`}>{etiqueta}</span>
      {children}
    </p>
  );
}

/** Rejilla de tarjetas-pregunta (columnas de 240 px como mínimo). */
export const TARJETAS_GRID_CLS = "grid grid-cols-[repeat(auto-fit,minmax(240px,1fr))] gap-3";

/**
 * Tarjeta-pregunta del diseño («metric-card»): pregunta como título, cifra con color semántico, badge opcional, barra de
 * progreso opcional y texto que explica cómo se calculó y de dónde salió el dato.
 */
export function TarjetaPregunta({
  pregunta,
  cifra,
  complemento,
  tono = "normal",
  badge,
  progreso,
  children,
}: {
  pregunta: string;
  cifra: ReactNode;
  /** Texto pequeño junto a la cifra («de 120»). */
  complemento?: ReactNode;
  tono?: "normal" | "accion" | "alerta";
  badge?: { label: string; tone: StatusBadgeTone };
  progreso?: { valor: number; maximo: number; etiqueta: string; texto?: string };
  children?: ReactNode;
}) {
  const id = useId();
  const color = tono === "accion" ? "var(--kit-azul-texto)" : tono === "alerta" ? "var(--badge-warning-fg)" : "var(--di-text-primary)";
  return (
    <section aria-labelledby={`${id}-pregunta`} className={`${TARJETA_CLS} flex flex-col gap-2`}>
      <div className="flex items-start justify-between gap-2">
        <h3 id={`${id}-pregunta`} className="text-sm font-semibold text-flit-primary">
          {pregunta}
        </h3>
        {badge ? <StatusBadge tone={badge.tone} label={badge.label} /> : null}
      </div>
      <p className="text-[length:var(--di-text-cifra)] font-bold leading-[1.1] tabular-nums" style={{ color }}>
        <span>{cifra}</span>
        {complemento ? (
          <>
            {" "}
            <span className="text-base font-medium text-[color:var(--di-text-secondary)]">{complemento}</span>
          </>
        ) : null}
      </p>
      {progreso ? <BarraProgreso etiqueta={progreso.etiqueta} valor={progreso.valor} maximo={progreso.maximo} textoValor={progreso.texto} /> : null}
      {children ? <div className={`${TEXTO_SECUNDARIO_CLS} flex flex-col gap-1`}>{children}</div> : null}
    </section>
  );
}
