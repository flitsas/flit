import { formatoMillones } from "@/lib/flota/formatoGerencial";
import { COLORES, EjeX, EjeY, LIENZO, Lienzo, MarcoGrafico, hayDatos, techo, type PropsComunes, type SerieGrafico } from "./comun";

/**
 * Líneas con área suave (serie acumulada mes a mes del diseño). Un punto null corta la línea (no se dibuja como 0).
 *
 * Uso: <GraficoLinea titulo="Acumulado" etiquetas={["Ene 2026"]} series={[{ nombre: "Pagado", valores: [4e6] }]} />
 */
export function GraficoLinea({
  titulo,
  descripcion,
  unidad,
  lectura,
  etiquetas,
  series,
  encabezadoCategoria = "Mes",
}: PropsComunes & { etiquetas: string[]; series: SerieGrafico[]; encabezadoCategoria?: string }) {
  const { ancho, alto, izquierda, derecha, arriba, abajo } = LIENZO;
  const vacio = etiquetas.length === 0 || !series.some((s) => hayDatos(s.valores));
  const maximo = techo(Math.max(0, ...series.flatMap((s) => s.valores.map((v) => (typeof v === "number" && Number.isFinite(v) ? v : 0)))));
  const paso = (ancho - izquierda - derecha) / Math.max(1, etiquetas.length);
  const x = (i: number) => izquierda + paso * i + paso / 2;
  const alturaUtil = alto - arriba - abajo;
  const y = (v: number) => arriba + alturaUtil * (1 - Math.max(0, v) / maximo);
  const base = arriba + alturaUtil;
  const color = (j: number) => series[j]?.color ?? [COLORES.tinta, COLORES.azul][j % 2];

  return (
    <MarcoGrafico
      titulo={titulo}
      descripcion={descripcion}
      unidad={unidad}
      lectura={lectura}
      vacio={vacio}
      leyenda={series.map((s, j) => ({ nombre: s.nombre, color: color(j) }))}
      tabla={{
        encabezados: [encabezadoCategoria, ...series.map((s) => s.nombre)],
        filas: etiquetas.map((e, i) => ({ encabezado: e, celdas: series.map((s) => formatoMillones(s.valores[i])) })),
      }}
    >
      <Lienzo modo="linea">
        <EjeY maximo={maximo} />
        {series.map((s, j) => {
          const puntos = s.valores.flatMap((v, i) => (typeof v === "number" && Number.isFinite(v) ? [[x(i), y(v)] as const] : []));
          if (puntos.length === 0) return null;
          const linea = puntos.map(([px, py]) => `${px},${py}`).join(" ");
          const area = `${puntos[0][0]},${base} ${linea} ${puntos[puntos.length - 1][0]},${base}`;
          return (
            <g key={s.nombre}>
              <polygon points={area} style={{ fill: color(j) }} fillOpacity={0.12} />
              <polyline points={linea} fill="none" style={{ stroke: color(j) }} strokeWidth={2.5} strokeLinejoin="round" />
              {puntos.map(([px, py], i) => (
                <circle key={i} cx={px} cy={py} r={3.5} style={{ fill: color(j) }} />
              ))}
            </g>
          );
        })}
        <EjeX etiquetas={etiquetas} centro={x} />
      </Lienzo>
    </MarcoGrafico>
  );
}
