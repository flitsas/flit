"use client";

import { useCallback, useEffect, useState } from "react";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { Modal } from "@flit/ui/Modal";
import { Placa } from "@flit/ui/Placa";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import type { UiStatus } from "@flit/ui/UiStateBoundary";
import { useToast } from "@/components/Toast";
import { CAMPO, fecha, pesos } from "@/components/activos/utiles";
import { CargaArchivoModal } from "@/components/activos/CargaArchivoModal";
import { ApiError } from "@/lib/api";
import {
  cargarConductores, cargarResumenConductores, comparendosDe, listarConductores, retirarConductor,
  type ComparendoConductor, type ConductorFila, type EstadoLicencia, type ListaConductores, type ResumenConductores,
} from "@/lib/conductores/api";
import { conductoresDeTabla, type FilaAsignacion, type FilaLicencia } from "@/lib/flota/conductores";

type FilaCarga = { a: FilaAsignacion; l?: undefined } | { l: FilaLicencia; a?: undefined };

const TAMANO = 50;
const LICENCIA: Record<EstadoLicencia, { tono: StatusTone; texto: string }> = {
  vencida: { tono: "danger", texto: "Vencida" }, por_vencer: { tono: "warning", texto: "Por vencer" }, vigente: { tono: "success", texto: "Vigente" }, sin_dato: { tono: "neutral", texto: "Sin dato" },
};
const VISTAS = [
  { v: "todos", t: "Todos" }, { v: "con_pendientes", t: "Con comparendos pendientes" }, { v: "vencida", t: "Licencia vencida" }, { v: "por_vencer", t: "Licencia por vencer" },
];

function ComparendosModal({ conductor, onClose }: { conductor: ConductorFila; onClose: () => void }) {
  const [filas, setFilas] = useState<ComparendoConductor[] | null>(null);
  const [error, setError] = useState(false);
  useEffect(() => {
    let vivo = true;
    comparendosDe(conductor.codigo).then((x) => { if (vivo) setFilas(x); }).catch(() => { if (vivo) setError(true); });
    return () => { vivo = false; };
  }, [conductor.codigo]);
  return (
    <Modal open onClose={onClose} title={`Comparendos de ${conductor.codigo}`} description="Los que tenía el vehículo que conducía el día de la infracción." size="lg"
      footer={<div className="flex justify-end"><Button variant="ghost" onClick={onClose}>Cerrar</Button></div>}>
      {error ? <p role="alert">No se pudieron cargar los comparendos.</p>
        : !filas ? <p>Cargando…</p>
        : filas.length === 0 ? <p>Este conductor no tiene comparendos atribuidos.</p>
        : (
          <ul className="flex flex-col gap-2 text-sm">
            {filas.map((k) => (
              <li key={k.numero} className="flex flex-wrap items-center gap-3 border-b border-[color:var(--di-border)] pb-2">
                <span className="font-medium">{k.numero}</span><Placa placa={k.placa} /><span>{fecha(k.fecha)}</span>
                <span>{k.codigo ?? "Sin código"}</span><span>{pesos(k.valor)}</span>
                <StatusBadge tone={k.pendiente ? "warning" : "neutral"} label={k.situacion} />
              </li>
            ))}
          </ul>
        )}
    </Modal>
  );
}

