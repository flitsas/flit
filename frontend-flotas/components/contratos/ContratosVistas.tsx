"use client";

import { useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { Placa } from "@flit/ui/Placa";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import type { UiStatus } from "@flit/ui/UiStateBoundary";
import { useToast } from "@/components/Toast";
import { BadgeNivel, CAMPO, fecha, pesos } from "@/components/activos/utiles";
import { CargaArchivoModal } from "@/components/activos/CargaArchivoModal";
import { ApiError } from "@/lib/api";
import {
  cargarContratos, cargarCumplimiento, cargarResumenContratos, listarContratos, listarRecobro, marcarRecobro, quitarContrato,
  type ComparendoRecobro, type ContratoFila, type Cumplimiento, type CumplimientoFila, type ListaContratos, type ListaRecobro, type ResumenContratos,
} from "@/lib/contratos/api";
import { ACCION_RECOBRO, ESTADOS_RECOBRO, PASOS_RECOBRO, RECOBRO, contratosDeTabla, type EstadoRecobro } from "@/lib/flota/contratos";

const TAMANO = 50;
const SECCIONES = [
  { href: "/contratos", etiqueta: "Contratos" },
  { href: "/contratos/recobro", etiqueta: "Recobro" },
  { href: "/contratos/cumplimiento", etiqueta: "Cumplimiento" },
];

function Secciones({ actual }: { actual: string }) {
  return (
    <nav aria-label="Secciones de contratos" className="flex flex-wrap gap-2">
      {SECCIONES.map((s) => (
        <Link key={s.href} href={s.href} aria-current={s.href === actual ? "page" : undefined}
          className={`rounded-full border px-4 py-1.5 text-sm ${s.href === actual ? "border-[color:var(--kit-azul-relleno)] font-semibold" : "border-[color:var(--di-border)]"}`}>{s.etiqueta}</Link>
      ))}
    </nav>
  );
}

/** Carga una lista paginada con búsqueda; el resultado lleva la consulta que lo produjo para no mostrar datos viejos. */
function useDatos<T>(cargar: (p: { q: string; pagina: number }, s: AbortSignal) => Promise<T>, extra: string) {
  const [q, setQ] = useState("");
  const [busqueda, setBusqueda] = useState("");
  const [pagina, setPagina] = useState(1);
  const [version, setVersion] = useState(0);
  const [resultado, setResultado] = useState<{ clave: string; datos?: T; error?: boolean } | null>(null);
  useEffect(() => {
    const t = setTimeout(() => { setBusqueda(q); setPagina(1); }, 300);
    return () => clearTimeout(t);
  }, [q]);
  const clave = JSON.stringify([busqueda, pagina, version, extra]);
  useEffect(() => {
    const control = new AbortController();
    cargar({ q: busqueda, pagina }, control.signal)
      .then((datos) => setResultado({ clave, datos }))
      .catch(() => { if (!control.signal.aborted) setResultado({ clave, error: true }); });
    return () => control.abort();
  }, [clave, busqueda, pagina, cargar]);
  const recargar = useCallback(() => setVersion((v) => v + 1), []);
  const estado = (n: number): UiStatus => (resultado?.clave !== clave ? "loading" : resultado.error ? "error" : n === 0 ? "empty" : "ready");
  return { q, setQ, pagina, setPagina, recargar, datos: resultado?.clave === clave ? resultado.datos : resultado?.datos, estado, filtrado: Boolean(busqueda) };
}

const Resumen = ({ r }: { r: ResumenContratos | null }) => (
  <div className={METRICAS_GRID_CLS}>
    <TarjetaMetrica etiqueta="Contratos" cifra={r?.contratos ?? "—"} pie={r ? `${r.vigentes} vigentes` : undefined} pendiente={!r} />
    <TarjetaMetrica etiqueta="Por cobrar" cifra={r ? pesos(r.porCobrar.valor) : "—"} pie={r ? `${r.porCobrar.n} comparendos` : undefined} pendiente={!r} />
    <TarjetaMetrica etiqueta="Cobrado al cliente" cifra={r ? pesos(r.cobrado.valor) : "—"} pie={r ? `${r.cobrado.n} comparendos` : undefined} pendiente={!r} />
    <TarjetaMetrica etiqueta="Sin contrato en la fecha" cifra={r ? r.sinContrato.n : "—"} pie={r ? pesos(r.sinContrato.valor) : undefined} pendiente={!r} />
  </div>
);

function useResumen() {
  const [r, setR] = useState<ResumenContratos | null>(null);
  const cargar = useCallback(() => { void cargarResumenContratos().then(setR).catch(() => undefined); }, []);
  useEffect(() => { cargar(); }, [cargar]);
  return { r, recargar: cargar };
}

const cargarListaContratos = (p: { q: string; pagina: number }, s: AbortSignal) => listarContratos(p, s);

export function ContratosVista({ puedeGestionar }: { puedeGestionar: boolean }) {
  const toast = useToast();
  const router = useRouter();
  const { r, recargar: recargarResumen } = useResumen();
  const l = useDatos<ListaContratos>(cargarListaContratos, "");
  const [carga, setCarga] = useState(false);
  const [agregar, setAgregar] = useState(true);
  const [fuera, setFuera] = useState<string[]>([]);

  const quitar = async (c: ContratoFila) => {
    if (!window.confirm(`¿Quitar el contrato ${c.referencia} de ${c.placa}?`)) return;
    try { await quitarContrato(c.id); l.recargar(); recargarResumen(); } catch (e) { toast.show(e instanceof ApiError ? e.message : "No se pudo quitar el contrato.", "error"); }
  };
  const columnas: DataTableColumn<ContratoFila>[] = [
    { key: "placa", header: "Placa", render: (c) => <Placa placa={c.placa} /> },
    { key: "ref", header: "Contrato", render: (c) => c.referencia },
    { key: "desde", header: "Desde", render: (c) => fecha(c.desde) },
    { key: "hasta", header: "Hasta", render: (c) => (c.hasta ? fecha(c.hasta) : "Sin fin") },
    { key: "vigente", header: "Estado", render: (c) => <StatusBadge tone={c.vigente ? "success" : "neutral"} label={c.vigente ? "Vigente" : "No vigente"} /> },
    { key: "comp", header: "Comparendos", align: "right", render: (c) => `${c.comparendos} · ${pesos(c.valor)}` },
  ];
  if (puedeGestionar) columnas.push({ key: "acc", header: "", align: "right", render: (c) => <Button size="sm" variant="ghost" onClick={() => void quitar(c)}>Quitar</Button> });
  return (
    <>
      <CabeceraModulo
        titulo="Contratos" descripcion="En qué fechas cada placa estuvo bajo un contrato: con eso cada comparendo se atribuye al contrato vigente el día de la infracción."
        acciones={puedeGestionar ? <Button onClick={() => { setFuera([]); setCarga(true); }}>Cargar contratos</Button> : undefined}
      />
      <Secciones actual="/contratos" />
      <Resumen r={r} />
      {r && r.fueraDeFlota > 0 && <p role="status" className="text-sm">{r.fueraDeFlota} placas con contrato no están en la flota. {fuera.length > 0 && `Última carga: ${fuera.slice(0, 8).join(", ")}${fuera.length > 8 ? "…" : ""}.`}</p>}
      <input type="search" value={l.q} onChange={(e) => l.setQ(e.target.value)} placeholder="Buscar placa o contrato" aria-label="Buscar" className={`${CAMPO} !w-60`} />
      <DataTable
        ariaLabel="Contratos" columns={columnas} rows={l.datos?.contratos ?? []} getRowKey={(c) => c.id} onRowClick={(c) => router.push(`/activos/vehiculo/${c.placa}`)}
        status={l.estado(l.datos?.contratos.length ?? 0)} emptyMessage={l.filtrado ? "Ningún contrato coincide." : "Aún no hay contratos. Cárgalos desde un archivo."}
        errorMessage="No se pudieron cargar los contratos." onRetry={l.recargar}
        pagination={{ page: l.pagina, pageSize: TAMANO, totalCount: l.datos?.total ?? 0, onPageChange: l.setPagina }}
      />
      <CargaArchivoModal
        open={carga} onClose={() => setCarga(false)} onHecho={() => { l.recargar(); recargarResumen(); }} titulo="Cargar contratos"
        descripcion="Sube un CSV con placa, número de contrato y fecha de inicio (y de fin, si la hay). Las columnas se reconocen por su título; nunca se leen nombres ni documentos del cliente."
        mensaje="Un contrato que ya estaba (misma placa y número) actualiza sus fechas."
        extra={<label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={agregar} onChange={(e) => setAgregar(e.target.checked)} />Agregar a la flota las placas que aún no están</label>}
        leer={(t) => {
          const x = contratosDeTabla(t);
          const avisos: string[] = [];
          if (!x.conTitulos) avisos.push("No se encontró la fila de títulos con la columna «Placa».");
          else if (!x.columnas.referencia) avisos.push("No se encontró la columna con el número de contrato.");
          if (x.incompletas) avisos.push(`${x.incompletas} filas sin número de contrato o fecha de inicio se omiten.`);
          if (x.finAntes) avisos.push(`${x.finAntes} filas con la fecha de fin anterior al inicio se omiten.`);
          if (x.repetidas) avisos.push(`${x.repetidas} placas con contrato repetido: cuenta la última fila.`);
          return { filas: x.filas, avisos };
        }}
        enviar={async (filas) => {
          const x = await cargarContratos(filas, agregar);
          setFuera(x.fueraDeFlota);
          return `${x.nuevos} contratos nuevos, ${x.actualizados} actualizados${x.agregados ? `, ${x.agregados} placas agregadas a la flota` : ""}${x.fueraDeFlota.length ? `; ${x.fueraDeFlota.length} placas no están en la flota` : ""}.`;
        }}
      />
    </>
  );
}

export function RecobroVista({ puedeGestionar }: { puedeGestionar: boolean }) {
  const toast = useToast();
  const { r, recargar: recargarResumen } = useResumen();
  const [estado, setEstado] = useState<EstadoRecobro | "sin_contrato">("por_cobrar");
  const cargar = useCallback((p: { q: string; pagina: number }, s: AbortSignal) => listarRecobro({ estado, ...p }, s), [estado]);
  const l = useDatos<ListaRecobro>(cargar, estado);
  const [marcados, setMarcados] = useState<Set<string>>(new Set());
  const [nota, setNota] = useState("");
  const [enviando, setEnviando] = useState(false);

  const alternar = (n: string) => setMarcados((previo) => { const s = new Set(previo); if (s.has(n)) s.delete(n); else s.add(n); return s; });
  const pasos = estado === "sin_contrato" ? [] : PASOS_RECOBRO[estado];
  const aplicar = async (destino: EstadoRecobro) => {
    setEnviando(true);
    try {
      const x = await marcarRecobro([...marcados], destino, nota);
      toast.show(x.cambiados ? `${x.cambiados} comparendos pasaron a «${RECOBRO[destino]}».` : "Ningún comparendo cambió: revisa que tengan contrato y que el paso esté permitido.", x.cambiados ? "success" : "error");
      setMarcados(new Set()); setNota(""); l.recargar(); recargarResumen();
    } catch (e) { toast.show(e instanceof ApiError ? e.message : "No se pudo cambiar el recobro.", "error"); } finally { setEnviando(false); }
  };
  const columnas: DataTableColumn<ComparendoRecobro>[] = [
    ...(puedeGestionar && pasos.length ? [{ key: "sel", header: "", render: (k: ComparendoRecobro) => <input type="checkbox" aria-label={`Elegir ${k.numero}`} checked={marcados.has(k.numero)} onChange={() => alternar(k.numero)} onClick={(e) => e.stopPropagation()} /> }] : []),
    { key: "num", header: "Comparendo", render: (k) => k.numero },
    { key: "placa", header: "Placa", render: (k) => <Placa placa={k.placa} /> },
    { key: "fecha", header: "Fecha", render: (k) => fecha(k.fecha) },
    { key: "contrato", header: "Contrato", render: (k) => k.referencia ?? "—" },
    { key: "valor", header: "Valor", align: "right", render: (k) => pesos(k.valor) },
    { key: "nota", header: "Nota", render: (k) => k.nota ?? "—" },
  ];
  return (
    <>
      <CabeceraModulo titulo="Recobro" descripcion="En qué va el cobro de cada comparendo al cliente del contrato. Un comparendo sin contrato en su fecha no se puede cobrar." />
      <Secciones actual="/contratos/recobro" />
      <Resumen r={r} />
      <div className="flex flex-wrap items-center gap-3">
        <select value={estado} onChange={(e) => { setEstado(e.target.value as EstadoRecobro | "sin_contrato"); setMarcados(new Set()); l.setPagina(1); }} aria-label="Estado de recobro" className={`${CAMPO} !w-auto`}>
          {[...ESTADOS_RECOBRO, "sin_contrato" as const].map((v) => <option key={v} value={v}>{RECOBRO[v]}</option>)}
        </select>
        <input type="search" value={l.q} onChange={(e) => l.setQ(e.target.value)} placeholder="Buscar comparendo, placa o contrato" aria-label="Buscar" className={`${CAMPO} !w-72`} />
        {l.datos && <span className="text-sm">{l.datos.total} comparendos · {pesos(l.datos.valor)}</span>}
      </div>
      {puedeGestionar && marcados.size > 0 && pasos.length > 0 && (
        <div className="flex flex-wrap items-center gap-2" role="group" aria-label="Acciones sobre los elegidos">
          <span className="text-sm">{marcados.size} elegidos</span>
          <input value={nota} onChange={(e) => setNota(e.target.value)} maxLength={300} placeholder="Nota (opcional)" aria-label="Nota" className={`${CAMPO} !w-64`} />
          {pasos.map((p) => <Button key={p} size="sm" cargando={enviando} onClick={() => void aplicar(p)}>{ACCION_RECOBRO[p]}</Button>)}
        </div>
      )}
      <DataTable
        ariaLabel="Comparendos en recobro" columns={columnas} rows={l.datos?.filas ?? []} getRowKey={(k) => k.numero}
        status={l.estado(l.datos?.filas.length ?? 0)} emptyMessage="No hay comparendos en este estado. Los comparendos llegan desde el producto Comparendos."
        errorMessage="No se pudo cargar el recobro." onRetry={l.recargar}
        pagination={{ page: l.pagina, pageSize: TAMANO, totalCount: l.datos?.total ?? 0, onPageChange: l.setPagina }}
      />
    </>
  );
}

export function CumplimientoVista() {
  const router = useRouter();
  const [nivel, setNivel] = useState("");
  const cargar = useCallback((p: { q: string; pagina: number }, s: AbortSignal) => cargarCumplimiento({ nivel, ...p }, s), [nivel]);
  const l = useDatos<Cumplimiento>(cargar, nivel);
  const columnas: DataTableColumn<CumplimientoFila>[] = [
    { key: "ref", header: "Contrato", render: (c) => c.referencia },
    { key: "placas", header: "Vehículos", render: (c) => c.placas.join(", ") },
    { key: "nivel", header: "Riesgo", render: (c) => <BadgeNivel nivel={c.nivel} /> },
    { key: "pend", header: "Pendientes", align: "right", render: (c) => `${c.pendientes} · ${pesos(c.valor)}` },
    { key: "docs", header: "Docs vencidos", align: "right", render: (c) => c.documentosVencidos },
    { key: "cobrar", header: "Por cobrar", align: "right", render: (c) => `${c.porCobrar.n} · ${pesos(c.porCobrar.valor)}` },
    { key: "mot", header: "Por qué", render: (c) => (c.motivos.length ? c.motivos.join(" · ") : "—") },
  ];
  const cuentas = l.datos?.cuentas;
  return (
    <>
      <CabeceraModulo titulo="Cumplimiento por contrato" descripcion="Lo que el locatario tiene pendiente con los vehículos que tiene hoy. El riesgo del contrato es el del vehículo más riesgoso." />
      <Secciones actual="/contratos/cumplimiento" />
      <div className={METRICAS_GRID_CLS}>
        <TarjetaMetrica etiqueta="Contratos en riesgo alto" cifra={cuentas?.alto ?? "—"} colorCifra="var(--kit-rojo)" activa={nivel === "alto"} onAlternar={(s) => setNivel(s ? "alto" : "")} pendiente={!cuentas} />
        <TarjetaMetrica etiqueta="Riesgo medio" cifra={cuentas?.medio ?? "—"} activa={nivel === "medio"} onAlternar={(s) => setNivel(s ? "medio" : "")} pendiente={!cuentas} />
        <TarjetaMetrica etiqueta="Sin alertas" cifra={cuentas?.bajo ?? "—"} activa={nivel === "bajo"} onAlternar={(s) => setNivel(s ? "bajo" : "")} pendiente={!cuentas} />
        <TarjetaMetrica etiqueta="Vehículos sin contrato vigente" cifra={l.datos?.sinContrato ?? "—"} pendiente={!l.datos} />
      </div>
      <input type="search" value={l.q} onChange={(e) => l.setQ(e.target.value)} placeholder="Buscar contrato o placa" aria-label="Buscar" className={`${CAMPO} !w-60`} />
      <DataTable
        ariaLabel="Cumplimiento por contrato" columns={columnas} rows={l.datos?.filas ?? []} getRowKey={(c) => c.referencia}
        onRowClick={(c) => router.push(`/activos/vehiculo/${c.placas[0]}`)}
        status={l.estado(l.datos?.filas.length ?? 0)} emptyMessage="Ningún contrato vigente coincide." errorMessage="No se pudo cargar el cumplimiento." onRetry={l.recargar}
        pagination={{ page: l.pagina, pageSize: TAMANO, totalCount: l.datos?.total ?? 0, onPageChange: l.setPagina }}
      />
    </>
  );
}
