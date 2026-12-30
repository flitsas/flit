"use client";

import type { Ref } from "react";
import { IconoAviso } from "@flit/ui/IconoAviso";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { ListaDefinicion, type ItemDefinicion } from "@flit/ui/ListaDefinicion";
import type { ConciliacionVigente, ResultadoCotizacion, RubroCotizacion } from "@/lib/api/tramites-cotizacion";
import { formatCOP } from "@/lib/format/currency";
import { formatFechaHora } from "@/lib/format/date";
import { CobrosInformados } from "./CobrosInformados";
import { nombreRubro, textoMotivo } from "./cotizacion-textos";
import { DetalleComparendos, type RotuloComprador } from "./DetalleComparendos";
import { MatrizTarifas } from "./MatrizTarifas";
import { Bloque, Desplegable, ParValor, SECUNDARIO_CLS, SinValor, TEXTO_LARGO_CLS, type NivelTitulo } from "./piezas";

export interface CotizacionResultadoProps {
  resultado: ResultadoCotizacion;
  contexto: "tramite" | "simulacion";
  /** Nivel de los títulos: 4 en el asistente, 5 en el detalle, 3 en el simulador. */
  nivelTitulo: NivelTitulo;
  /** Tipo del trámite, para señalar su fila en las tarifas cuando ninguna se usó. */
  procedureTypeId?: string;
  /** Primer título, para llevarle el foco al terminar de cotizar. */
  tituloRef?: Ref<HTMLHeadingElement>;
  /** Cómo llamar a la persona del documento `buyer` en los comparendos. Omitida = Comprador. */
  comprador?: RotuloComprador;
}

/** Un importe que falta nunca se da por calculado: se leería como cero. */
const calculado = (r: RubroCotizacion): boolean => r.status === "calculated" && r.amountCop !== null;
const falta = (r: RubroCotizacion): boolean => !calculado(r) && r.status !== "not_applicable";

function NoDisponible() {
  return (
    <span className="inline-flex items-baseline gap-1.5 text-[color:var(--badge-warning-fg)]">
      <IconoAviso tipo="alerta" className="h-4 w-4 shrink-0 self-center" />
      No disponible
    </span>
  );
}

function ValorRubro({ rubro }: { rubro: RubroCotizacion }) {
  if (calculado(rubro)) return formatCOP(rubro.amountCop);
  if (falta(rubro)) return <NoDisponible />;
  return <span className="font-normal text-[color:var(--di-text-tertiary)]">No aplica</span>;
}

/** `+` si la factura cobró más que lo cotizado; `−` si cobró menos. */
const conSigno = (valor: number): string =>
  `${valor > 0 ? "+" : valor < 0 ? "−" : ""}${formatCOP(Math.abs(valor))}`;

function DesgloseOrganismo({ desglose, clave }: { desglose: ResultadoCotizacion["organismBreakdown"]; clave: string }) {
  if (desglose.length <= 1) return null;
  return (
    <Desplegable clave={clave} ver="Ver desglose" ocultar="Ocultar desglose">
      <ul>
        {desglose.map((d, i) => (
          <li key={i} className="py-0.5">
            <ParValor nombre={d.concept}>
              {d.amountCop === null ? <SinValor texto="Sin valor" /> : formatCOP(d.amountCop)}
            </ParValor>
          </li>
        ))}
      </ul>
    </Desplegable>
  );
}

function Rubro({
  rubro,
  resultado,
  conciliacion,
  clave,
  comprador,
}: {
  rubro: RubroCotizacion;
  resultado: ResultadoCotizacion;
  conciliacion: ConciliacionVigente | null;
  clave: string;
  comprador?: RotuloComprador;
}) {
  const motivo = calculado(rubro) ? null : textoMotivo(rubro.reasonCode);
  return (
    <li className="flex flex-col gap-1 py-3">
      <ParValor nombre={nombreRubro(rubro)}>
        <ValorRubro rubro={rubro} />
      </ParValor>
      <div className={`flex flex-col gap-1 ${SECUNDARIO_CLS} ${TEXTO_LARGO_CLS}`}>
        {motivo && <p>{motivo}</p>}
        <p>{`Fuente: ${rubro.source}`}</p>
        {rubro.warning && <p className="text-[color:var(--badge-warning-fg)]">{rubro.warning}</p>}
        {rubro.concept === "organism" && (
          <>
            {conciliacion?.isComparable && (
              <p>
                Factura {formatCOP(conciliacion.invoiceAmountCop)}. Diferencia{" "}
                <span className="whitespace-nowrap">{conSigno(conciliacion.differenceCop)}</span>.
              </p>
            )}
            <DesgloseOrganismo desglose={resultado.organismBreakdown} clave={clave} />
          </>
        )}
        {rubro.concept === "fines" && (
          <DetalleComparendos
            resultado={resultado}
            sumadoCop={calculado(rubro) ? rubro.amountCop : null}
            clave={clave}
            comprador={comprador}
          />
        )}
      </div>
    </li>
  );
}

function textoConciliacion(conciliacion: ConciliacionVigente | null): string {
  if (!conciliacion) return "Estimación hasta conciliar.";
  if (conciliacion.isComparable) return "La conciliación cubre lo que cobra el organismo, no el total.";
  return "Estimación hasta conciliar. La última conciliación corresponde a una cotización anterior.";
}

