"use client";

import { useId, useState } from "react";
import { Button } from "@flit/ui/Button";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { CAMPO_CLS, CELDA_TABLA_CLS, ERROR_CLS, ETIQUETA_CLS, FILA_TABLA_CLS, TARJETA_CLS, TEXTO_SECUNDARIO_CLS } from "@/components/comun/estilos";
import { SECCION_CLS, TITULO_SECCION_CLS } from "@/components/estadisticas/Figura";
import { mensajeErrorFijo } from "@/lib/errores";
import { guardarPresupuesto, obtenerKpis } from "@/lib/flota/api";
import { formatoCantidad, formatoMillones, formatoPorcentaje, rotuloMes, vehiculos } from "@/lib/flota/formatoGerencial";
import type { Kpi, KpisGerencial } from "@/lib/flota/tipos";
import { COLORES, GraficoBarras, GraficoDonut, GraficoLinea } from "./graficos";
import { ENERGIAS, ESTADOS_PAGO, Fallo, Tabla, etiqueta, monto, useCarga, type VistaProps } from "./comun";
import { Cifra, HistoriaVista, LecturaClave, TARJETAS_GRID_CLS, TarjetaPregunta, textoCorte } from "./Narrativa";

const COLOR_ESTADO: Readonly<Record<string, string>> = {
  PAGADA_CON_DESCUENTO: COLORES.verde,
  PAGADA: COLORES.azul,
  PAGADA_CON_MORA: COLORES.naranja,
  PENDIENTE_EN_VENTANA: COLORES.amarillo,
  PENDIENTE: COLORES.turquesa,
  SIN_OBLIGACION: COLORES.tinta,
  SIN_LIQUIDAR: COLORES.gris,
  DEUDA_SIN_CUANTIFICAR: COLORES.naranja,
  INDETERMINADA: "var(--serie-gris-claro)",
};

/** «70,0 % informado o registrado · 30,0 % inferido» (D1): de dónde salió la cifra. */
function Mezcla({ kpi }: { kpi: Kpi | undefined }) {
  if (!kpi || (kpi.porcentajeInformado === null && kpi.porcentajeInferido === null)) return null;
  return (
    <>
      <span>{`${formatoPorcentaje(kpi.porcentajeInformado ?? 0)} informado o registrado · ${formatoPorcentaje(kpi.porcentajeInferido ?? 0)} inferido`}</span>
      {kpi.vigenciasSinDato > 0 ? <span>{`${formatoCantidad(kpi.vigenciasSinDato)} vigencias sin dato`}</span> : null}
    </>
  );
}

