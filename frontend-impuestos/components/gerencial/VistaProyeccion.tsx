"use client";

import { useId, useState } from "react";
import { Button } from "@flit/ui/Button";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { Placa } from "@flit/ui/Placa";
import { TARJETA_CLS, TEXTO_SECUNDARIO_CLS } from "@/components/comun/estilos";
import { SECCION_CLS, TITULO_SECCION_CLS } from "@/components/estadisticas/Figura";
import { ApiError } from "@/lib/api";
import { PARAMETROS_BASE_PROYECCION, obtenerProyeccion } from "@/lib/flota/api";
import { formatoCantidad, formatoMillones, formatoVariacion, vehiculos } from "@/lib/flota/formatoGerencial";
import type { ParametrosProyeccion, ProyeccionGerencial } from "@/lib/flota/tipos";
import { COLORES, GraficoBarras } from "./graficos";
import { ENERGIAS, Fallo, etiqueta, useCarga, useRetrasado, type VistaProps } from "./comun";
import { Cifra, HistoriaVista, LecturaClave, TARJETAS_GRID_CLS, TarjetaPregunta, textoCorte } from "./Narrativa";

/** Espera del simulador antes de recalcular en el servidor (G-8). */
const ESPERA_SIMULADOR_MS = 400;

const DETALLE_ESCENARIO: Readonly<Record<string, string>> = {
  optimista: "IPC bajo del catálogo.",
  base: "IPC medio del catálogo.",
  simulado: "Tu simulación: IPC, vehículos nuevos y compras eléctricas de los controles.",
  conservador: "IPC alto del catálogo.",
};

const COLOR_ESCENARIO: Readonly<Record<string, string>> = { optimista: COLORES.verde, base: COLORES.azul, simulado: COLORES.azul, conservador: COLORES.naranja };
const ORDEN_ESCENARIO = ["optimista", "simulado", "base", "conservador"];

const formatoIpc = (v: number) => `${v > 0 ? "+" : ""}${new Intl.NumberFormat("es-CO", { minimumFractionDigits: 1, maximumFractionDigits: 1 }).format(v)} %`;

function Control({
  etiquetaTexto,
  ayuda,
  valor,
  min,
  max,
  paso,
  texto,
  onCambio,
}: {
  etiquetaTexto: string;
  ayuda: string;
  valor: number;
  min: number;
  max: number;
  paso: number;
  texto: string;
  onCambio: (v: number) => void;
}) {
  const id = useId();
  return (
    <div className="flex flex-col gap-1.5 rounded-[9px] border border-border p-3">
      <div className="flex items-center justify-between gap-2">
        <label htmlFor={id} className="text-sm font-semibold text-flit-primary">
          {etiquetaTexto}
        </label>
        <output htmlFor={id} className="text-sm font-bold tabular-nums text-[color:var(--kit-azul-texto)]">
          {texto}
        </output>
      </div>
      <input
        id={id}
        type="range"
        min={min}
        max={max}
        step={paso}
        value={valor}
        aria-valuetext={texto}
        aria-describedby={`${id}-ayuda`}
        onChange={(e) => onCambio(Number(e.target.value))}
        className="w-full accent-[var(--flit-brand-ink)]"
      />
      <p id={`${id}-ayuda`} className={TEXTO_SECUNDARIO_CLS}>
        {ayuda}
      </p>
    </div>
  );
}