function Total({
  resultado,
  nivel,
  conciliacion,
  tituloRef,
}: {
  resultado: ResultadoCotizacion;
  nivel: NivelTitulo;
  tituloRef: CotizacionResultadoProps["tituloRef"];
  /** `undefined` en la simulación: no se concilia. */
  conciliacion: ConciliacionVigente | null | undefined;
}) {
  const { lines, totalCop, taxOrSemaforizacionNotice } = resultado;
  const hayValor = lines.some(calculado);
  const faltantes = lines.filter(falta).map(nombreRubro);
  return (
    <Bloque titulo="Total estimado" nivel={nivel} tituloRef={tituloRef}>
      <p className="text-2xl font-bold tabular-nums">{hayValor ? formatCOP(totalCop) : <NoDisponible />}</p>
      {!hayValor && <p>No se pudo calcular ningún valor.</p>}
      {hayValor && faltantes.length > 0 && (
        <p>{`No incluye: ${faltantes.join(", ")}. Falta el valor de ${faltantes.length === 1 ? "ese rubro" : "esos rubros"}.`}</p>
      )}
      {conciliacion !== undefined && <p className={SECUNDARIO_CLS}>{textoConciliacion(conciliacion)}</p>}
      {taxOrSemaforizacionNotice && (
        <InlineAlert tone="info" vivo={false}>
          Este organismo cobra impuesto / semaforización. Según las vigencias de impuesto pendientes, el total puede ser
          mayor. Se recomienda estar al día para garantizar la totalidad.
        </InlineAlert>
      )}
    </Bloque>
  );
}

function datosVehiculo(r: ResultadoCotizacion, contexto: CotizacionResultadoProps["contexto"]): ItemDefinicion[] {
  const retencion = r.lines.find((l) => l.concept === "retention");
  const usaVenta = retencion !== undefined && retencion.status !== "not_applicable";
  const monto = (termino: string, valor: number | null): ItemDefinicion[] =>
    usaVenta || valor !== null ? [{ termino, valor: formatCOP(valor) }] : [];
  return [
    { termino: "Clase en el RUNT", valor: r.runtClass },
    { termino: "Clase para tarifas", valor: r.canonicalClass?.name, vacio: "Sin equivalencia" },
    { termino: "Organismo", valor: r.transitOffice?.name, vacio: "Sin identificar" },
    { termino: "Año de tarifas", valor: r.tariffYear },
    ...monto("Venta usada", r.saleCop),
    ...monto("Avalúo Fasecolda", r.appraisalCop),
    contexto === "simulacion"
      ? { termino: "Simulado el", valor: formatFechaHora(r.simulatedAt) }
      : { termino: "Cotizado el", valor: formatFechaHora(r.quotedAt) },
  ];
}

/**
 * Resultado de cotizar o simular un trámite. Presentación pura: no llama a la API, no recalcula el total y no conoce
 * permisos (HU #15307, #15308 y #15311).
 */
export function CotizacionResultado({
  resultado,
  contexto,
  nivelTitulo,
  procedureTypeId,
  tituloRef,
  comprador,
}: CotizacionResultadoProps) {
  // Distingue una cotización de la siguiente: lo que estaba desplegado vuelve a cerrarse.
  const clave = resultado.simulatedAt ?? resultado.quotedAt ?? "";
  const conciliacion = contexto === "tramite" ? (resultado.reconciliation ?? null) : undefined;
  const grupo = (titulo: string, lines: RubroCotizacion[]) => (
    <Bloque titulo={titulo} nivel={nivelTitulo}>
      <ul className="divide-y divide-[color:var(--di-divider)]">
        {lines.map((rubro) => (
          <Rubro
            key={rubro.concept}
            rubro={rubro}
            resultado={resultado}
            conciliacion={conciliacion ?? null}
            clave={clave}
            comprador={comprador}
          />
        ))}
      </ul>
    </Bloque>
  );
  const habilita = (r: RubroCotizacion) => r.group === "enable_procedure";

  return (
    <div className="@container flex min-w-0 flex-col gap-4">
      {resultado.hasFines && (
        <InlineAlert vivo={false}>Hay comparendos pendientes. El trámite no procede hasta pagarlos.</InlineAlert>
      )}
      {resultado.saleBelowAppraisal && (
        <InlineAlert vivo={false}>El valor de venta es menor al avalúo sugerido (Fasecolda).</InlineAlert>
      )}
      <Total resultado={resultado} nivel={nivelTitulo} conciliacion={conciliacion} tituloRef={tituloRef} />
      <div className="grid gap-4 @min-[900px]:grid-cols-2">
        {grupo("Costo del trámite", resultado.lines.filter((r) => !habilita(r)))}
        {grupo("Para poder hacer el trámite", resultado.lines.filter(habilita))}
      </div>
      <Bloque titulo="Vehículo y fecha" nivel={nivelTitulo}>
        <ListaDefinicion items={datosVehiculo(resultado, contexto)} className="md:grid-cols-2" />
      </Bloque>
      <MatrizTarifas resultado={resultado} procedureTypeId={procedureTypeId} nivel={nivelTitulo} clave={clave} />
      <CobrosInformados cobros={resultado.additionalCharges} nivel={nivelTitulo} clave={clave} />
    </div>
  );
}