function Tarjetas({ k }: { k: KpisGerencial }) {
  const kpi = (codigo: string) => k.kpis.find((x) => x.clave === codigo);
  const c = k.cascada;
  const e = k.ejecucion;
  const enMeta = e?.porcentaje != null && e.porcentaje <= 100;
  const costo = kpi("COSTO_PROMEDIO_VEHICULO");
  return (
    <div className={TARJETAS_GRID_CLS}>
      <TarjetaPregunta
        pregunta="¿Cuánto hemos pagado vs lo presupuestado?"
        cifra={formatoMillones(c.pagado)}
        tono="accion"
        badge={k.presupuesto !== null && e?.porcentaje != null ? { label: enMeta ? "En meta" : "Sobregiro", tone: enMeta ? "success" : "danger" } : undefined}
        progreso={
          k.presupuesto !== null && e?.porcentaje != null
            ? { etiqueta: "Ejecución del presupuesto", valor: Math.min(100, Math.round(e.porcentaje * 10) / 10), maximo: 100, texto: `${formatoPorcentaje(e.porcentaje)} del presupuesto comprometido` }
            : undefined
        }
      >
        {k.presupuesto === null ? (
          <span>{`Sin presupuesto para ${k.anio}.`}</span>
        ) : (
          <span>
            Presupuesto asignado: <Cifra>{formatoMillones(e?.presupuesto ?? k.presupuesto)}</Cifra>.
            {e?.comprometido != null ? (
              <>
                {" "}
                Sumando lo pendiente, el cierre proyectado es <Cifra>{formatoMillones(e.comprometido)}</Cifra>
                {e.holgura != null ? ` (${e.holgura >= 0 ? `holgura de ${formatoMillones(e.holgura)}` : `exceso de ${formatoMillones(-e.holgura)}`})` : ""}.
              </>
            ) : null}
          </span>
        )}
        {c.presupuestoProrrateado ? <span>Presupuesto prorrateado por los vehículos del filtro.</span> : null}
        {c.companiasSinPresupuesto ? <span>{`${formatoCantidad(c.companiasSinPresupuesto)} compañías sin presupuesto no entran en la ejecución.`}</span> : null}
        <Mezcla kpi={kpi("EJECUCION_PRESUPUESTAL")} />
      </TarjetaPregunta>

      <TarjetaPregunta pregunta="¿Cuánto descuento hemos capturado?" cifra={formatoMillones(c.descuentoCapturado)} tono="accion" badge={{ label: "Informado por el portal", tone: "info" }}>
        <span>{c.descuentoDisponible !== null ? `${formatoMillones(c.descuentoDisponible)} disponibles en recibos abiertos, según el portal.` : "Descuento disponible: Sin dato."}</span>
        <Mezcla kpi={kpi("DESCUENTO_INFORMADO")} />
      </TarjetaPregunta>

      <TarjetaPregunta
        pregunta="¿Qué parte de la flota está a paz y salvo?"
        cifra={formatoCantidad(k.cobertura?.cubiertas)}
        complemento={k.cobertura?.activas != null ? `de ${formatoCantidad(k.cobertura.activas)}` : undefined}
        badge={k.cobertura?.porcentaje != null ? { label: formatoPorcentaje(k.cobertura.porcentaje), tone: "success" } : undefined}
        progreso={
          k.cobertura?.cubiertas != null && k.cobertura.activas != null
            ? { etiqueta: "Vehículos a paz y salvo", valor: k.cobertura.cubiertas, maximo: k.cobertura.activas, texto: `${formatoCantidad(k.cobertura.cubiertas)} de ${formatoCantidad(k.cobertura.activas)}` }
            : undefined
        }
      >
        <span>Pagadas, exentas verificadas o sin deuda en la última ejecución exitosa. Una placa sin liquidar no cuenta.</span>
        {k.cobertura?.cubiertas != null && k.cobertura.activas != null ? (
          <span>
            Quedan <Cifra>{vehiculos(k.cobertura.activas - k.cobertura.cubiertas)}</Cifra> por regularizar.
          </span>
        ) : null}
        <Mezcla kpi={kpi("COBERTURA_FLOTA")} />
      </TarjetaPregunta>

      <TarjetaPregunta
        pregunta="¿Cuánto hemos pagado por mora?"
        cifra={formatoMillones(c.moraRealizada)}
        tono="alerta"
        badge={c.moraRealizada ? { label: "Fuga financiera", tone: "warning" } : undefined}
      >
        <span>Sanción e intereses ya pagados.</span>
        <span>{c.moraEnCurso !== null ? `Hay ${formatoMillones(c.moraEnCurso)} de mora en curso en recibos abiertos.` : "Mora en curso: Sin dato."}</span>
        <Mezcla kpi={kpi("SOBRECOSTO_MORA")} />
      </TarjetaPregunta>

      <TarjetaPregunta
        pregunta="¿Qué recibos están por vencer?"
        cifra={vehiculos(k.riesgoInminente?.placas)}
        tono={k.riesgoInminente?.placas ? "alerta" : "normal"}
        badge={k.riesgoInminente?.placas ? { label: "Acción requerida", tone: "warning" } : undefined}
      >
        <span>{`Total a pagar: ${formatoMillones(k.riesgoInminente?.total)}.`}</span>
        {k.riesgoInminente?.descuento ? <span>{`El portal informa ${formatoMillones(k.riesgoInminente.descuento)} de descuento en esos recibos.`}</span> : null}
        <Mezcla kpi={kpi("RIESGO_INMINENTE")} />
      </TarjetaPregunta>

      <TarjetaPregunta pregunta="¿Cuánto cuesta en promedio cada vehículo?" cifra={formatoMillones(k.costoPromedio)}>
        <span>Impuesto pleno por vehículo gravado; los que no tienen dato no cuentan.</span>
        {k.costoPromedioPorEnergia.length > 0 ? (
          <span>{k.costoPromedioPorEnergia.map((g) => `${etiqueta(ENERGIAS, g.grupo)}: ${formatoMillones(g.promedio)}`).join(" · ")}</span>
        ) : null}
        <Mezcla kpi={costo} />
      </TarjetaPregunta>

      <TarjetaPregunta
        pregunta="¿Cuánta deuda no se puede cuantificar?"
        cifra={k.deudaSinCuantificar?.vigencias != null ? `${formatoCantidad(k.deudaSinCuantificar.vigencias)} vigencias` : formatoCantidad(null)}
        tono={k.deudaSinCuantificar?.vigencias ? "alerta" : "normal"}
      >
        <span>
          {k.deudaSinCuantificar?.placas != null
            ? `En ${vehiculos(k.deudaSinCuantificar.placas)}: el portal reporta deuda sin valor, que no entra en los montos.`
            : "El portal reporta deuda sin valor, que no entra en los montos."}
        </span>
      </TarjetaPregunta>
    </div>
  );
}

