"use client";

import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { CELDA_TABLA_CLS, FILA_TABLA_CLS, TEXTO_SECUNDARIO_CLS } from "@/components/comun/estilos";
import { SECCION_CLS, TITULO_SECCION_CLS } from "@/components/estadisticas/Figura";
import { obtenerDescuentos, obtenerKpis } from "@/lib/flota/api";
import { formatoCantidad, formatoMillones, vehiculos } from "@/lib/flota/formatoGerencial";
import { TEXTO_SIN_FECHA_LIMITE } from "@/lib/flota/textos";
import { formatoFechaDia } from "@/lib/liquidaciones/formato";
import { COLORES, GraficoBarras } from "./graficos";
import { Fallo, Tabla, monto, useCarga, type VistaProps } from "./comun";
import { Cifra, HistoriaVista, LecturaClave, TARJETAS_GRID_CLS, TarjetaPregunta, textoCorte } from "./Narrativa";

/** Ventana de la alerta cuando el backend no la informa (la de la vista global, C22). */
const VENTANA_POR_DEFECTO = 15;

/**
 * Vista 2 · Descuento informado y vencimientos (F8, D3=c, D6=b, D-11): sin calendario no hay porcentaje, potencial,
 * rescatable ni perdido; se muestra el descuento que informa el portal (capturado al pagar y disponible en recibos
 * abiertos), el banner «Prioridad inmediata» con los vehículos en riesgo y la ventana real de la compañía, las barras por
 * departamento y la agenda de tesorería ordenada por días restantes.
 */
