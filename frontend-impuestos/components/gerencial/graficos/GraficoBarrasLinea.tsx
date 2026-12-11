import { formatoCantidad, formatoMillones } from "@/lib/flota/formatoGerencial";
import { COLORES, EjeX, EjeY, LIENZO, Lienzo, MarcoGrafico, hayDatos, techo, type PropsComunes } from "./comun";

/**
 * Barras con línea en doble eje (energía, antigüedad y servicio del diseño): las barras (total liquidado) usan el eje
 * izquierdo en millones; la línea, el derecho en su propia unidad (millones o vehículos).
 *
 * Uso: <GraficoBarrasLinea titulo="Por energía" etiquetas={["Eléctrico"]} barras={{ nombre: "Total", valores: [2e6] }}
 *        linea={{ nombre: "Promedio", valores: [1e6], color: COLORES.turquesa, unidad: "millones" }} />
 */
export function GraficoBarrasLinea({
  titulo,
  descripcion,
  unidad,
  lectura,
  etiquetas,
  barras,
  linea,
  encabezadoCategoria = "Categoría",
}: PropsComunes & {
  etiquetas: string[];
  barras: { nombre: string; valores: Array<number | null>; colores?: string[] };
  linea: { nombre: string; valores: Array<number | null>; color: string; unidad: "millones" | "vehiculos" };
  encabezadoCategoria?: string;
}) {
  const { ancho, alto, izquierda, arriba, abajo } = LIENZO;
  const derecha = 64;
  const finito = (v: number | null | undefined): v is number => typeof v === "number" && Number.isFinite(v);
  const vacio = etiquetas.length === 0 || (!hayDatos(barras.valores) && !hayDatos(linea.valores));
  const maxBarras = techo(Math.max(0, ...barras.valores.map((v) => (finito(v) ? v : 0))));
  const maxLinea = techo(Math.max(0, ...linea.valores.map((v) => (finito(v) ? v : 0))));
  const banda = (ancho - izquierda - derecha) / Math.max(1, etiquetas.length);
  const centro = (i: number) => izquierda + banda * i + banda / 2;
  const alturaUtil = alto - arriba - abajo;
  const base = arriba + alturaUtil;
  const formatoLinea = linea.unidad === "millones" ? formatoMillones : formatoCantidad;
  const anchoBarra = Math.min(56, banda * 0.55);
  const puntos = linea.valores.flatMap((v, i) => (finito(v) ? [[centro(i), arriba + alturaUtil * (1 - Math.max(0, v) / maxLinea)] as const] : []));

  return (
    <MarcoGrafico
      titulo={titulo}
      descripcion={descripcion}
      unidad={unidad}
      lectura={lectura}
      vacio={vacio}
      leyenda={[
        { nombre: barras.nombre, color: barras.colores?.[0] ?? COLORES.azul },
        { nombre: linea.nombre, color: linea.color },
      ]}
      tabla={{
        encabezados: [encabezadoCategoria, barras.nombre, linea.nombre],
        filas: etiquetas.map((e, i) => ({ encabezado: e, celdas: [formatoMillones(barras.valores[i]), formatoLinea(linea.valores[i])] })),
      }}
    >
      <Lienzo modo="barras-linea">
        <EjeY maximo={maxBarras} />
        <g transform={`translate(${-(derecha - LIENZO.derecha)} 0)`}>
          <EjeY maximo={maxLinea} formato={formatoLinea} lado="derecho" />
        </g>
        {barras.valores.map((v, i) =>
          finito(v) && v > 0 ? (
            <rect
              key={etiquetas[i]}
              data-parte="barra"
              x={centro(i) - anchoBarra / 2}
              y={base - (v / maxBarras) * alturaUtil}
              width={anchoBarra}
              height={(v / maxBarras) * alturaUtil}
              rx={6}
              style={{ fill: barras.colores?.[i] ?? COLORES.azul }}
            >
              <title>{`${barras.nombre} · ${etiquetas[i]}: ${formatoMillones(v)}`}</title>
            </rect>
          ) : null,
        )}
        {puntos.length > 0 ? (
          <g>
            <polyline points={puntos.map(([x, y]) => `${x},${y}`).join(" ")} fill="none" style={{ stroke: linea.color }} strokeWidth={2.5} strokeLinejoin="round" />
            {puntos.map(([x, y], i) => (
              <circle key={i} cx={x} cy={y} r={4} style={{ fill: linea.color, stroke: "var(--di-surface-elevated)" }} strokeWidth={1.5} />
            ))}
          </g>
        ) : null}
        <EjeX etiquetas={etiquetas} centro={centro} />
      </Lienzo>
    </MarcoGrafico>
  );
}