/** Editar presupuesto (D2) con impuestos.gerencial.presupuesto.editar. */
function EditorPresupuesto({ anio, empresa, alGuardar }: { anio: number; empresa: string | null; alGuardar: () => void }) {
  const id = useId();
  const [editando, setEditando] = useState(false);
  const [valor, setValor] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [guardando, setGuardando] = useState(false);

  async function guardar() {
    const n = Number(valor);
    if (!valor.trim() || !Number.isFinite(n) || n <= 0) return setError("El presupuesto debe ser mayor que cero");
    setError(null);
    setGuardando(true);
    try {
      await guardarPresupuesto(anio, n, empresa);
      setEditando(false);
      alGuardar();
    } catch (e) {
      setError(mensajeErrorFijo(e, "No se guardó el presupuesto. Intenta de nuevo.", { PRESUPUESTO_INVALIDO: "El presupuesto debe ser mayor que cero" }));
    } finally {
      setGuardando(false);
    }
  }

  if (!editando)
    return (
      <Button variant="secondary" size="sm" onClick={() => setEditando(true)}>
        Editar presupuesto
      </Button>
    );
  return (
    <div className="flex flex-wrap items-end gap-2">
      <div className="flex flex-col gap-1">
        <label htmlFor={`${id}-presupuesto`} className={ETIQUETA_CLS}>
          {`Presupuesto ${anio}`}
        </label>
        <input
          id={`${id}-presupuesto`}
          type="number"
          inputMode="numeric"
          min={1}
          value={valor}
          onChange={(e) => setValor(e.target.value)}
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? `${id}-error` : undefined}
          className={`${CAMPO_CLS} w-56 tabular-nums`}
        />
      </div>
      <Button size="sm" onClick={() => void guardar()} cargando={guardando}>
        Guardar presupuesto
      </Button>
      <Button variant="ghost" size="sm" onClick={() => setEditando(false)} disabled={guardando}>
        Cancelar
      </Button>
      {error ? (
        <p id={`${id}-error`} role="alert" className={`${ERROR_CLS} w-full`}>
          {error}
        </p>
      ) : null}
    </div>
  );
}

/**
 * Vista 1 · Resumen y presupuesto (F7, D-1, D-4, D-6, D-7, D-8, D-15): historia con cifras dinámicas, tarjetas-pregunta,
 * puente financiero (presupuesto → liquidado pleno → liquidado con descuento informado → pagado → pendiente), serie
 * acumulada, donut de estados y tabla por departamento ordenada por monto.
 */
