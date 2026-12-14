import { useId, type ReactNode } from "react";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { Leyenda, SECCION_CLS, SUBTITULO_CLS, TITULO_SECCION_CLS } from "@/components/estadisticas/Figura";
import { RegionDesplazable } from "@/components/estadisticas/RegionDesplazable";
import { TablaAlternativa, type FilaAlternativa } from "@/components/estadisticas/TablaAlternativa";
import { formatoMillones } from "@/lib/flota/formatoGerencial";

// Gráficos del reporte gerencial (HU #14960, D-1). SVG propio sin librerías, con la paleta del kit (§4.22: azul, turquesa,
// amarillo, verde, naranja, gris y tinta), tipografía heredada (Poppins) y la tabla alternativa «Ver datos» (WCAG 1.1.1,
// 1.3.1 y 1.4.1). No hay un Chart en packages/ui: estos componentes quedan listos para promoverlo (R1 del plan,
// ui-agent); mientras tanto viven aquí y reutilizan Leyenda, RegionDesplazable y TablaAlternativa de components/estadisticas.

/** Paleta de series del kit (§4.22), siempre por token. */
export const COLORES = {
  azul: "var(--chart-1)",
  turquesa: "var(--chart-2)",
  amarillo: "var(--chart-3)",
  verde: "var(--chart-4)",
  naranja: "var(--chart-5)",
  gris: "var(--serie-gris-control)",
  tinta: "var(--di-text-primary)",
} as const;

export interface SerieGrafico {
  nombre: string;
  /** Token de color; una serie sin color usa el azul del kit. */
  color?: string;
  /** Pesos; null = «Sin dato» (no se pinta). */
  valores: Array<number | null>;
}

export interface PropsComunes {
  titulo: string;
  descripcion?: string;
  /** Badge de unidades junto al título. */
  unidad?: string;
  /** «Lectura clave» bajo el gráfico (LecturaClave de Narrativa). */
  lectura?: ReactNode;
}

export const SIN_DATOS_GRAFICO = "Sin datos para graficar";

/** Geometría común del lienzo (viewBox). */
export const LIENZO = { ancho: 640, alto: 260, izquierda: 64, derecha: 16, arriba: 12, abajo: 44 } as const;

export const RESUMEN_CLS =
  "w-fit cursor-pointer rounded-sm font-semibold text-[color:var(--kit-azul-texto)] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[color:var(--di-action)]";

export const hayDatos = (valores: Array<number | null>) => valores.some((v) => typeof v === "number" && Number.isFinite(v) && v !== 0);

/** Máximo «redondo» para el eje: 1, 2 o 5 × 10^n por encima del dato. */
export function techo(maximo: number): number {
  if (!(maximo > 0)) return 1;
  const potencia = 10 ** Math.floor(Math.log10(maximo));
  for (const m of [1, 2, 2.5, 5, 10]) if (m * potencia >= maximo) return m * potencia;
  return 10 * potencia;
}

/** Parte un rótulo largo en dos líneas para el eje X. */
export function lineasRotulo(texto: string, maximo = 16): string[] {
  if (texto.length <= maximo) return [texto];
  const palabras = texto.split(" ");
  const primera: string[] = [];
  while (palabras.length && [...primera, palabras[0]].join(" ").length <= maximo) primera.push(palabras.shift()!);
  if (!primera.length) primera.push(palabras.shift()!);
  const resto = palabras.join(" ");
  return resto ? [primera.join(" "), resto.length > maximo + 4 ? `${resto.slice(0, maximo + 2)}…` : resto] : [primera.join(" ")];
}

