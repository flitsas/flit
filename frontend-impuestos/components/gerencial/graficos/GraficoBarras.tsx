import { formatoMillones } from "@/lib/flota/formatoGerencial";
import { COLORES, EjeX, EjeY, LIENZO, Lienzo, MarcoGrafico, hayDatos, techo, type PropsComunes, type SerieGrafico } from "./comun";

/**
 * Barras verticales en millones (puente financiero, escenarios, descuento por departamento, impacto por tecnología).
 * `agrupado` pone las series lado a lado; `apilado` las suma en una columna. Con una sola serie, `coloresPorBarra` da un
 * color a cada categoría (como el puente del diseño) y la leyenda se omite: cada barra ya tiene su rótulo en el eje.
 *
 * Uso: <GraficoBarras titulo="Escenarios" etiquetas={["Cierre", "Base"]} series={[{ nombre: "Millones COP", valores: [1e8, 1.1e8] }]} />
 */
export function GraficoBarras({
  titulo,
  descripcion,
  unidad,
  lectura,
  etiquetas,
  series,
  modo = "agrupado",
  coloresPorBarra,
  encabezadoCategoria = "Categoría",
}: PropsComunes & {
  etiquetas: string[];
  series: SerieGrafico[];
  modo?: "agrupado" | "apilado";
  coloresPorBarra?: string[];
  encabezadoCategoria?: string;
}) {
  const { ancho, alto, izquierda, derecha, arriba, abajo } = LIENZO;
  const valor = (v: number | null | undefined) => (typeof v === "number" && Number.isFinite(v) && v > 0 ? v : 0);
  const vacio = etiquetas.length === 0 || !series.some((s) => hayDatos(s.valores));
  const totales = etiquetas.map((_, i) => (modo === "apilado" ? series.reduce((t, s) => t + valor(s.valores[i]), 0) : Math.max(0, ...series.map((s) => valor(s.valores[i])))));
  const maximo = techo(Math.max(0, ...totales));
  const banda = (ancho - izquierda - derecha) / Math.max(1, etiquetas.length);
  const alturaUtil = alto - arriba - abajo;
  const alturaDe = (v: number) => (v / maximo) * alturaUtil;
  const base = arriba + alturaUtil;
  const colorSerie = (i: number) => series[i]?.color ?? [COLORES.azul, COLORES.verde, COLORES.amarillo, COLORES.naranja][i % 4];

  const barras = etiquetas.flatMap((etiqueta, i) => {
    const x0 = izquierda + banda * i;
    if (modo === "apilado") {
      const anchoBarra = Math.min(48, banda * 0.6);
      let acumulado = 0;
      return series.map((s, j) => {
        const v = valor(s.valores[i]);
        const y = base - alturaDe(acumulado + v);
        acumulado += v;
        return v > 0 ? (
          <rect key={`${etiqueta}-${s.nombre}`} data-parte="barra" x={x0 + (banda - anchoBarra) / 2} y={y} width={anchoBarra} height={alturaDe(v)} style={{ fill: colorSerie(j) }}>
            <title>{`${s.nombre} · ${etiqueta}: ${formatoMillones(v)}`}</title>
          </rect>
        ) : null;
      });
    }
    const anchoGrupo = Math.min(banda * 0.7, 40 * series.length);
    const anchoBarra = anchoGrupo / Math.max(1, series.length);
    return series.map((s, j) => {
      const v = valor(s.valores[i]);
      const color = series.length === 1 && coloresPorBarra?.[i] ? coloresPorBarra[i] : colorSerie(j);
      return v > 0 ? (
        <rect
          key={`${etiqueta}-${s.nombre}`}
          data-parte="barra"
          x={x0 + (banda - anchoGrupo) / 2 + anchoBarra * j + 1}
          y={base - alturaDe(v)}
          width={Math.max(1, anchoBarra - 2)}
          height={alturaDe(v)}
          rx={4}
          style={{ fill: color }}
        >
          <title>{`${s.nombre} · ${etiqueta}: ${formatoMillones(v)}`}</title>
        </rect>
      ) : null;
    });
  });

  const conLeyenda = !(series.length === 1 && coloresPorBarra);
  return (
    <MarcoGrafico
      titulo={titulo}
      descripcion={descripcion}
      unidad={unidad}
      lectura={lectura}
      vacio={vacio}
      leyenda={conLeyenda ? series.map((s, j) => ({ nombre: s.nombre, color: colorSerie(j) })) : undefined}
      tabla={{
        encabezados: [encabezadoCategoria, ...series.map((s) => s.nombre)],
        filas: etiquetas.map((e, i) => ({ encabezado: e, celdas: series.map((s) => formatoMillones(s.valores[i])) })),
      }}
    >
      <Lienzo modo={modo}>
        <EjeY maximo={maximo} />
        {barras}
        <EjeX etiquetas={etiquetas} centro={(i) => izquierda + banda * i + banda / 2} />
      </Lienzo>
    </MarcoGrafico>
  );
}