export function VistaResumen({ filtros, empresa, puedeEditarPresupuesto }: VistaProps & { puedeEditarPresupuesto: boolean }) {
  const [carga, recargar] = useCarga(JSON.stringify([filtros, empresa]), (signal) => obtenerKpis(filtros, { empresa, signal }));

  if (carga.tipo === "cargando") return <VehicleLoader label="Calculando el resumen…" />;
  if (carga.tipo === "error") return <Fallo error={carga.error} onReintentar={recargar} />;
  const k = carga.dato;
  if (k.totalPlacas === 0) return <EstadoVacio nivelTitulo={3} titulo="Sin vehículos para estos filtros" mensaje="Cambia o limpia los filtros para ver el resumen." />;
  const c = k.cascada;
  const presupuesto = k.ejecucion?.presupuesto ?? k.presupuesto;
  const puente: Array<[string, number | null, string]> = [
    ...(k.presupuesto !== null ? ([["Presupuesto", presupuesto, COLORES.gris]] as Array<[string, number | null, string]>) : []),
    ["Liquidado pleno", c.liquidadoPleno, COLORES.tinta],
    ["Liquidado con descuento informado", c.liquidado, COLORES.verde],
    ["Pagado", c.pagado, COLORES.azul],
    ["Pendiente", c.pendiente, COLORES.naranja],
  ];
  const ultimo = k.serieMensual.at(-1);
  const cierre = ultimo?.pagadoAcum != null && ultimo.liquidadoPlenoAcum ? (ultimo.pagadoAcum / ultimo.liquidadoPlenoAcum) * 100 : null;
  const departamentos = [...k.porDepartamento].sort((a, b) => (b.liquidadoPleno ?? -1) - (a.liquidadoPleno ?? -1));
  const cob = k.cobertura;

  return (
    <div className="flex flex-col gap-4">
      <HistoriaVista
        numero={1}
        contexto="Lectura ejecutiva para gerencia"
        corte={textoCorte(k.fechaCorte, k.totalPlacas, k.porDepartamento.length || null)}
        titulo={`¿Cómo vamos frente al presupuesto de impuestos vehiculares ${k.anio}?`}
        testId="historia-resumen"
      >
        Estás analizando <Cifra>{vehiculos(k.totalPlacas)}</Cifra>
        {k.presupuesto !== null ? (
          <>
            {` con un presupuesto${c.presupuestoProrrateado ? " proporcional" : ""} de `}
            <Cifra>{formatoMillones(presupuesto)}</Cifra>
          </>
        ) : null}
        .{" "}
        {cob?.porcentaje != null ? (
          <>
            A la fecha, el <Cifra>{formatoPorcentaje(cob.porcentaje)}</Cifra> de la flota ({vehiculos(cob.cubiertas)}) está a paz y salvo, con un desembolso real de{" "}
            <Cifra tono="accion">{formatoMillones(c.pagado)}</Cifra>.{" "}
          </>
        ) : (
          <>
            El desembolso real es de <Cifra tono="accion">{formatoMillones(c.pagado)}</Cifra>.{" "}
          </>
        )}
        El portal informa <Cifra tono="accion">{formatoMillones(c.descuentoCapturado)}</Cifra> de descuento capturado en pagos y <Cifra>{formatoMillones(c.descuentoDisponible)}</Cifra>{" "}
        disponibles en recibos abiertos.
        {c.moraRealizada ? (
          <>
            {" "}
            Se pagaron <Cifra tono="alerta">{formatoMillones(c.moraRealizada)}</Cifra> por mora.
          </>
        ) : null}
      </HistoriaVista>

      {k.presupuesto === null ? (
        <InlineAlert tone="info" vivo={false}>
          {`Define el presupuesto ${filtros.anio} para ver la ejecución`}
        </InlineAlert>
      ) : null}

      <Tarjetas k={k} />

      {puedeEditarPresupuesto ? (
        <div className={`${TARJETA_CLS} flex flex-wrap items-center justify-between gap-3`}>
          <p className={TEXTO_SECUNDARIO_CLS}>{`Presupuesto ${filtros.anio}: ${formatoMillones(k.presupuesto)}`}</p>
          <EditorPresupuesto anio={filtros.anio} empresa={empresa} alGuardar={recargar} />
        </div>
      ) : null}

      <div className="flex flex-col gap-1">
        <h3 className={TITULO_SECCION_CLS}>Comparativo de dinero y ritmo de ejecución</h3>
        <p className={TEXTO_SECUNDARIO_CLS}>A la izquierda, lo presupuestado frente a lo liquidado y lo pagado. A la derecha, cómo se cierra esa brecha mes a mes.</p>
      </div>
      <div className="grid gap-4 lg:grid-cols-2">
        <GraficoBarras
          titulo="Del presupuesto al pago real (puente financiero)"
          descripcion="Presupuesto aprobado, impuesto pleno liquidado, liquidación con el descuento informado por el portal, lo pagado y el saldo pendiente."
          etiquetas={puente.map(([n]) => n)}
          series={[{ nombre: "Millones COP", valores: puente.map(([, v]) => v) }]}
          coloresPorBarra={puente.map(([, , color]) => color)}
          lectura={
            <LecturaClave>
              Si toda la flota seleccionada se pagara al impuesto pleno costaría <Cifra>{formatoMillones(c.liquidadoPleno)}</Cifra>; con el descuento informado por el portal la
              liquidación es de <Cifra>{formatoMillones(c.liquidado)}</Cifra>.
            </LecturaClave>
          }
        />
        <GraficoLinea
          titulo="Liquidado pleno vs pagado real (acumulado)"
          descripcion="Impuesto pleno liquidado y dinero efectivamente pagado, acumulados por mes de pago."
          etiquetas={k.serieMensual.map((p) => rotuloMes(p.mes))}
          series={[
            { nombre: "Liquidado pleno acumulado", color: COLORES.tinta, valores: k.serieMensual.map((p) => p.liquidadoPlenoAcum) },
            { nombre: "Pagado real acumulado", color: COLORES.azul, valores: k.serieMensual.map((p) => p.pagadoAcum) },
          ]}
          lectura={
            <LecturaClave>
              Al corte se ha cerrado el <Cifra>{formatoPorcentaje(cierre)}</Cifra> del liquidado pleno; la distancia entre las líneas es el saldo por pagar más el descuento
              capturado.
              {ultimo && ultimo.pagadoInformadoAcum !== null && ultimo.pagadoInferidoAcum !== null
                ? ` De lo pagado, ${formatoMillones(ultimo.pagadoInformadoAcum)} es informado o registrado y ${formatoMillones(ultimo.pagadoInferidoAcum)} es inferido.`
                : ""}
            </LecturaClave>
          }
        />
      </div>
      <div className="grid gap-4 lg:grid-cols-2">
        <GraficoDonut
          titulo="Estado actual de cumplimiento de la flota"
          descripcion="Vehículos según su situación hoy: a paz y salvo, pendientes, sin obligación o sin liquidar."
          segmentos={k.conteoPorEstado.map((e) => ({ nombre: etiqueta(ESTADOS_PAGO, e.estado) ?? e.estado, color: COLOR_ESTADO[e.estado] ?? COLORES.gris, valor: e.placas }))}
        />
        <section aria-label="Resumen por departamento" className={SECCION_CLS}>
          <div className="flex flex-wrap items-center justify-between gap-2">
            <h3 className={TITULO_SECCION_CLS}>Resumen por departamento</h3>
            <StatusBadge tone="neutral" label="Ordenado por monto" />
          </div>
          <p className={TEXTO_SECUNDARIO_CLS}>Dónde se concentra el gasto tributario y dónde se ha capturado más descuento.</p>
          {departamentos.length === 0 ? (
            <EstadoVacio nivelTitulo={4} titulo="Sin departamentos en este filtro" />
          ) : (
            <Tabla
              titulo="Resumen por departamento"
              columnas={["Departamento", "Vehículos", "Liquidado pleno", "Pagado", "Descuento capturado", "Pendiente"]}
              derecha={["Vehículos", "Liquidado pleno", "Pagado", "Descuento capturado", "Pendiente"]}
              minimo="min-w-[560px]"
            >
              {departamentos.map((d) => (
                <tr key={d.codigo || d.nombre} className={FILA_TABLA_CLS}>
                  <th scope="row" className={`${CELDA_TABLA_CLS} text-left font-semibold`}>
                    {d.nombre}
                  </th>
                  <td className={`${CELDA_TABLA_CLS} text-right tabular-nums`}>{formatoCantidad(d.placas)}</td>
                  <td className={`${CELDA_TABLA_CLS} text-right`}>{monto(d.liquidadoPleno)}</td>
                  <td className={`${CELDA_TABLA_CLS} text-right font-semibold`}>{monto(d.pagado)}</td>
                  <td className={`${CELDA_TABLA_CLS} text-right text-[color:var(--kit-azul-texto)]`}>{monto(d.descuentoCapturado)}</td>
                  <td className={`${CELDA_TABLA_CLS} text-right`}>{monto(d.pendiente)}</td>
                </tr>
              ))}
            </Tabla>
          )}
        </section>
      </div>
    </div>
  );
}
