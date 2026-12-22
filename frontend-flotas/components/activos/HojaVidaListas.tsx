"use client";

import { useCallback, useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { Placa } from "@flit/ui/Placa";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import type { UiStatus } from "@flit/ui/UiStateBoundary";
import {
  cargarMantenimientos, cargarSiniestros, listarMantenimientos, listarSiniestros,
  type ListaMantenimientos, type ListaSiniestros, type MantenimientoFila, type SiniestroFila,
} from "@/lib/activos/api";
import { ORIGENES_SINIESTRO, ORIGEN_SINIESTRO_TEXTO, RECLAMO_TEXTO, TIPOS_MANTENIMIENTO, TIPOS_SINIESTRO, TIPO_SINIESTRO_TEXTO, type OrigenSiniestro } from "@/lib/activos/catalogos";
import { mantenimientosDeTabla, siniestrosDeTabla } from "@/lib/activos/lectura";
import { BarraActivos } from "./BarraActivos";
import { DescriptorAyuda } from "@/components/ui/DescriptorAyuda";
import { CargaArchivoModal } from "./CargaArchivoModal";
import { MantenimientoModal, SiniestroModal } from "./FormulariosFicha";
import { CAMPO, fecha, numero, pesos } from "./utiles";

const TAMANO = 50;

function useLista<T>(cargar: (p: { q: string; tipo: string; pagina: number }, s: AbortSignal) => Promise<T>) {
  const [q, setQ] = useState("");
  const [busqueda, setBusqueda] = useState("");
  const [tipo, setTipo] = useState("");
  const [pagina, setPagina] = useState(1);
  const [version, setVersion] = useState(0);
  const [resultado, setResultado] = useState<{ clave: string; datos?: T; error?: boolean } | null>(null);
  useEffect(() => {
    const t = setTimeout(() => { setBusqueda(q); setPagina(1); }, 300);
    return () => clearTimeout(t);
  }, [q]);
  const clave = JSON.stringify([busqueda, tipo, pagina, version]);
  useEffect(() => {
    const control = new AbortController();
    cargar({ q: busqueda, tipo, pagina }, control.signal)
      .then((datos) => setResultado({ clave, datos }))
      .catch(() => { if (!control.signal.aborted) setResultado({ clave, error: true }); });
    return () => control.abort();
  }, [clave, busqueda, tipo, pagina, cargar]);
  const recargar = useCallback(() => setVersion((v) => v + 1), []);
  return { q, setQ, tipo, setTipo, pagina, setPagina, recargar, resultado, clave, filtrado: Boolean(busqueda || tipo) };
}

const estadoDe = (l: ReturnType<typeof useLista>, n: number): UiStatus => (l.resultado?.clave !== l.clave ? "loading" : l.resultado.error ? "error" : n === 0 ? "empty" : "ready");

const cargarS = (p: { q: string; tipo: string; pagina: number }, s: AbortSignal) => listarSiniestros(p, s);
const cargarM = (p: { q: string; tipo: string; pagina: number }, s: AbortSignal) => listarMantenimientos(p, s);

export function SiniestrosVista({ puedeGestionar }: { puedeGestionar: boolean }) {
  const router = useRouter();
  const l = useLista<ListaSiniestros>(cargarS);
  const [carga, setCarga] = useState(false);
  const [nuevo, setNuevo] = useState(false);
  const [editando, setEditando] = useState<SiniestroFila | null>(null);
  const [origen, setOrigen] = useState<OrigenSiniestro>("aseguradora");
  const datos = l.resultado?.datos;
  const columnas: DataTableColumn<SiniestroFila>[] = [
    { key: "placa", header: "Placa", render: (s) => <Placa placa={s.placa} /> },
    { key: "fecha", header: "Fecha", render: (s) => fecha(s.ocurrido) },
    { key: "tipo", header: "Tipo", render: (s) => TIPO_SINIESTRO_TEXTO[s.tipo] },
    { key: "personas", header: "Heridos / fallecidos", render: (s) => `${s.heridos} / ${s.fallecidos}` },
    { key: "costo", header: "Costo directo", align: "right", render: (s) => pesos(s.directo) },
    { key: "indemnizado", header: "Indemnizado", align: "right", render: (s) => pesos(s.indemnizado) },
    { key: "reclamo", header: "Reclamación", render: (s) => RECLAMO_TEXTO[s.reclamo] },
  ];
  if (puedeGestionar) {
    columnas.push({
      key: "acciones",
      header: "",
      align: "right",
      render: (s) => (
        <Button size="sm" variant="ghost" onClick={(e) => { e.stopPropagation(); setEditando(s); }}>
          Corregir
        </Button>
      ),
    });
  }
  const a = datos?.ultimoAnio;
  return (
    <div className="flex flex-col gap-4 pb-8">
      <CabeceraModulo
        titulo="Siniestros" miga={[{ etiqueta: "Activos", href: "/activos" }, { etiqueta: "Siniestros" }]}
        descripcion="Siniestros declarados por el locatario, la aseguradora o la empresa. Solo se cuentan heridos y fallecidos, nunca quiénes."
        acciones={puedeGestionar ? (
          <div className="flex flex-wrap gap-2">
            <Button variant="secondary" onClick={() => setCarga(true)}>Cargar archivo (.csv/.xlsx)</Button>
            <Button onClick={() => setNuevo(true)}>+ Registrar siniestro</Button>
          </div>
        ) : undefined}
      />
      <BarraActivos />
      <div className={METRICAS_GRID_CLS}>
        <TarjetaMetrica etiqueta="Siniestros (12 meses)" cifra={a?.siniestros ?? "—"} pie={a ? `${a.vehiculos} vehículos afectados` : undefined} pendiente={!a} />
        <TarjetaMetrica etiqueta="Graves" cifra={a?.graves ?? "—"} colorCifra="var(--kit-rojo)" pie={a ? `${a.heridos} heridos · ${a.fallecidos} fallecidos` : undefined} pendiente={!a} />
        <TarjetaMetrica etiqueta="Costo vs. Indemnizado" cifra={a ? pesos(a.costo) : "—"} pie={a ? `Indemnizado: ${pesos(a.indemnizado)}` : undefined} pendiente={!a} />
        <TarjetaMetrica etiqueta="Reclamaciones en trámite" cifra={a?.enTramite ?? "—"} pie="Pendientes con aseguradora" pendiente={!a} />
      </div>
      <div className="flex flex-wrap items-center gap-3">
        <DescriptorAyuda clave="accidentesRetardados" />
        <input type="search" value={l.q} onChange={(e) => l.setQ(e.target.value)} placeholder="Buscar placa o municipio" aria-label="Buscar" className={`${CAMPO} !w-60`} />
        <select value={l.tipo} onChange={(e) => { l.setTipo(e.target.value); l.setPagina(1); }} aria-label="Filtrar por tipo" className={`${CAMPO} !w-auto`}>
          <option value="">Todos los tipos</option>
          {TIPOS_SINIESTRO.map((v) => <option key={v} value={v}>{TIPO_SINIESTRO_TEXTO[v]}</option>)}
        </select>
      </div>
      <DataTable
        ariaLabel="Siniestros" columns={columnas} rows={datos?.filas ?? []} getRowKey={(s) => s.id} onRowClick={(s) => router.push(`/activos/vehiculo/${s.placa}`)}
        status={estadoDe(l as never, datos?.filas.length ?? 0)} emptyMessage={l.filtrado ? "Ningún siniestro coincide." : "Aún no hay siniestros registrados."}
        errorMessage="No se pudieron cargar los siniestros." onRetry={l.recargar}
        pagination={{ page: l.pagina, pageSize: TAMANO, totalCount: datos?.total ?? 0, onPageChange: l.setPagina }}
      />
      {nuevo && <SiniestroModal onClose={() => setNuevo(false)} onHecho={l.recargar} />}
      {editando && <SiniestroModal inicial={editando} onClose={() => setEditando(null)} onHecho={l.recargar} />}
      <CargaArchivoModal
        open={carga} onClose={() => setCarga(false)} onHecho={l.recargar} titulo="Cargar siniestros"
        descripcion="Sube el CSV o Excel (.xlsx) de la aseguradora con placa, fecha y tipo o gravedad. Nunca se leen nombres ni documentos de personas."
        extra={
          <label className="flex flex-col gap-1 text-sm">Quién los reportó
            <select className={CAMPO} value={origen} onChange={(e) => setOrigen(e.target.value as OrigenSiniestro)}>{ORIGENES_SINIESTRO.map((v) => <option key={v} value={v}>{ORIGEN_SINIESTRO_TEXTO[v]}</option>)}</select>
          </label>
        }
        leer={(t) => {
          const r = siniestrosDeTabla(t);
          const avisos: string[] = [];
          if (!r.conTitulos) avisos.push("No se encontró la fila de títulos con la columna «Placa».");
          if (r.incompletas) avisos.push(`${r.incompletas} filas sin placa o fecha válida se omiten.`);
          if (r.sinTipo) avisos.push(`${r.sinTipo} filas no dicen de qué tipo fue el siniestro y se omiten.`);
          return { filas: r.filas, avisos };
        }}
        enviar={async (filas) => {
          const r = await cargarSiniestros(filas, origen);
          return `${r.nuevos} siniestros nuevos${r.yaEstaban ? `, ${r.yaEstaban} ya estaban` : ""}${r.fueraDeFlota ? `, ${r.fueraDeFlota} placas fuera de la flota` : ""}.`;
        }}
      />
    </div>
  );
}

export function MantenimientosVista({ puedeGestionar }: { puedeGestionar: boolean }) {
  const router = useRouter();
  const l = useLista<ListaMantenimientos>(cargarM);
  const [carga, setCarga] = useState(false);
  const [nuevo, setNuevo] = useState(false);
  const [editando, setEditando] = useState<MantenimientoFila | null>(null);
  const datos = l.resultado?.datos;
  const columnas: DataTableColumn<MantenimientoFila>[] = [
    { key: "placa", header: "Placa", render: (m) => <Placa placa={m.placa} /> },
    { key: "fecha", header: "Fecha", render: (m) => fecha(m.fecha) },
    { key: "tipo", header: "Tipo", render: (m) => (m.tipo === "preventivo" ? "Preventivo" : "Correctivo") },
    { key: "trabajo", header: "Trabajo", render: (m) => m.descripcion ?? "—" },
    { key: "km", header: "Kilometraje", align: "right", render: (m) => (m.kilometraje === null ? "—" : `${numero(m.kilometraje)} km`) },
    { key: "costo", header: "Costo", align: "right", render: (m) => pesos(m.costo) },
  ];
  if (puedeGestionar) {
    columnas.push({
      key: "acciones",
      header: "",
      align: "right",
      render: (m) => (
        <Button size="sm" variant="ghost" onClick={(e) => { e.stopPropagation(); setEditando(m); }}>
          Corregir
        </Button>
      ),
    });
  }
  const a = datos?.ultimoAnio;
  return (
    <div className="flex flex-col gap-4 pb-8">
      <CabeceraModulo
        titulo="Mantenimientos" miga={[{ etiqueta: "Activos", href: "/activos" }, { etiqueta: "Mantenimientos" }]}
        descripcion="Lo que hacen el taller o el locatario: alimenta la hoja de vida y el odómetro de cada vehículo."
        acciones={puedeGestionar ? (
          <div className="flex flex-wrap gap-2">
            <Button variant="secondary" onClick={() => setCarga(true)}>Cargar archivo (.csv/.xlsx)</Button>
            <Button onClick={() => setNuevo(true)}>+ Registrar mantenimiento</Button>
          </div>
        ) : undefined}
      />
      <BarraActivos />
      <div className={METRICAS_GRID_CLS}>
        <TarjetaMetrica etiqueta="Preventivos (12 meses)" cifra={a?.preventivos ?? "—"} pendiente={!a} />
        <TarjetaMetrica etiqueta="Correctivos (12 meses)" cifra={a?.correctivos ?? "—"} pendiente={!a} />
        <TarjetaMetrica etiqueta="Vehículos atendidos" cifra={a ? `${a.vehiculos} de ${a.flota}` : "—"} pendiente={!a} />
        <TarjetaMetrica etiqueta="Costo 12 meses" cifra={a ? pesos(a.costo) : "—"} pendiente={!a} />
      </div>
      <div className="flex flex-wrap items-center gap-3">
        <DescriptorAyuda clave="serviciosMantenimiento" />
        <input type="search" value={l.q} onChange={(e) => l.setQ(e.target.value)} placeholder="Buscar placa, taller o trabajo" aria-label="Buscar" className={`${CAMPO} !w-60`} />
        <select value={l.tipo} onChange={(e) => { l.setTipo(e.target.value); l.setPagina(1); }} aria-label="Filtrar por tipo" className={`${CAMPO} !w-auto`}>
          <option value="">Todos los tipos</option>
          {TIPOS_MANTENIMIENTO.map((v) => <option key={v} value={v}>{v === "preventivo" ? "Preventivo" : "Correctivo"}</option>)}
        </select>
      </div>
      <DataTable
        ariaLabel="Mantenimientos" columns={columnas} rows={datos?.filas ?? []} getRowKey={(m) => m.id} onRowClick={(m) => router.push(`/activos/vehiculo/${m.placa}`)}
        status={estadoDe(l as never, datos?.filas.length ?? 0)} emptyMessage={l.filtrado ? "Ningún mantenimiento coincide." : "Aún no hay mantenimientos registrados."}
        errorMessage="No se pudieron cargar los mantenimientos." onRetry={l.recargar}
        pagination={{ page: l.pagina, pageSize: TAMANO, totalCount: datos?.total ?? 0, onPageChange: l.setPagina }}
      />
      {nuevo && <MantenimientoModal onClose={() => setNuevo(false)} onHecho={l.recargar} />}
      {editando && <MantenimientoModal inicial={editando} onClose={() => setEditando(null)} onHecho={l.recargar} />}
      <CargaArchivoModal
        open={carga} onClose={() => setCarga(false)} onHecho={l.recargar} titulo="Cargar mantenimientos"
        descripcion="Sube el CSV o Excel (.xlsx) del taller con placa, fecha, tipo o trabajo, kilometraje y costo. El kilometraje alimenta el odómetro."
        leer={(t) => {
          const r = mantenimientosDeTabla(t);
          const avisos: string[] = [];
          if (!r.conTitulos) avisos.push("No se encontró la fila de títulos con la columna «Placa».");
          if (r.incompletas) avisos.push(`${r.incompletas} filas sin placa o fecha válida se omiten.`);
          if (r.sinTipo) avisos.push(`${r.sinTipo} filas no dicen si fue preventivo o correctivo y se omiten.`);
          return { filas: r.filas, avisos };
        }}
        enviar={async (filas) => {
          const r = await cargarMantenimientos(filas);
          return `${r.nuevos} mantenimientos nuevos${r.yaEstaban ? `, ${r.yaEstaban} ya estaban` : ""}${r.fueraDeFlota ? `, ${r.fueraDeFlota} placas fuera de la flota` : ""}.`;
        }}
      />
    </div>
  );
}
