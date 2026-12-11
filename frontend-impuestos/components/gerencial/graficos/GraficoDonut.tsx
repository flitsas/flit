import { formatoCantidad, formatoPorcentaje } from "@/lib/flota/formatoGerencial";
import { Lienzo, MarcoGrafico, type PropsComunes } from "./comun";

const RADIO = 70;
const CIRCUNFERENCIA = 2 * Math.PI * RADIO;

/**
 * Donut de conteos (estado de cumplimiento de la flota). El total va en el centro; cada segmento lleva su conteo y su
 * porcentaje con 1 decimal en la leyenda y en «Ver datos». Un segmento en 0 no pinta arco pero sigue en la tabla.
 *
 * Uso: <GraficoDonut titulo="Estado" segmentos={[{ nombre: "Pagada", color: COLORES.verde, valor: 10 }]} />
 */
export function GraficoDonut({
  titulo,
  descripcion,
  unidad = "Número de vehículos",
  lectura,
  segmentos,
  rotuloTotal = "Vehículos",
  encabezadoCategoria = "Estado",
}: PropsComunes & { segmentos: Array<{ nombre: string; color: string; valor: number | null }>; rotuloTotal?: string; encabezadoCategoria?: string }) {
  const total = segmentos.reduce((t, s) => t + (s.valor ?? 0), 0);
  const pct = (v: number | null) => (total > 0 && v !== null ? (v / total) * 100 : null);
  const largos = segmentos.map((s) => (total > 0 ? ((s.valor ?? 0) / total) * CIRCUNFERENCIA : 0));
  const inicios = largos.map((_, i) => largos.slice(0, i).reduce((t, l) => t + l, 0));
  const arcos = segmentos.map((s, i) => {
    const largo = largos[i];
    return (
      largo > 0 ? (
        <circle
          key={s.nombre}
          data-parte="segmento"
          cx={100}
          cy={100}
          r={RADIO}
          fill="none"
          style={{ stroke: s.color }}
          strokeWidth={26}
          strokeDasharray={`${largo} ${CIRCUNFERENCIA - largo}`}
          strokeDashoffset={-inicios[i]}
          transform="rotate(-90 100 100)"
        >
          <title>{`${s.nombre}: ${formatoCantidad(s.valor)}`}</title>
        </circle>
      ) : null
    );
  });
  return (
    <MarcoGrafico
      titulo={titulo}
      descripcion={descripcion}
      unidad={unidad}
      lectura={lectura}
      vacio={total === 0}
      leyenda={segmentos.map((s) => ({ nombre: s.nombre, color: s.color, texto: `${s.nombre} · ${formatoCantidad(s.valor)} (${formatoPorcentaje(pct(s.valor))})` }))}
      tabla={{
        encabezados: [encabezadoCategoria, "Cantidad", "Porcentaje"],
        filas: segmentos.map((s) => ({ encabezado: s.nombre, celdas: [formatoCantidad(s.valor), formatoPorcentaje(pct(s.valor))] })),
      }}
    >
      <div className="mx-auto w-full max-w-56">
        <Lienzo modo="donut" ancho={200} alto={200}>
          <circle cx={100} cy={100} r={RADIO} fill="none" style={{ stroke: "var(--kit-fondo)" }} strokeWidth={26} />
          {arcos}
          <text x={100} y={98} textAnchor="middle" fontSize={26} fontWeight={700} style={{ fill: "var(--di-text-primary)" }}>
            {formatoCantidad(total)}
          </text>
          <text x={100} y={120} textAnchor="middle" fontSize={12} style={{ fill: "var(--di-text-secondary)" }}>
            {rotuloTotal}
          </text>
        </Lienzo>
      </div>
    </MarcoGrafico>
  );
}