function Resultados({ p, parametros, anio }: { p: ProyeccionGerencial; parametros: ParametrosProyeccion; anio: number }) {
  const anterior = anio - 1;
  if (p.escenarios.length === 0) return <EstadoVacio nivelTitulo={3} titulo="Sin escenarios para estos filtros" mensaje="Cambia o limpia los filtros para proyectar." />;
  // Con el simulador llega SIMULADO (G-8): reemplaza al base del catálogo, como el «Base simulado» del diseño.
  const simulado = p.escenarios.find((e) => e.clave === "simulado");
  const visibles = (simulado ? p.escenarios.filter((e) => e.clave !== "base") : p.escenarios).toSorted((a, b) => ORDEN_ESCENARIO.indexOf(a.clave) - ORDEN_ESCENARIO.indexOf(b.clave));
  const base = simulado ?? p.escenarios.find((e) => e.clave === "base") ?? visibles[0];
  const optimista = p.escenarios.find((e) => e.clave === "optimista");
  const conservador = p.escenarios.find((e) => e.clave === "conservador");
  const eco = p.vehiculosAcantiladoEco ?? [];
  const energias = p.porEnergia ?? [];
  const brecha = optimista?.total != null && conservador?.total != null ? conservador.total - optimista.total : null;
  return (
    <>
      <HistoriaVista
        numero={5}
        contexto="Planeación financiera del próximo año"
        corte={textoCorte(p.fechaCorte, p.totalPlacas)}
        titulo={`¿Cuánto presupuesto necesitaremos para impuestos en ${anio}?`}
        testId="historia-proyeccion"
      >
        Con un ajuste de avalúos de <Cifra>{formatoIpc(parametros.ipc)}</Cifra>, <Cifra>{vehiculos(parametros.vehiculosNuevos)}</Cifra> nuevos y{" "}
        <Cifra>{`${formatoCantidad(parametros.porcentajeElectricos)} %`}</Cifra> de compras eléctricas, el escenario {base.nombre} para {anio} es{" "}
        <Cifra tono="accion">{formatoMillones(base.total)}</Cifra>
        {base.variacionVsCierre != null ? (
          <>
            , un <Cifra>{formatoVariacion(base.variacionVsCierre)}</Cifra> frente al cierre estimado de {anterior} (<Cifra>{formatoMillones(p.cierreActual)}</Cifra>)
          </>
        ) : null}
        .
        {eco.length > 0 ? (
          <>
            {" "}
            Ten presente que <Cifra tono="alerta">{`${vehiculos(eco.length)} ${eco.length === 1 ? "híbrido o eléctrico cumple" : "híbridos o eléctricos cumplen"}`}</Cifra> 5 años y{" "}
            {eco.length === 1 ? "pierde" : "pierden"} el beneficio eco.
          </>
        ) : null}
      </HistoriaVista>
      <InlineAlert tone="warning" vivo={false}>
        Estimación, no es una liquidación
      </InlineAlert>
      {p.placasSinDatoServicio ? <p className={TEXTO_SECUNDARIO_CLS}>{`${vehiculos(p.placasSinDatoServicio)} sin dato de servicio entran en la proyección.`}</p> : null}
      <div className={TARJETAS_GRID_CLS}>
        {visibles.map((e) => (
          <TarjetaPregunta
            key={e.clave + e.nombre}
            pregunta={`Escenario ${e.nombre}`}
            cifra={formatoMillones(e.total)}
            tono={e.clave === "base" ? "accion" : "normal"}
            badge={e.variacionVsCierre != null ? { label: `${formatoVariacion(e.variacionVsCierre)} vs cierre ${anterior}`, tone: e.variacionVsCierre <= 0 ? "success" : "warning" } : undefined}
          >
            <span>{`${DETALLE_ESCENARIO[e.clave] ?? ""} Sin descuento por pronto pago (no hay calendario de descuentos).`}</span>
          </TarjetaPregunta>
        ))}
      </div>
      <div className="grid gap-4 lg:grid-cols-2">
        <GraficoBarras
          titulo={`Cierre estimado ${anterior} vs escenarios ${anio}`}
          descripcion={`Cierre estimado de este año frente a los tres escenarios de ${anio}.`}
          etiquetas={[`Cierre estimado ${anterior}`, ...visibles.map((e) => `${anio} · ${e.nombre}`)]}
          series={[{ nombre: "Millones COP", valores: [p.cierreActual ?? null, ...visibles.map((e) => e.total)] }]}
          coloresPorBarra={[COLORES.gris, ...visibles.map((e) => COLOR_ESCENARIO[e.clave] ?? COLORES.azul)]}
          lectura={
            <LecturaClave etiqueta="Conclusión presupuestal:">
              {brecha !== null ? (
                <>
                  Entre el escenario {optimista?.nombre} y el {conservador?.nombre} hay <Cifra>{formatoMillones(brecha)}</Cifra> de diferencia en el presupuesto de {anio}.
                </>
              ) : (
                `Compara el cierre de ${anterior} con cada escenario antes de presentar el presupuesto.`
              )}
            </LecturaClave>
          }
        />
        <GraficoBarras
          titulo={`Impacto ${anio} por tecnología`}
          descripcion="Gasto actual frente al proyectado por tecnología, con la depreciación y los vehículos eco que pierden el beneficio."
          encabezadoCategoria="Tecnología"
          etiquetas={energias.map((x) => etiqueta(ENERGIAS, x.energia) ?? x.energia)}
          series={[
            { nombre: `Actual ${anterior}`, color: COLORES.tinta, valores: energias.map((x) => x.actual) },
            { nombre: `Proyectado ${anio}`, color: COLORES.azul, valores: energias.map((x) => x.proyectado) },
          ]}
          lectura={
            <LecturaClave etiqueta="Punto de atención:" alerta>
              No basta aplicar el IPC parejo: hay <Cifra>{vehiculos(eco.length)}</Cifra> eco que aumentan su impuesto al vencer el beneficio de 5 años.
              {p.ahorroBeneficios != null ? ` Los beneficios vigentes ahorran ${formatoMillones(p.ahorroBeneficios)} en la proyección.` : ""}
            </LecturaClave>
          }
        />
      </div>
      <section aria-labelledby="acantilado-eco" className={SECCION_CLS}>
        <h3 id="acantilado-eco" className={TITULO_SECCION_CLS}>
          Vehículos eco que cumplen 5 años
        </h3>
        {eco.length === 0 ? (
          <p className={TEXTO_SECUNDARIO_CLS}>Ningún vehículo híbrido o eléctrico pierde el beneficio en este filtro.</p>
        ) : (
          <ul aria-label="Vehículos eco que cumplen 5 años" className="m-0 flex list-none flex-wrap gap-3 p-0">
            {eco.map((v) => (
              <li key={v.placa} className="flex flex-col items-start gap-0.5">
                <Placa placa={v.placa} />
                <span className={TEXTO_SECUNDARIO_CLS}>{[etiqueta(ENERGIAS, v.energia), v.departamento].filter(Boolean).join(" · ")}</span>
              </li>
            ))}
          </ul>
        )}
      </section>
    </>
  );
}

