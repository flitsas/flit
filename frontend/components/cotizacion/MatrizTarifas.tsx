"use client";

import { useEffect, useId, useRef, useState } from "react";
import { WIZARD_SELECT } from "@/components/operacion/wizard-field-styles";
import type { MatrizCotizacion, ResultadoCotizacion } from "@/lib/api/tramites-cotizacion";
import { formatCOP } from "@/lib/format/currency";
import { cn } from "@/lib/utils";
import { Bloque, Desplegable, ParValor, SECUNDARIO_CLS, SinValor, TEXTO_LARGO_CLS, type NivelTitulo } from "./piezas";

type Fila = MatrizCotizacion["rows"][number];
/** Fila y clase de la tarifa que usó la cotización. */
type Usada = { fila: string; clase: string } | null;

const USADA_CLS = "bg-[var(--di-sky)] outline-2 -outline-offset-2 outline-[var(--di-action)]";
const CABECERA_CLS = "sticky top-0 border-b border-[color:var(--di-border)] bg-[var(--table-header-bg)] px-3 py-2 text-[color:var(--table-header-fg)]";

function celdaUsada(matriz: MatrizCotizacion): Usada {
  for (const fila of matriz.rows) {
    const celda = fila.cells.find((c) => c.used);
    if (celda) return { fila: fila.procedureTypeId, clase: celda.classId };
  }
  return null;
}

function Tarifa({ fila, clase, usada }: { fila: Fila; clase: string; usada: boolean }) {
  const valor = fila.cells.find((c) => c.classId === clase)?.totalCop;
  if (valor === undefined || valor === null) return <SinValor texto="Sin tarifa" />;
  return (
    <>
      {formatCOP(valor)}
      {usada && <span className="ml-1.5 text-xs font-bold text-[color:var(--di-action)]">Usada</span>}
    </>
  );
}

const esUsada = (usada: Usada, fila: Fila, clase: string) =>
  usada?.fila === fila.procedureTypeId && usada.clase === clase;