export function ConductoresVista({ puedeGestionar }: { puedeGestionar: boolean }) {
  const toast = useToast();
  const [resumen, setResumen] = useState<ResumenConductores | null>(null);
  const [q, setQ] = useState("");
  const [busqueda, setBusqueda] = useState("");
  const [ver, setVer] = useState("todos");
  const [pagina, setPagina] = useState(1);
  const [version, setVersion] = useState(0);
  const [resultado, setResultado] = useState<{ clave: string; datos?: ListaConductores; error?: boolean } | null>(null);
  const [carga, setCarga] = useState(false);
  const [abierto, setAbierto] = useState<ConductorFila | null>(null);

  useEffect(() => {
    const t = setTimeout(() => { setBusqueda(q); setPagina(1); }, 300);
    return () => clearTimeout(t);
  }, [q]);
  const clave = JSON.stringify([busqueda, ver, pagina, version]);
  useEffect(() => {
    const control = new AbortController();
    listarConductores({ q: busqueda, ver, pagina }, control.signal)
      .then((datos) => setResultado({ clave, datos }))
      .catch(() => { if (!control.signal.aborted) setResultado({ clave, error: true }); });
    return () => control.abort();
  }, [clave, busqueda, ver, pagina]);
  const cargarResumen = useCallback(() => { void cargarResumenConductores().then(setResumen).catch(() => undefined); }, []);
  useEffect(() => { cargarResumen(); }, [cargarResumen, version]);
  const recargar = () => setVersion((v) => v + 1);

  const datos = resultado?.datos;
  const estado: UiStatus = resultado?.clave !== clave ? "loading" : resultado.error ? "error" : (datos?.filas.length ?? 0) === 0 ? "empty" : "ready";

  const retirar = async (c: ConductorFila) => {
    if (!window.confirm(`¿Retirar al conductor ${c.codigo} y sus asignaciones? Los comparendos no se tocan.`)) return;
    try { await retirarConductor(c.codigo); recargar(); } catch (e) { toast.show(e instanceof ApiError ? e.message : "No se pudo retirar el conductor.", "error"); }
  };
  const columnas: DataTableColumn<ConductorFila>[] = [
    { key: "codigo", header: "Código", render: (c) => <span className="font-medium">{c.codigo}</span> },
    { key: "lic", header: "Licencia", render: (c) => <span className="flex items-center gap-2">{c.categoria ?? "—"} <StatusBadge tone={LICENCIA[c.estado].tono} label={c.vence ? `${LICENCIA[c.estado].texto} · ${fecha(c.vence)}` : LICENCIA[c.estado].texto} /></span> },
    { key: "placas", header: "Vehículos hoy", render: (c) => (c.placas.length ? <span className="flex flex-wrap gap-1">{c.placas.map((p) => <Placa key={p} placa={p} />)}</span> : "—") },
    { key: "pend", header: "Pendientes", align: "right", render: (c) => `${c.pendientes} · ${pesos(c.valor)}` },
    { key: "total", header: "Comparendos", align: "right", render: (c) => c.total },
    { key: "freq", header: "Más frecuente", render: (c) => c.masFrecuente ?? "—" },
    { key: "acc", header: "", align: "right", render: (c) => (
      <span className="flex justify-end gap-1">
        <Button size="sm" variant="ghost" onClick={() => setAbierto(c)} disabled={c.total === 0}>Ver comparendos</Button>
        {puedeGestionar && <Button size="sm" variant="ghost" onClick={() => void retirar(c)}>Retirar</Button>}
      </span>
    ) },
  ];

  return (
    <>
      <CabeceraModulo
        titulo="Conductores" descripcion="Cada conductor es un código interno de tu empresa: no se guardan nombres ni documentos. Con sus fechas de asignación, cada comparendo se atribuye a quien tenía el vehículo ese día."
        acciones={puedeGestionar ? <Button onClick={() => setCarga(true)}>Cargar conductores</Button> : undefined}
      />
      <div className={METRICAS_GRID_CLS}>
        <TarjetaMetrica etiqueta="Conductores" cifra={resumen?.conductores ?? "—"} pie={resumen ? `${resumen.asignados} vehículos asignados hoy` : undefined} pendiente={!resumen} />
        <TarjetaMetrica etiqueta="Licencias vencidas" cifra={resumen?.vencidas ?? "—"} pie={resumen ? `${resumen.porVencer} por vencer · ${resumen.sinLicencia} sin dato` : undefined} pendiente={!resumen} />
        <TarjetaMetrica etiqueta="Comparendos atribuidos" cifra={resumen?.atribuidos ?? "—"} pie={resumen ? `${resumen.atribuidosPendientes} pendientes` : undefined} pendiente={!resumen} />
        <TarjetaMetrica etiqueta="Sin conductor en la fecha" cifra={resumen?.sinConductor ?? "—"} pie="Pendientes de placas con asignaciones" pendiente={!resumen} />
      </div>
      <div className="flex flex-wrap items-center gap-3">
        <input type="search" value={q} onChange={(e) => setQ(e.target.value)} placeholder="Buscar código o placa" aria-label="Buscar" className={`${CAMPO} !w-60`} />
        <select value={ver} onChange={(e) => { setVer(e.target.value); setPagina(1); }} aria-label="Vista" className={`${CAMPO} !w-auto`}>
          {VISTAS.map((x) => <option key={x.v} value={x.v}>{x.t}</option>)}
        </select>
      </div>
      <DataTable
        ariaLabel="Conductores" columns={columnas} rows={datos?.filas ?? []} getRowKey={(c) => c.codigo} status={estado}
        emptyMessage={busqueda || ver !== "todos" ? "Ningún conductor coincide." : "Aún no hay conductores. Cárgalos desde un archivo."}
        errorMessage="No se pudieron cargar los conductores." onRetry={recargar}
        pagination={{ page: pagina, pageSize: TAMANO, totalCount: datos?.total ?? 0, onPageChange: setPagina }}
      />
      <CargaArchivoModal<FilaCarga>
        open={carga} onClose={() => setCarga(false)} onHecho={recargar} titulo="Cargar conductores"
        descripcion="Sube un CSV con el código interno del conductor, la placa y las fechas de asignación; si trae la categoría y el vencimiento de la licencia, también se guardan. Las columnas se reconocen por su título."
        mensaje="Un conductor cuyo código parece un nombre o un documento de identidad no se carga. Una celda vacía no borra lo que ya estaba."
        leer={(t) => {
          const x = conductoresDeTabla(t);
          const avisos: string[] = [];
          if (!x.conTitulos || !x.columnas.conductor) avisos.push("No se encontró la columna con el código del conductor.");
          if (x.descartadas) avisos.push(`${x.descartadas} filas con un conductor que no es un código interno (parece un nombre o un documento) se omiten.`);
          if (x.incompletas) avisos.push(`${x.incompletas} filas sin placa válida o fecha de inicio se omiten.`);
          if (x.finAntes) avisos.push(`${x.finAntes} filas con la fecha de fin anterior al inicio se omiten.`);
          const filas: FilaCarga[] = [...x.asignaciones.map((a) => ({ a })), ...x.licencias.map((l) => ({ l }))];
          return { filas, avisos };
        }}
        enviar={async (filas) => {
          const x = await cargarConductores(filas.flatMap((f) => (f.a ? [f.a] : [])), filas.flatMap((f) => (f.l ? [f.l] : [])));
          return `${x.conductoresNuevos} conductores nuevos, ${x.asignaciones} asignaciones y ${x.licencias} licencias guardadas.`;
        }}
      />
      {abierto && <ComparendosModal conductor={abierto} onClose={() => setAbierto(null)} />}
    </>
  );
}
