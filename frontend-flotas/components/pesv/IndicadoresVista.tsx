"use client";

import { useCallback, useEffect, useState } from "react";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { CAMPO, Campo, aNumero, hoyISO, numero, pesos } from "@/components/activos/utiles";
import {
  cargarIndicadoresPesv, cargarInfracciones, guardarMedicion, type IndicadorPesv, type InfraccionPesv,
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

export function IndicadoresVista({ puedeGestionar }: { puedeGestionar: boolean }) {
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

  const columnas: DataTableColumn<IndicadorPesv>[] = [
    { key: "n", header: "N.º", render: (i) => i.n },
    { key: "nombre", header: "Indicador", render: (i) => <span className={i.aplica ? "" : "text-[color:var(--di-text-tertiary)]"}>{i.nombre}<span className="block text-xs text-[color:var(--di-text-tertiary)]">{i.formula}</span></span> },
    { key: "aplica", header: "Aplica", render: (i) => <StatusBadge tone={i.aplica ? "success" : "neutral"} label={i.aplica ? "Sí" : "No a tu nivel"} /> },
    { key: "fuente", header: "Fuente", render: (i) => (i.fuente === "sistema" ? "Calculado" : "Manual") },
    { key: "valores", header: "Resultado", render: (i) => {
      const filas = i.fuente === "sistema"
        ? i.valores.map((v) => ({ periodo: v.periodo, texto: formatoIndicador(v.valor, i.unidad), detalle: v.detalle }))
        : i.manuales.map((m) => ({ periodo: m.periodo, texto: formatoIndicador(m.valor, i.unidad), detalle: m.nota ?? "" }));
      return filas.length === 0 ? "Sin dato" : (
        <ul className="text-xs">{filas.map((f) => <li key={f.periodo} title={f.detalle}><span className="font-medium">{f.periodo}:</span> {f.texto}</li>)}</ul>
      );
    } },
  ];
  if (puedeGestionar) columnas.push({ key: "acc", header: "", align: "right", render: (i) => (i.fuente === "manual" ? <Button size="sm" variant="ghost" onClick={() => setMidiendo(i)}>Registrar medición</Button> : null) });

  const infra: DataTableColumn<InfraccionPesv>[] = [
    { key: "c", header: "Código", render: (x) => x.codigo },
    { key: "d", header: "Infracción", render: (x) => x.descripcion ?? "—" },
    { key: "n", header: "Cantidad", align: "right", render: (x) => numero(x.n) },
    { key: "k", header: "Con conductor", align: "right", render: (x) => numero(x.conConductor) },
    { key: "v", header: "Valor", align: "right", render: (x) => pesos(x.valor) },
  ];
  return (
    <>
      <CabeceraModulo titulo="Indicadores del PESV" descripcion="Los 13 indicadores mínimos de la Resolución 40595. Los que dependen de datos de Flotas (siniestros, kilometraje, metas, plan y auditoría) se calculan solos; los demás se registran por periodo."
        acciones={<SelectorAnio anio={anio} onChange={setAnio} />} />
      <SeccionesPesv actual="/pesv/indicadores" />
      {actual?.nivel !== undefined && <p className="text-sm">{actual.nivel ? `Nivel de tu organización: ${NIVEL_PESV_TEXTO[actual.nivel]}.` : "Tu organización no está obligada por tamaño; se muestran todos los indicadores."}</p>}
      <DataTable ariaLabel="Indicadores del PESV" columns={columnas} rows={actual?.indicadores ?? []} getRowKey={(i) => String(i.n)} status={estado} emptyMessage="Sin indicadores." errorMessage="No se pudieron cargar los indicadores." onRetry={recargar} />
      <h2 className="text-lg font-semibold">Infracciones por código (literal k del reporte anual)</h2>
      <DataTable ariaLabel="Infracciones por código" columns={infra} rows={actual?.infracciones ?? []} getRowKey={(x) => x.codigo} status={estado === "ready" && !actual?.infracciones?.length ? "empty" : estado}
        emptyMessage="Sin comparendos registrados en el año para los vehículos de la organización." errorMessage="No se pudieron cargar las infracciones." onRetry={recargar} />
      {midiendo && <MedicionModal anio={anio} indicador={midiendo} onClose={() => setMidiendo(null)} onHecho={recargar} />}
    </>
  );
}
