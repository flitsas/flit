"use client";

import type { ReactNode } from "react";
import { VehicleLoader } from "@flit/ui/Loader";
import { CELDA_TABLA_CLS, FILA_TABLA_CLS, TEXTO_SECUNDARIO_CLS } from "@/components/comun/estilos";
import { SECCION_CLS, TITULO_SECCION_CLS } from "@/components/estadisticas/Figura";
import { obtenerComposicion } from "@/lib/flota/api";
import { formatoCantidad, formatoMillones, formatoPorcentaje, vehiculos } from "@/lib/flota/formatoGerencial";
import type { GrupoComposicion, SegmentoServicioEnergia } from "@/lib/flota/tipos";
import { formatoMonto } from "@/lib/estadisticas/formato";
import { COLORES, GraficoBarrasLinea } from "./graficos";
import { ENERGIAS, Fallo, SERVICIOS, Tabla, etiqueta, monto, useCarga, type VistaProps } from "./comun";
import { Cifra, HistoriaVista, LecturaClave, textoCorte } from "./Narrativa";

export const NO_DISPONIBLE_AMBIENTE = "No disponible en este ambiente";

const COLOR_GRUPO: Readonly<Record<string, string>> = {
  COMBUSTION: COLORES.tinta,
  HIBRIDO: COLORES.azul,
  ELECTRICO: COLORES.verde,
  PARTICULAR: COLORES.tinta,
  PUBLICO: COLORES.azul,
  OFICIAL: COLORES.turquesa,
};

function NoDisponible({ titulo }: { titulo: string }) {
  return (
    <section aria-label={titulo} className={SECCION_CLS}>
      <h3 className={TITULO_SECCION_CLS}>{titulo}</h3>
      <p className={TEXTO_SECUNDARIO_CLS}>{NO_DISPONIBLE_AMBIENTE}</p>
    </section>
  );
}

/** Barras (total liquidado) con línea (promedio por vehículo gravado) de un grupo de la composición. */
function Grupo({ titulo, descripcion, grupos, lectura }: { titulo: string; descripcion: string; grupos: GrupoComposicion[] | null; lectura?: ReactNode }) {
  if (grupos === null) return <NoDisponible titulo={titulo} />;
  return (
    <GraficoBarrasLinea
      titulo={titulo}
      descripcion={descripcion}
      encabezadoCategoria="Grupo"
      etiquetas={grupos.map((g) => g.etiqueta)}
      barras={{ nombre: "Total liquidado", valores: grupos.map((g) => g.total), colores: grupos.map((g) => COLOR_GRUPO[g.clave ?? ""] ?? COLORES.gris) }}
      linea={{ nombre: "Promedio por vehículo", valores: grupos.map((g) => g.promedioPorVehiculo ?? null), color: COLORES.turquesa, unidad: "millones" }}
      lectura={lectura}
    />
  );
}

function Segmentos({ filas }: { filas: SegmentoServicioEnergia[] | null }) {
  const titulo = "Costo tributario promedio por segmento";
  if (filas === null) return <NoDisponible titulo={titulo} />;
  const ordenadas = [...filas].sort((a, b) => (b.total ?? -1) - (a.total ?? -1));
  return (
    <section aria-label={titulo} className={SECCION_CLS}>
      <h3 className={TITULO_SECCION_CLS}>{titulo}</h3>
      <p className={TEXTO_SECUNDARIO_CLS}>Cuánto cuesta en impuestos al año cada perfil de vehículo (servicio y energía).</p>
      {ordenadas.length === 0 ? (
        <p className={TEXTO_SECUNDARIO_CLS}>Sin placas en este filtro.</p>
      ) : (
        <Tabla
          titulo={titulo}
          columnas={["Segmento", "Vehículos", "Avalúo promedio", "Impuesto promedio", "Total liquidado"]}
          derecha={["Vehículos", "Avalúo promedio", "Impuesto promedio", "Total liquidado"]}
          minimo="min-w-[560px]"
        >
          {ordenadas.map((s) => (
            <tr key={`${s.servicio}-${s.energia}`} className={FILA_TABLA_CLS}>
              <th scope="row" className={`${CELDA_TABLA_CLS} text-left font-semibold`}>
                {`${etiqueta(SERVICIOS, s.servicio)} · ${etiqueta(ENERGIAS, s.energia)}`}
              </th>
              <td className={`${CELDA_TABLA_CLS} text-right tabular-nums`}>{formatoCantidad(s.placas)}</td>
              <td className={`${CELDA_TABLA_CLS} text-right`}>{monto(s.avaluoPromedio)}</td>
              <td className={`${CELDA_TABLA_CLS} text-right`}>{monto(s.impuestoPromedio)}</td>
              <td className={`${CELDA_TABLA_CLS} text-right font-semibold`}>{monto(s.total)}</td>
            </tr>
          ))}
        </Tabla>
      )}
    </section>
  );
}

