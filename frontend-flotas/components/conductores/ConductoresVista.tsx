"use client";

import Link from "next/link";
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
  { v: "todos", t: "Todos" },
  { v: "con_pendientes", t: "Con comparendos pendientes" },
  { v: "vencida", t: "Licencia vencida" },
  { v: "por_vencer", t: "Licencia por vencer" },
];

function ComparendosModal({ conductor, onClose }: { conductor: ConductorFila; onClose: () => void }) {
  const [filas, setFilas] = useState<ComparendoConductor[] | null>(null);
  const [error, setError] = useState(false);
  useEffect(() => {
    let vivo = true;
    comparendosDe(conductor.codigo).then((x) => { if (vivo) setFilas(x); }).catch(() => { if (vivo) setError(true); });
    return () => { vivo = false; };
  }, [conductor.codigo]);

  const totalValor = (filas ?? []).reduce((acc, k) => acc + k.valor, 0);
  const pendientes = (filas ?? []).filter((k) => k.pendiente).length;

  return (
    <Modal
      open onClose={onClose} title={`Comparendos de ${conductor.codigo}`}
      description="Comparendos ocurridos sobre vehículos asignados a este conductor en su fecha."
      size="lg"
      footer={<div className="flex justify-end"><Button variant="ghost" onClick={onClose}>Cerrar</Button></div>}
    >
      <div className="mb-4 grid grid-cols-3 gap-2 rounded-xl border border-[color:var(--di-border)] bg-[var(--di-surface)] p-3 text-xs">
        <div>
          <p className="text-[color:var(--di-text-tertiary)]">Pendientes / Histórico</p>
          <p className="mt-0.5 text-sm font-bold tabular-nums">{pendientes} / {filas?.length ?? conductor.total}</p>
        </div>
        <div>
          <p className="text-[color:var(--di-text-tertiary)]">Total atribuido</p>
          <p className="mt-0.5 text-sm font-bold tabular-nums">{pesos(totalValor || conductor.valor)}</p>
        </div>
        <div>
          <p className="text-[color:var(--di-text-tertiary)]">Infracción más frecuente</p>
          <p className="mt-0.5 text-sm font-bold">{conductor.masFrecuente ?? "—"}</p>
        </div>
      </div>

      {error ? <p role="alert">No se pudieron cargar los comparendos.</p>
        : !filas ? <p>Cargando…</p>
        : filas.length === 0 ? <p>Este conductor no tiene comparendos atribuidos.</p>
        : (
          <div className="max-h-80 overflow-y-auto">
            <table className="w-full text-left text-xs">
              <thead>
                <tr className="border-b border-[color:var(--di-divider)] text-[color:var(--di-text-tertiary)]">
                  <th className="py-2 pr-2">Comparendo</th>
                  <th className="py-2 pr-2">Placa</th>
                  <th className="py-2 pr-2">Fecha</th>
                  <th className="py-2 pr-2">Código</th>
                  <th className="py-2 pr-2">Estado</th>
                  <th className="py-2 text-right">Valor</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-[color:var(--di-divider)]">
                {filas.map((k) => (
                  <tr key={k.numero}>
                    <td className="py-2 pr-2 font-mono">{k.numero}</td>
                    <td className="py-2 pr-2">
                      <Link href={`/activos/vehiculo/${encodeURIComponent(k.placa)}`} onClick={onClose}>
                        <Placa placa={k.placa} />
                      </Link>
                    </td>
                    <td className="py-2 pr-2 tabular-nums">{fecha(k.fecha)}</td>
                    <td className="py-2 pr-2">{k.codigo ?? "Sin código"}</td>
                    <td className="py-2 pr-2"><StatusBadge tone={k.pendiente ? "warning" : "neutral"} label={k.situacion} /></td>
                    <td className="py-2 text-right font-semibold tabular-nums">{pesos(k.valor)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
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
    { key: "codigo", header: "Código", render: (c) => <span className="font-semibold">{c.codigo}</span> },
    { key: "lic", header: "Licencia", render: (c) => <span className="flex items-center gap-2">{c.categoria ?? "—"} <StatusBadge tone={LICENCIA[c.estado].tono} label={c.vence ? `${LICENCIA[c.estado].texto} · ${fecha(c.vence)}` : LICENCIA[c.estado].texto} /></span> },
    { key: "placas", header: "Vehículos hoy", render: (c) => (c.placas.length ? <span className="flex flex-wrap gap-1">{c.placas.map((p) => <Link key={p} href={`/activos/vehiculo/${encodeURIComponent(p)}`}><Placa placa={p} /></Link>)}</span> : "—") },
    { key: "pend", header: "Pendientes", align: "right", render: (c) => `${c.pendientes} · ${pesos(c.valor)}` },
    { key: "total", header: "Comparendos", align: "right", render: (c) => c.total },
    { key: "freq", header: "Más frecuente", render: (c) => c.masFrecuente ?? "—" },
    {
      key: "acc",
      header: "",
      align: "right",
      render: (c) => (
        <span className="flex justify-end gap-1">
          <Button size="sm" variant="ghost" onClick={() => setAbierto(c)} disabled={c.total === 0}>Ver comparendos</Button>
          {puedeGestionar && <Button size="sm" variant="ghost" onClick={() => void retirar(c)}>Retirar</Button>}
        </span>
      ),
    },
  ];

  return (
    <div className="flex flex-col gap-4 pb-8">
      <CabeceraModulo
        titulo="Conductores"
        descripcion="Cada conductor se identifica por su código interno (Ley 1581: sin nombres ni cédulas). Sus asignaciones atribuyen comparendos y controlan licencias."
        acciones={puedeGestionar ? <Button onClick={() => setCarga(true)}>Cargar conductores (.csv/.xlsx)</Button> : undefined}
      />

      {/* 4 KPIs interactivos que funcionan como filtros de 1 clic */}
      <div className={METRICAS_GRID_CLS}>
        <TarjetaMetrica
          etiqueta="Conductores"
          cifra={resumen?.conductores ?? "—"}
          pie={resumen ? `${resumen.asignados} vehículos asignados hoy` : undefined}
          activa={ver === "todos"}
          onAlternar={() => { setVer("todos"); setPagina(1); }}
          pendiente={!resumen}
        />
        <TarjetaMetrica
          etiqueta="Comparendos atribuidos"
          cifra={resumen?.atribuidos ?? "—"}
          pie={resumen ? `${resumen.atribuidosPendientes} pendientes · ${resumen.sinConductor} sin conductor en su fecha` : undefined}
          activa={ver === "con_pendientes"}
          onAlternar={(a) => { setVer(a ? "con_pendientes" : "todos"); setPagina(1); }}
          pendiente={!resumen}
        />
        <TarjetaMetrica
          etiqueta="Licencias vencidas"
          cifra={resumen?.vencidas ?? "—"}
          colorCifra={resumen && resumen.vencidas > 0 ? "var(--kit-rojo)" : undefined}
          pie="No deberían conducir"
          activa={ver === "vencida"}
          onAlternar={(a) => { setVer(a ? "vencida" : "todos"); setPagina(1); }}
          pendiente={!resumen}
        />
        <TarjetaMetrica
          etiqueta="Licencias por vencer"
          cifra={resumen?.porVencer ?? "—"}
          pie="En los próximos 30 días"
          activa={ver === "por_vencer"}
          onAlternar={(a) => { setVer(a ? "por_vencer" : "todos"); setPagina(1); }}
          pendiente={!resumen}
        />
      </div>

      {/* Sub-pills rápidas + buscador */}
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex flex-wrap gap-2">
          {VISTAS.map((x) => (
            <button
              key={x.v}
              type="button"
              onClick={() => { setVer(x.v); setPagina(1); }}
              className={`rounded-full border px-3 py-1 text-xs font-medium transition ${
                ver === x.v
                  ? "border-[color:var(--di-action)] bg-[var(--kit-hover)] font-semibold text-[color:var(--di-action)]"
                  : "border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] text-[color:var(--di-text-secondary)]"
              }`}
            >
              {x.t}
            </button>
          ))}
        </div>
        <input type="search" value={q} onChange={(e) => setQ(e.target.value)} placeholder="Buscar código o placa" aria-label="Buscar" className={`${CAMPO} !w-60`} />
      </div>

      <DataTable
        ariaLabel="Conductores" columns={columnas} rows={datos?.filas ?? []} getRowKey={(c) => c.codigo} status={estado}
        emptyMessage={busqueda || ver !== "todos" ? "Ningún conductor coincide." : "Aún no hay conductores. Cárgalos desde un archivo."}
        errorMessage="No se pudieron cargar los conductores." onRetry={recargar}
        pagination={{ page: pagina, pageSize: TAMANO, totalCount: datos?.total ?? 0, onPageChange: setPagina }}
      />

      <CargaArchivoModal<FilaCarga>
        open={carga} onClose={() => setCarga(false)} onHecho={recargar} titulo="Cargar conductores"
        descripcion="Sube un archivo Excel (.xlsx) o CSV con código interno, placa, fechas de asignación y licencia. Por Ley 1581 nunca se guardan nombres ni cédulas."
        mensaje="Un código que parezca un nombre o documento de identidad se descarta automáticamente."
        leer={(t) => {
          const x = conductoresDeTabla(t);
          const avisos: string[] = [];
          if (!x.conTitulos || !x.columnas.conductor) avisos.push("No se encontró la columna con el código del conductor.");
          if (x.descartadas) avisos.push(`${x.descartadas} filas descartadas porque el código parece nombre o documento (Ley 1581).`);
          if (x.incompletas) avisos.push(`${x.incompletas} filas sin placa válida o fecha de inicio se omiten.`);
          if (x.finAntes) avisos.push(`${x.finAntes} filas con la fecha de fin anterior al inicio se omiten.`);
          avisos.push(`Detectadas ${x.asignaciones.length} asignaciones y ${x.licencias.length} licencias.`);
          const filas: FilaCarga[] = [...x.asignaciones.map((a) => ({ a })), ...x.licencias.map((l) => ({ l }))];
          return {
            filas,
            avisos,
            columnas: [
              { etiqueta: "Código conductor", valor: x.columnas.conductor ?? null },
              { etiqueta: "Placa", valor: x.columnas.placa ?? null },
              { etiqueta: "Inicio", valor: x.columnas.desde ?? null },
              { etiqueta: "Fin", valor: x.columnas.hasta ?? null },
              { etiqueta: "Categoría licencia", valor: x.columnas.categoria ?? null },
              { etiqueta: "Vencimiento licencia", valor: x.columnas.vence ?? null },
            ],
          };
        }}
        enviar={async (filas) => {
          const x = await cargarConductores(filas.flatMap((f) => (f.a ? [f.a] : [])), filas.flatMap((f) => (f.l ? [f.l] : [])));
          return `${x.conductoresNuevos} conductores nuevos, ${x.asignaciones} asignaciones y ${x.licencias} licencias guardadas.`;
        }}
      />
      {abierto && <ComparendosModal conductor={abierto} onClose={() => setAbierto(null)} />}
    </div>
  );
}