export function VistaDescuentos({ filtros, empresa }: VistaProps) {
  const [carga, recargar] = useCarga(JSON.stringify([filtros, empresa]), async (signal) => {
    const [d, k] = await Promise.all([obtenerDescuentos(filtros, { empresa, signal }), obtenerKpis(filtros, { empresa, signal })]);
    return { d, k };
  });
  if (carga.tipo === "cargando") return <VehicleLoader label="Cargando descuentos y vencimientos…" />;
  if (carga.tipo === "error") return <Fallo error={carga.error} onReintentar={recargar} />;
  const { d, k } = carga.dato;
  const ventana = d.ventanaDias ?? VENTANA_POR_DEFECTO;
  const sinFecha = d.porDepartamento.filter((x) => x.sinFechaLimite).map((x) => x.nombre);
  const recibos = d.recibosPorVencer.filter((r) => !sinFecha.includes(r.departamento));
  const riesgo = k.riesgoInminente;
  const c = k.cascada;

  // Barras por departamento: capturado (pagos, de /kpis) y disponible (descuento informado en recibos abiertos, D6=b).
  const disponiblePorDepto = new Map<string, number | null>();
  for (const r of d.recibosPorVencer) disponiblePorDepto.set(r.departamento, r.descuentoInformado === null ? (disponiblePorDepto.get(r.departamento) ?? null) : (disponiblePorDepto.get(r.departamento) ?? 0) + r.descuentoInformado);
  const nombres = [...new Set([...k.porDepartamento.map((x) => x.nombre), ...d.porDepartamento.map((x) => x.nombre), ...disponiblePorDepto.keys()])].filter(Boolean);
  const sinDato = new Set(d.porDepartamento.filter((x) => x.sinDatoDescuento).map((x) => x.nombre));
  const filasDepto = nombres
    .map((nombre) => ({
      nombre,
      capturado: k.porDepartamento.find((x) => x.nombre === nombre)?.descuentoCapturado ?? null,
      disponible: sinDato.has(nombre) ? null : disponiblePorDepto.has(nombre) ? (disponiblePorDepto.get(nombre) ?? null) : 0,
    }))
    .sort((a, b) => (b.capturado ?? 0) + (b.disponible ?? 0) - ((a.capturado ?? 0) + (a.disponible ?? 0)));
  const mayorDisponible = [...filasDepto].sort((a, b) => (b.disponible ?? 0) - (a.disponible ?? 0))[0];

  return (
    <div className="flex flex-col gap-4">
      <HistoriaVista
        numero={2}
        contexto="Eficiencia de caja y descuentos"
        corte={textoCorte(d.fechaCorte ?? k.fechaCorte, d.totalPlacas ?? k.totalPlacas)}
        titulo="¿Cuánto descuento informa el portal y qué está por vencer?"
        testId="historia-descuentos"
      >
        Según el portal, la compañía ha capturado <Cifra tono="accion">{formatoMillones(c.descuentoCapturado)}</Cifra> en descuentos al pagar y tiene{" "}
        <Cifra>{formatoMillones(c.descuentoDisponible)}</Cifra> de descuento informado en recibos abiertos.
        {riesgo?.placas ? (
          <>
            {" "}
            <Cifra tono="alerta">{vehiculos(riesgo.placas)}</Cifra> vencen en los próximos {ventana} días por <Cifra>{formatoMillones(riesgo.total)}</Cifra>.
          </>
        ) : null}{" "}
        Sin calendario de descuentos no se calcula un porcentaje ni lo perdido: las cifras son las que informa el portal.
      </HistoriaVista>

      <div data-testid="prioridad-inmediata">
        <InlineAlert tone="warning" vivo={false} title={`Prioridad inmediata (próximos ${ventana} días)`}>
          {riesgo?.placas ? (
            <>
              Tienes <strong>{vehiculos(riesgo.placas)}</strong> con recibo por vencer por <strong>{formatoMillones(riesgo.total)}</strong>
              {riesgo.descuento ? `; el portal informa ${formatoMillones(riesgo.descuento)} de descuento en ellos` : ""}. Autoriza su pago antes de la fecha límite.
            </>
          ) : (
            "Sin vencimientos en la ventana para los filtros seleccionados."
          )}
        </InlineAlert>
      </div>

      <div className={TARJETAS_GRID_CLS}>
        <TarjetaPregunta pregunta="¿Cuánto descuento capturamos al pagar?" cifra={formatoMillones(c.descuentoCapturado)} tono="accion" badge={{ label: "Informado por el portal", tone: "success" }}>
          <span>Descuento que el portal informó en los recibos que ya se pagaron.</span>
        </TarjetaPregunta>
        <TarjetaPregunta pregunta="¿Cuánto descuento sigue disponible?" cifra={formatoMillones(c.descuentoDisponible)} badge={{ label: "Recibos abiertos", tone: "info" }}>
          <span>Descuento que el portal informa hoy en recibos que aún no se pagan.</span>
        </TarjetaPregunta>
        <TarjetaPregunta pregunta="¿Cuánto pagamos por mora?" cifra={formatoMillones(c.moraRealizada)} tono="alerta" badge={c.moraRealizada ? { label: "Fuga financiera", tone: "warning" } : undefined}>
          <span>{`Sanción e intereses ya pagados. Mora en curso en recibos abiertos: ${formatoMillones(c.moraEnCurso)}.`}</span>
        </TarjetaPregunta>
      </div>

      <div className="grid gap-4 lg:grid-cols-2">
        <GraficoBarras
          titulo="Descuento informado por departamento"
          descripcion="En cada departamento, el descuento capturado al pagar y el disponible en recibos abiertos, según el portal."
          modo="apilado"
          encabezadoCategoria="Departamento"
          etiquetas={filasDepto.map((f) => f.nombre)}
          series={[
            { nombre: "Descuento capturado", color: COLORES.verde, valores: filasDepto.map((f) => f.capturado) },
            { nombre: "Descuento disponible", color: COLORES.azul, valores: filasDepto.map((f) => f.disponible) },
          ]}
          lectura={
            <LecturaClave etiqueta="Decisión sugerida:" alerta>
              {mayorDisponible?.disponible ? (
                <>
                  <Cifra>{mayorDisponible.nombre}</Cifra> concentra el mayor descuento disponible ({formatoMillones(mayorDisponible.disponible)}).{" "}
                </>
              ) : (
                "Sin descuento disponible en este filtro. "
              )}
              Prioriza en tesorería los recibos con fecha límite más cercana.
              {sinFecha.length > 0 ? ` ${TEXTO_SIN_FECHA_LIMITE}: ${sinFecha.join(", ")}.` : ""}
              {sinDato.size > 0 ? ` Sin dato de descuento: ${[...sinDato].join(", ")}.` : ""}
            </LecturaClave>
          }
        />
        <section aria-label="Agenda prioritaria para tesorería" className={SECCION_CLS}>
          <div className="flex flex-wrap items-center justify-between gap-2">
            <h3 className={TITULO_SECCION_CLS}>Agenda prioritaria para tesorería</h3>
            <StatusBadge tone="warning" label="Acción requerida" />
          </div>
          <p className={TEXTO_SECUNDARIO_CLS}>{`Recibos por vencer en los próximos ${ventana} días, ordenados por urgencia para priorizar el flujo de caja.`}</p>
          {recibos.length === 0 ? (
            <EstadoVacio nivelTitulo={4} titulo="No hay recibos por vencer" />
          ) : (
            <Tabla
              titulo="Agenda prioritaria para tesorería"
              columnas={["Departamento", "Fecha límite", "Placas", "A desembolsar", "Descuento informado"]}
              derecha={["Placas", "A desembolsar", "Descuento informado"]}
              minimo="min-w-[560px]"
            >
              {recibos.map((r) => (
                <tr key={`${r.departamento}-${r.fechaLimite}`} className={FILA_TABLA_CLS}>
                  <th scope="row" className={`${CELDA_TABLA_CLS} text-left font-semibold`}>
                    {r.departamento}
                  </th>
                  <td className={CELDA_TABLA_CLS}>
                    <StatusBadge
                      tone={r.dias !== null && r.dias <= Math.ceil(ventana / 2) ? "danger" : "warning"}
                      label={`${formatoFechaDia(r.fechaLimite)}${r.dias !== null ? ` · ${r.dias} ${r.dias === 1 ? "día" : "días"}` : ""}`}
                    />
                  </td>
                  <td className={`${CELDA_TABLA_CLS} text-right tabular-nums`}>{formatoCantidad(r.placas)}</td>
                  <td className={`${CELDA_TABLA_CLS} text-right`}>{monto(r.totalADesembolsar)}</td>
                  <td className={`${CELDA_TABLA_CLS} text-right font-semibold text-[color:var(--kit-azul-texto)]`}>{monto(r.descuentoInformado)}</td>
                </tr>
              ))}
            </Tabla>
          )}
        </section>
      </div>
    </div>
  );
}