/**
 * Vista 3 · Composición de flota (F9, D-12, G-6): barras con línea de promedio por vehículo por energía, antigüedad
 * (0-2, 3, 4 y 5+) y servicio, y la tabla de costo promedio por segmento. Energía, antigüedad y segmento dependen de G-12
 * (`atributosFlota`).
 */
export function VistaComposicion({ filtros, empresa, atributosFlota }: VistaProps & { atributosFlota: boolean }) {
  const [carga, recargar] = useCarga(JSON.stringify([filtros, empresa]), (signal) => obtenerComposicion(filtros, { empresa, signal }));
  if (carga.tipo === "cargando") return <VehicleLoader label="Cargando la composición de la flota…" />;
  if (carga.tipo === "error") return <Fallo error={carga.error} onReintentar={recargar} />;
  const c = carga.dato;
  const porEnergia = atributosFlota ? c.porEnergia : null;
  const porAntiguedad = atributosFlota ? c.porAntiguedad : null;
  const matriz = atributosFlota ? (c.matrizServicioEnergia ?? null) : null;
  const total = c.totalPlacas ?? c.porServicio.reduce((t, g) => t + g.placas, 0);
  const conGravadas = c.porServicio.filter((g) => typeof g.placasGravadas === "number");
  const gravadas = conGravadas.length > 0 ? conGravadas.reduce((t, g) => t + (g.placasGravadas ?? 0), 0) : null;
  const promedio = (clave: string) => porEnergia?.find((g) => g.clave === clave)?.promedioPorVehiculo ?? null;
  const [electrico, combustion] = [promedio("ELECTRICO"), promedio("COMBUSTION")];
  const mayorEdad = porAntiguedad && porAntiguedad.length > 0 ? [...porAntiguedad].sort((a, b) => (b.total ?? -1) - (a.total ?? -1))[0] : null;

  return (
    <div className="flex flex-col gap-4">
      <HistoriaVista
        numero={3}
        contexto="Radiografía de la flota"
        corte={textoCorte(c.fechaCorte, total, c.porDepartamento.length || null)}
        titulo="¿Cómo se comportan los impuestos según tipología, energía y antigüedad?"
        testId="historia-composicion"
      >
        De los <Cifra>{vehiculos(total)}</Cifra> analizados{gravadas !== null ? <>, <Cifra>{formatoCantidad(gravadas)}</Cifra> generan impuesto vehicular</> : null}.
        {electrico !== null && combustion !== null ? (
          <>
            {" "}
            Un vehículo eléctrico paga en promedio <Cifra tono="accion">{formatoMonto(electrico)}</Cifra> al año frente a <Cifra>{formatoMonto(combustion)}</Cifra> de uno de combustión
            {combustion > 0 ? (
              <>
                {" "}
                (un <Cifra>{formatoPorcentaje((1 - electrico / combustion) * 100)}</Cifra> menos)
              </>
            ) : null}
            .
          </>
        ) : null}
      </HistoriaVista>

      <div className="grid gap-4 lg:grid-cols-2">
        <Grupo
          titulo="Combustión vs híbridos vs eléctricos"
          descripcion="Total liquidado (barras) e impuesto promedio por vehículo (línea): el beneficio tributario real de electrificar la flota."
          grupos={porEnergia}
          lectura={<LecturaClave>Por la Ley 1964 de 2019 (tope del 1 %) y los incentivos departamentales, un vehículo eléctrico reduce el impuesto anual frente a uno de combustión.</LecturaClave>}
        />
        <Grupo
          titulo="Comportamiento por antigüedad del vehículo"
          descripcion="Vehículos de 0 a 2, 3, 4 y 5 o más años: cuánto pesan en el gasto anual conforme se deprecia su avalúo."
          grupos={porAntiguedad}
          lectura={
            mayorEdad ? (
              <LecturaClave>
                <Cifra>{mayorEdad.etiqueta}</Cifra> concentra <Cifra>{formatoMillones(mayorEdad.total)}</Cifra>. Los vehículos más nuevos tienen avalúos más altos; desde el año 5
                termina el beneficio eco donde se otorga.
              </LecturaClave>
            ) : undefined
          }
        />
      </div>
      <div className="grid gap-4 lg:grid-cols-2">
        <Grupo
          titulo="Distribución por tipo de servicio"
          descripcion="Particular, público y oficial: total liquidado e impuesto promedio por vehículo gravado."
          grupos={c.porServicio}
        />
        <Segmentos filas={matriz} />
      </div>
    </div>
  );
}
