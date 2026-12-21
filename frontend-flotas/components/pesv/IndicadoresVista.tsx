"use client";

import { useCallback, useEffect, useState } from "react";
import { useSearchParams } from "next/navigation";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { CAMPO, Campo, aNumero, hoyISO, numero, pesos } from "@/components/activos/utiles";
import {
  cargarIndicadoresPesv, cargarInfracciones, enlaceReportePesvPdf, guardarMedicion, type IndicadorPesv, type InfraccionPesv,
} from "@/lib/pesv/api";
import { NIVEL_PESV_TEXTO, formatoIndicador, periodosDe, type NivelPesv } from "@/lib/flota/pesv";
import { FormModal, SeccionesPesv, SelectorAnio } from "./utiles";

function MedicionModal({ anio, indicador, onClose, onHecho }: { anio: number; indicador: IndicadorPesv; onClose: () => void; onHecho: () => void }) {
  const periodos = periodosDe(indicador.frecuencia);
  const [periodo, setPeriodo] = useState(periodos[0].valor);
  const [num, setNum] = useState("");
  const [den, setDen] = useState("");
  const [nota, setNota] = useState("");
  const porcentaje = indicador.unidad === "%";
  return (
    <FormModal titulo={`Indicador ${indicador.n}: ${indicador.nombre}`} descripcion={`Fórmula: ${indicador.formula}. Registrar un periodo que ya existe lo reemplaza.`} ok="Medición guardada." onClose={onClose} onHecho={onHecho}
      guardar={() => guardarMedicion({ anio, indicador: indicador.n, periodo, numerador: aNumero(num) ?? Number.NaN, denominador: aNumero(den), nota })}>
      <Campo etiqueta="Periodo"><select className={CAMPO} value={periodo} onChange={(e) => setPeriodo(e.target.value)}>{periodos.map((p) => <option key={p.valor} value={p.valor}>{p.texto}</option>)}</select></Campo>
      <Campo etiqueta={porcentaje ? "Numerador" : "Valor"}><input className={CAMPO} inputMode="decimal" value={num} onChange={(e) => setNum(e.target.value)} /></Campo>
      {porcentaje && <Campo etiqueta="Denominador" ayuda="Sin él no se puede calcular el porcentaje."><input className={CAMPO} inputMode="decimal" value={den} onChange={(e) => setDen(e.target.value)} /></Campo>}
      <Campo etiqueta="Nota" ayuda="Opcional, máximo 300 caracteres."><input className={CAMPO} maxLength={300} value={nota} onChange={(e) => setNota(e.target.value)} /></Campo>
    </FormModal>
  );
}