/**
 * Vista 5 · Proyección (G3, D-5, D-10, G-3, G-8): simulador con IPC (−4 a 12), vehículos nuevos (0 a 100) y % de compras
 * eléctricas (0 a 100) que recalcula en el servidor tras una espera corta, con los filtros de la pantalla; tarjetas por
 * escenario con la variación frente al cierre del año, barras de escenarios y por tecnología, y la lista de vehículos eco
 * que pierden el beneficio. La «disciplina de pronto pago» del diseño no aplica (D3=c, sin calendario).
 */
export function VistaProyeccion({ anio, filtros, empresa }: VistaProps & { anio: number }) {
  const [parametros, setParametros] = useState<ParametrosProyeccion>(PARAMETROS_BASE_PROYECCION);
  const enviados = useRetrasado(parametros, ESPERA_SIMULADOR_MS);
  const [carga, recargar] = useCarga(JSON.stringify([anio, filtros, empresa, enviados]), (signal) => obtenerProyeccion(anio, filtros, enviados, { empresa, signal }));
  const [ultimo, setUltimo] = useState<{ p: ProyeccionGerencial; parametros: ParametrosProyeccion } | null>(null);
  if (carga.tipo === "listo" && ultimo?.p !== carga.dato) setUltimo({ p: carga.dato, parametros: enviados });

  if (!ultimo) {
    if (carga.tipo === "error") {
      if (carga.error instanceof ApiError && carga.error.status === 409)
        return (
          <InlineAlert tone="info" vivo={false}>
            {`La proyección estará disponible cuando se valide el catálogo ${anio}`}
          </InlineAlert>
        );
      return <Fallo error={carga.error} onReintentar={recargar} />;
    }
    return <VehicleLoader label="Calculando la proyección…" />;
  }

  const cambiar = (parcial: Partial<ParametrosProyeccion>) => setParametros((p) => ({ ...p, ...parcial }));
  return (
    <div className="flex flex-col gap-4">
      <section aria-labelledby="simulador-proyeccion" className={`${TARJETA_CLS} flex flex-col gap-3`}>
        <div className="flex flex-wrap items-start justify-between gap-3">
          <div className="flex flex-col gap-0.5">
            <h3 id="simulador-proyeccion" className={TITULO_SECCION_CLS}>
              {`Simulador de escenarios ${anio}`}
            </h3>
            <p className={TEXTO_SECUNDARIO_CLS}>Mueve los controles para ver cómo cambia el presupuesto del próximo año según la inflación y las compras nuevas.</p>
          </div>
          <Button variant="secondary" size="sm" onClick={() => setParametros(PARAMETROS_BASE_PROYECCION)}>
            Restaurar escenario base
          </Button>
        </div>
        <div className="grid gap-3 md:grid-cols-3">
          <Control
            etiquetaTexto="Ajuste IPC / tablas de avalúo"
            ayuda={`Incremento estimado de las tablas de avalúo para ${anio}.`}
            valor={parametros.ipc}
            min={-4}
            max={12}
            paso={0.5}
            texto={formatoIpc(parametros.ipc)}
            onCambio={(ipc) => cambiar({ ipc })}
          />
          <Control
            etiquetaTexto={`Vehículos nuevos en ${anio}`}
            ayuda="Expansión o renovación esperada de la flota."
            valor={parametros.vehiculosNuevos}
            min={0}
            max={100}
            paso={5}
            texto={`${formatoCantidad(parametros.vehiculosNuevos)} unid.`}
            onCambio={(vehiculosNuevos) => cambiar({ vehiculosNuevos })}
          />
          <Control
            etiquetaTexto="% de compras eléctricas"
            ayuda="Proporción de vehículos nuevos con el tope legal del 1 %."
            valor={parametros.porcentajeElectricos}
            min={0}
            max={100}
            paso={10}
            texto={`${formatoCantidad(parametros.porcentajeElectricos)} %`}
            onCambio={(porcentajeElectricos) => cambiar({ porcentajeElectricos })}
          />
        </div>
        <p aria-live="polite" aria-atomic="true" className={TEXTO_SECUNDARIO_CLS}>
          {carga.tipo === "cargando" ? "Recalculando…" : " "}
        </p>
      </section>
      {carga.tipo === "error" ? <Fallo error={carga.error} onReintentar={recargar} /> : null}
      <Resultados p={ultimo.p} parametros={ultimo.parametros} anio={anio} />
    </div>
  );
}