/** Desde 1024 px: rejilla completa, con desplazamiento propio. */
function TablaTarifas({ matriz, usada }: { matriz: MatrizCotizacion; usada: Usada }) {
  const caja = useRef<HTMLDivElement>(null);
  const esquina = useRef<HTMLTableCellElement>(null);
  const celda = useRef<HTMLTableCellElement>(null);

  // La celda usada queda centrada en lo que dejan libre la columna y la cabecera fijas. Se mueve solo el contenedor (no
  // la página ni el foco) y una vez, cuando la tabla tiene tamaño: puede montarse dentro de un panel cerrado.
  useEffect(() => {
    const contenedor = caja.current;
    if (!contenedor || !celda.current) return;
    const observador = new ResizeObserver(() => {
      const [td, fija] = [celda.current, esquina.current];
      if (!contenedor.clientWidth || !td || !fija) return;
      contenedor.scrollLeft = td.offsetLeft - (contenedor.clientWidth + fija.offsetWidth - td.offsetWidth) / 2;
      contenedor.scrollTop = td.offsetTop - (contenedor.clientHeight + fija.offsetHeight - td.offsetHeight) / 2;
      observador.disconnect();
    });
    observador.observe(contenedor);
    return () => observador.disconnect();
  }, [matriz]);

  return (
    <div className="max-lg:hidden">
      {/* `relative isolate`: sin él, los textos solo para lectores se escapan del recorte y ensanchan el modal. */}
      <div
        ref={caja}
        role="region"
        tabIndex={0}
        aria-label="Tarifas por trámite y clase; se puede desplazar"
        className="relative isolate max-h-[420px] overflow-auto rounded-[9px] border border-[color:var(--di-border)] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--di-action)]"
      >
        <table className="min-w-full border-separate border-spacing-0 text-sm">
          <caption className="sr-only">Valor que cobra el organismo por trámite y clase de vehículo</caption>
          <thead>
            <tr>
              <th ref={esquina} scope="col" className={cn(CABECERA_CLS, "left-0 z-20 text-left")}>
                Trámite
              </th>
              {matriz.classes.map((clase) => (
                <th key={clase.id} scope="col" className={cn(CABECERA_CLS, "z-10 text-right")}>
                  <span className="inline-block min-w-[96px] max-w-[160px] [overflow-wrap:break-word]">{clase.name}</span>
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {matriz.rows.map((fila) => (
              <tr key={fila.procedureTypeId}>
                <th
                  scope="row"
                  className="sticky left-0 z-10 border-b border-[color:var(--di-divider)] bg-[var(--di-surface-elevated)] px-3 py-2 text-left font-medium"
                >
                  <span className={`block w-[220px] xl:w-[280px] ${TEXTO_LARGO_CLS}`}>{fila.name}</span>
                </th>
                {matriz.classes.map((clase) => {
                  const marcada = esUsada(usada, fila, clase.id);
                  return (
                    <td
                      key={clase.id}
                      ref={marcada ? celda : undefined}
                      className={cn(
                        "whitespace-nowrap border-b border-[color:var(--di-divider)] px-3 py-2 text-right tabular-nums",
                        marcada && USADA_CLS,
                      )}
                    >
                      <Tarifa fila={fila} clase={clase.id} usada={marcada} />
                    </td>
                  );
                })}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}

/** Por debajo de 1024 px: una clase a la vez, con la fila del trámite primero. */
function TarifasPorClase({
  matriz,
  usada,
  claseCotizada,
  procedureTypeId,
  clave,
}: {
  matriz: MatrizCotizacion;
  usada: Usada;
  claseCotizada: string | undefined;
  procedureTypeId: string | undefined;
  clave: string;
}) {
  const id = useId();
  const [eleccion, setEleccion] = useState<{ clave: string; clase: string } | null>(null);
  const inicial = matriz.classes.find((c) => c.id === claseCotizada) ?? matriz.classes[0];
  const clase = eleccion?.clave === clave ? eleccion.clase : (inicial?.id ?? "");
  const propia = matriz.rows.find((f) => f.procedureTypeId === (usada?.fila ?? procedureTypeId));
  const demas = matriz.rows.filter((f) => f !== propia);

  const linea = (fila: Fila) => (
    <ParValor nombre={fila.name}>
      <Tarifa fila={fila} clase={clase} usada={esUsada(usada, fila, clase)} />
    </ParValor>
  );
  const lista = (
    <ul className="divide-y divide-[color:var(--di-divider)]">
      {demas.map((fila) => (
        <li key={fila.procedureTypeId} className="py-2">
          {linea(fila)}
        </li>
      ))}
    </ul>
  );

  return (
    <div className="flex flex-col gap-2 lg:hidden">
      <label htmlFor={id} className="text-[0.8125rem] font-semibold">
        Clase de vehículo
      </label>
      <select id={id} value={clase} onChange={(e) => setEleccion({ clave, clase: e.target.value })} className={WIZARD_SELECT}>
        {matriz.classes.map((c) => (
          <option key={c.id} value={c.id}>
            {c.id === claseCotizada ? `${c.name} (la de este vehículo)` : c.name}
          </option>
        ))}
      </select>
      {propia && (
        <div
          className={cn(
            "rounded-[9px] px-3 py-2.5",
            esUsada(usada, propia, clase) ? USADA_CLS : "border border-[color:var(--di-border)]",
          )}
        >
          {linea(propia)}
        </div>
      )}
      {!propia && lista}
      {propia && demas.length > 0 && (
        <Desplegable clave={clave} ver={`Ver los demás trámites (${demas.length})`} ocultar="Ocultar los demás trámites">
          {lista}
        </Desplegable>
      )}
    </div>
  );
}

function motivoSinMatriz(organismo: string | undefined, anio: number | null): string {
  if (!organismo) return "No se identificó el organismo, así que no hay tarifas para mostrar.";
  if (anio === null) return `No hay tarifas de ${organismo} para mostrar.`;
  return `No hay tarifas de ${organismo} para ${anio}.`;
}

/** Tarifas del organismo en el año cotizado, con la que se usó. Solo una de las dos vistas se ve en cada ancho. */
export function MatrizTarifas({
  resultado: { matrix, transitOffice, tariffYear, canonicalClass },
  procedureTypeId,
  nivel,
  clave,
}: {
  resultado: ResultadoCotizacion;
  procedureTypeId?: string;
  nivel: NivelTitulo;
  clave: string;
}) {
  const organismo = transitOffice?.name;
  const titulo = [organismo ? `Tarifas de ${organismo}` : "Tarifas del organismo", tariffYear].filter(Boolean).join(" · ");
  const usada = matrix && celdaUsada(matrix);
  return (
    <Bloque titulo={titulo} nivel={nivel}>
      {!matrix ? (
        <p>{motivoSinMatriz(organismo, tariffYear)}</p>
      ) : (
        <>
          <p className={SECUNDARIO_CLS}>Valor que cobra el organismo por trámite y clase de vehículo.</p>
          {!usada && <p>Ninguna de estas tarifas se usó en la cotización.</p>}
          <TablaTarifas matriz={matrix} usada={usada} />
          <TarifasPorClase
            matriz={matrix}
            usada={usada}
            claseCotizada={canonicalClass?.id}
            procedureTypeId={procedureTypeId}
            clave={clave}
          />
        </>
      )}
    </Bloque>
  );
}