/** PESV 2.0: 13 Indicadores en tarjetas ejecutivas legibles + pestaña dedicada de Infracciones por código. */
export function IndicadoresVista({ puedeGestionar }: { puedeGestionar: boolean }) {
  const searchParams = useSearchParams();
  const tab = searchParams?.get("tab") === "infracciones" ? "infracciones" : "indicadores";

  const [anio, setAnio] = useState(() => Number(hoyISO().slice(0, 4)));
  const [version, setVersion] = useState(0);
  const [resultado, setResultado] = useState<{ clave: string; nivel?: NivelPesv | null; indicadores?: IndicadorPesv[]; infracciones?: InfraccionPesv[]; error?: boolean } | null>(null);
  const [midiendo, setMidiendo] = useState<IndicadorPesv | null>(null);

  const clave = `${anio}|${version}`;
  useEffect(() => {
    const control = new AbortController();
    Promise.all([cargarIndicadoresPesv(anio, control.signal), cargarInfracciones(anio, control.signal)])
      .then(([i, infracciones]) => setResultado({ clave, nivel: i.nivel, indicadores: i.indicadores, infracciones }))
      .catch(() => { if (!control.signal.aborted) setResultado({ clave, error: true }); });
    return () => control.abort();
  }, [clave, anio]);

  const recargar = useCallback(() => setVersion((v) => v + 1), []);
  const actual = resultado?.clave === clave ? resultado : null;
  const estado = !actual ? "loading" : actual.error ? "error" : "ready";

  const infra: DataTableColumn<InfraccionPesv>[] = [
    { key: "c", header: "Código", render: (x) => <span className="font-mono font-semibold">{x.codigo}</span> },
    { key: "d", header: "Infracción", render: (x) => x.descripcion ?? "—" },
    { key: "n", header: "Cantidad", align: "right", render: (x) => numero(x.n) },
    { key: "k", header: "Con conductor", align: "right", render: (x) => numero(x.conConductor) },
    { key: "v", header: "Valor", align: "right", render: (x) => pesos(x.valor) },
  ];

  return (
    <div className="flex flex-col gap-5 pb-8">
      <CabeceraModulo
        titulo={tab === "infracciones" ? "Infracciones por código (PESV)" : "Los 13 Indicadores del PESV"}
        descripcion={
          tab === "infracciones"
            ? "Consolidado anual de infracciones de tránsito (literal k del reporte anual de la Res. 40595)."
            : "Los 13 indicadores mínimos de la Resolución 40595. Los automáticos se calculan desde Flotas; los manuales se registran por periodo."
        }
        acciones={
          <div className="flex flex-wrap items-center gap-2">
            <SelectorAnio anio={anio} onChange={setAnio} />
            <a
              className="inline-flex items-center rounded-md border border-[color:var(--di-border)] px-3 py-2 text-xs font-medium hover:bg-[color:var(--di-accent-soft)]"
              href={enlaceReportePesvPdf(anio)}
              target="_blank"
              rel="noreferrer"
            >
              Reporte anual PDF
            </a>
          </div>
        }
      />
      <SeccionesPesv actual={tab} />

      {tab === "indicadores" && (
        <>
          {actual?.nivel !== undefined && (
            <p className="text-xs text-[color:var(--di-text-secondary)]">
              {actual.nivel
                ? `Nivel de tu organización: ${NIVEL_PESV_TEXTO[actual.nivel]}.`
                : "Tu organización no está obligada por tamaño; se muestran los 13 indicadores de referencia."}
            </p>
          )}
          {estado === "loading" ? (
            <p className="text-sm text-[color:var(--di-text-secondary)]">Cargando los 13 indicadores…</p>
          ) : estado === "error" ? (
            <p role="alert">No se pudieron cargar los indicadores. <Button size="sm" variant="ghost" onClick={recargar}>Reintentar</Button></p>
          ) : (
            <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
              {(actual?.indicadores ?? []).map((ind) => {
                const serie = ind.fuente === "sistema"
                  ? ind.valores.map((v) => ({ periodo: v.periodo, texto: formatoIndicador(v.valor, ind.unidad), detalle: v.detalle }))
                  : ind.manuales.map((m) => ({ periodo: m.periodo, texto: formatoIndicador(m.valor, ind.unidad), detalle: m.nota ?? "" }));
                const destacado = serie.find((s) => s.periodo.toLowerCase().includes("anual")) ?? serie[serie.length - 1];
                return (
                  <article
                    key={ind.n}
                    className={`flex flex-col justify-between gap-3 rounded-2xl border p-4 ${
                      ind.aplica
                        ? "border-[color:var(--di-border)] bg-[var(--di-surface-elevated)]"
                        : "border-[color:var(--di-divider)] bg-[var(--di-surface)] opacity-75"
                    }`}
                  >
                    <div className="flex flex-col gap-2">
                      <div className="flex items-start justify-between gap-2">
                        <span className="inline-flex items-center gap-1.5 text-xs font-bold text-[color:var(--di-text-tertiary)]">
                          Indicador #{ind.n} · {ind.frecuencia}
                        </span>
                        <div className="flex flex-wrap gap-1">
                          <StatusBadge tone={ind.fuente === "sistema" ? "success" : "neutral"} label={ind.fuente === "sistema" ? "Lo calcula el sistema" : "Registro manual"} />
                          {!ind.aplica && <StatusBadge tone="neutral" label="No aplica" />}
                        </div>
                      </div>
                      <h3 className="text-sm font-semibold text-[color:var(--di-heading)]">{ind.nombre}</h3>
                      <p className="text-xs text-[color:var(--di-text-tertiary)]">Fórmula: {ind.formula}</p>
                    </div>

                    <div className="rounded-xl bg-[var(--di-surface)] p-3">
                      <p className="text-[11px] uppercase tracking-wide text-[color:var(--di-text-tertiary)]">
                        {destacado ? `Resultado (${destacado.periodo})` : "Resultado anual"}
                      </p>
                      <p className="mt-0.5 text-2xl font-bold tabular-nums text-[color:var(--di-heading)]">
                        {destacado ? destacado.texto : "Sin dato"}
                      </p>
                      {serie.length > 0 && (
                        <ul className="mt-2 flex flex-wrap gap-x-3 gap-y-1 border-t border-[color:var(--di-divider)] pt-2 text-[11px] text-[color:var(--di-text-secondary)]">
                          {serie.map((s) => (
                            <li key={s.periodo} title={s.detalle}>
                              <span className="font-medium">{s.periodo}:</span> {s.texto}
                            </li>
                          ))}
                        </ul>
                      )}
                    </div>

                    {puedeGestionar && ind.fuente === "manual" && (
                      <div className="flex justify-end">
                        <Button size="sm" variant="secondary" onClick={() => setMidiendo(ind)}>
                          Registrar medición
                        </Button>
                      </div>
                    )}
                  </article>
                );
              })}
            </div>
          )}
        </>
      )}

      {tab === "infracciones" && (
        <DataTable
          ariaLabel="Infracciones por código"
          columns={infra}
          rows={actual?.infracciones ?? []}
          getRowKey={(x) => x.codigo}
          status={estado === "ready" && !actual?.infracciones?.length ? "empty" : estado}
          emptyMessage="Sin comparendos registrados en el año para los vehículos de la organización."
          errorMessage="No se pudieron cargar las infracciones."
          onRetry={recargar}
        />
      )}

      {midiendo && <MedicionModal anio={anio} indicador={midiendo} onClose={() => setMidiendo(null)} onHecho={recargar} />}
    </div>
  );
}