/** Rejilla horizontal y rótulos del eje Y izquierdo (montos en millones). */
export function EjeY({ maximo, formato = formatoMillones, lado = "izquierdo" }: { maximo: number; formato?: (v: number) => string; lado?: "izquierdo" | "derecho" }) {
  const { ancho, alto, izquierda, derecha, arriba, abajo } = LIENZO;
  const alturaUtil = alto - arriba - abajo;
  const marcas = [0, 0.25, 0.5, 0.75, 1];
  return (
    <g data-eje={lado}>
      {marcas.map((m) => {
        const y = arriba + alturaUtil * (1 - m);
        return (
          <g key={m}>
            {lado === "izquierdo" ? <line x1={izquierda} x2={ancho - derecha} y1={y} y2={y} style={{ stroke: "var(--di-divider)" }} strokeWidth={1} /> : null}
            <text
              x={lado === "izquierdo" ? izquierda - 6 : ancho - derecha + 6}
              y={y + 4}
              textAnchor={lado === "izquierdo" ? "end" : "start"}
              fontSize={10}
              style={{ fill: "var(--di-text-secondary)" }}
            >
              {formato(maximo * m)}
            </text>
          </g>
        );
      })}
    </g>
  );
}

/** Rótulos del eje X, centrados en cada banda. */
export function EjeX({ etiquetas, centro }: { etiquetas: string[]; centro: (i: number) => number }) {
  const y = LIENZO.alto - LIENZO.abajo + 16;
  return (
    <g data-eje="x">
      {etiquetas.map((e, i) => (
        <text key={`${e}-${i}`} x={centro(i)} y={y} textAnchor="middle" fontSize={10.5} style={{ fill: "var(--di-text-secondary)" }}>
          {lineasRotulo(e).map((l, j) => (
            <tspan key={j} x={centro(i)} dy={j === 0 ? 0 : 13}>
              {l}
            </tspan>
          ))}
        </text>
      ))}
    </g>
  );
}

/** Lienzo SVG decorativo: la información va en la leyenda y en «Ver datos». */
export function Lienzo({ children, modo, ancho = LIENZO.ancho, alto = LIENZO.alto }: { children: ReactNode; modo?: string; ancho?: number; alto?: number }) {
  return (
    <svg viewBox={`0 0 ${ancho} ${alto}`} width="100%" aria-hidden="true" focusable="false" data-modo={modo} className="h-auto max-h-72 overflow-visible">
      {children}
    </svg>
  );
}

/**
 * Tarjeta del gráfico: `<figure>` con nombre del título, badge de unidades, descripción, lienzo, leyenda en texto,
 * «Lectura clave» y «Ver datos» con la tabla alternativa.
 */
export function MarcoGrafico({
  titulo,
  descripcion,
  unidad = "Millones COP",
  lectura,
  leyenda,
  tabla,
  vacio,
  children,
}: PropsComunes & {
  leyenda?: Array<{ nombre: string; color: string; texto?: string }>;
  tabla: { encabezados: string[]; filas: FilaAlternativa[] };
  vacio: boolean;
  children: ReactNode;
}) {
  const id = useId();
  return (
    <figure aria-labelledby={`${id}-titulo`} className={`m-0 ${SECCION_CLS}`}>
      <figcaption className="flex flex-col gap-1">
        <span className="flex flex-wrap items-center justify-between gap-2">
          <h3 id={`${id}-titulo`} className={TITULO_SECCION_CLS}>
            {titulo}
          </h3>
          <StatusBadge tone="info" label={unidad} />
        </span>
        {descripcion ? <span className={SUBTITULO_CLS}>{descripcion}</span> : null}
      </figcaption>
      {vacio ? (
        <p className={SUBTITULO_CLS}>{SIN_DATOS_GRAFICO}</p>
      ) : (
        <>
          {children}
          {leyenda && leyenda.length > 0 ? <Leyenda items={leyenda} /> : null}
          <details className="group text-xs">
            <summary className={RESUMEN_CLS}>Ver datos</summary>
            <RegionDesplazable nombre={`Datos de ${titulo}`} className="mt-2 max-h-64 overflow-auto">
              <TablaAlternativa visible titulo={titulo} encabezados={tabla.encabezados} filas={tabla.filas} />
            </RegionDesplazable>
          </details>
        </>
      )}
      {lectura}
    </figure>
  );
}
