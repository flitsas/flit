"use client";

import { useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { PESTANAS_LISTA_CLS, pestanaClass } from "@flit/ui/Pestanas";
import { Placa } from "@flit/ui/Placa";
import { DescriptorAyuda } from "@/components/ui/DescriptorAyuda";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import type { UiStatus } from "@flit/ui/UiStateBoundary";
import { useToast } from "@/components/Toast";
import { BadgeNivel, CAMPO, fecha, pesos } from "@/components/activos/utiles";
import { CargaArchivoModal } from "@/components/activos/CargaArchivoModal";
import { ApiError } from "@/lib/api";
import {
  cargarContratos, cargarCumplimiento, cargarResumenContratos, enlaceExportarRecobro, listarContratos, listarRecobro, marcarRecobro, marcarRecobroPorFiltro, quitarContrato,
  type Cifra, type ComparendoRecobro, type ContratoFila, type Cumplimiento, type CumplimientoFila, type ListaContratos, type ListaRecobro, type ResumenContratos,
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
    <nav aria-label="Secciones de contratos" className={PESTANAS_LISTA_CLS}>
      {SECCIONES.map((s) => (
        <Link key={s.href} href={s.href} aria-current={s.href === actual ? "page" : undefined} className={pestanaClass(s.href === actual)}>
          {s.etiqueta}
        </Link>
      ))}
    </nav>
  );
}

function useDatos<T>(cargar: (p: { q: string; pagina: number }, s: AbortSignal) => Promise<T>, extra: string, qInicial = "") {
  const [q, setQ] = useState(qInicial);
  const [busqueda, setBusqueda] = useState(qInicial);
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
  return { q, setQ, busqueda, pagina, setPagina, recargar, datos: resultado?.datos, estado, filtrado: Boolean(busqueda) };
}

const Resumen = ({ r }: { r: ResumenContratos | null }) => (
  <div className={METRICAS_GRID_CLS}>
    <TarjetaMetrica etiqueta="Contratos" cifra={r?.contratos ?? "—"} pie={r ? `${r.vigentes} vigentes · ${r.placas} placas` : undefined} pendiente={!r} />
    <TarjetaMetrica etiqueta="Por cobrar al cliente" cifra={r ? pesos(r.porCobrar.valor) : "—"} pie={r ? `${r.porCobrar.n} comparendos` : undefined} colorCifra={r && r.porCobrar.valor > 0 ? "var(--kit-rojo)" : undefined} pendiente={!r} />
    <TarjetaMetrica etiqueta="Cobrado al cliente" cifra={r ? pesos(r.cobrado.valor) : "—"} pie={r ? `${r.cobrado.n} comparendos` : undefined} pendiente={!r} />
    <TarjetaMetrica etiqueta="Recuperado" cifra={r ? pesos(r.recuperado.valor) : "—"} pie={r ? `${r.recuperado.n} comparendos · ${r.sinContrato.n} sin contrato` : undefined} pendiente={!r} />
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
    { key: "ref", header: "Contrato", render: (c) => <span className="font-medium">{c.referencia}</span> },
    { key: "desde", header: "Desde", render: (c) => fecha(c.desde) },
    { key: "hasta", header: "Hasta", render: (c) => (c.hasta ? fecha(c.hasta) : "Sin fin") },
    { key: "vigente", header: "Estado", render: (c) => <StatusBadge tone={c.vigente ? "success" : "neutral"} label={c.vigente ? "Vigente" : "No vigente"} /> },
    {
      key: "comp",
      header: "Comparendos atribuidos",
      align: "right",
      render: (c) => (
        <Link
          className="font-medium underline"
          href={`/contratos/recobro?q=${encodeURIComponent(c.referencia)}`}
          onClick={(e) => e.stopPropagation()}
        >
          {c.comparendos} · {pesos(c.valor)}
        </Link>
      ),
    },
  ];
  if (puedeGestionar) {
    columnas.push({
      key: "acc",
      header: "",
      align: "right",
      render: (c) => <Button size="sm" variant="ghost" onClick={(e) => { e.stopPropagation(); void quitar(c); }}>Quitar</Button>,
    });
  }

  return (
    <div className="flex flex-col gap-4 pb-8">
      <CabeceraModulo
        titulo="Contratos"
        descripcion="En qué fechas cada placa estuvo bajo un contrato: con eso cada comparendo se atribuye al contrato vigente el día de la infracción."
        acciones={
          <div className="flex flex-wrap gap-2">
            <a
              className="inline-flex items-center rounded-md border border-[color:var(--di-border)] px-3 py-2 text-xs font-medium hover:bg-[color:var(--di-accent-soft)]"
              href={enlaceExportarRecobro("por_cobrar", l.busqueda)}
              download
            >
              Exportar Recobro (.xlsx)
            </a>
            {puedeGestionar && <Button onClick={() => { setFuera([]); setCarga(true); }}>Cargar contratos (.csv/.xlsx)</Button>}
          </div>
        }
      />
      <Secciones actual="/contratos" />
      <Resumen r={r} />
      {r && r.fueraDeFlota > 0 && (
        <p role="status" className="rounded-[9px] border border-[color:var(--badge-warning-border)] bg-[var(--badge-warning-bg)] px-4 py-2.5 text-xs text-[color:var(--badge-warning-fg)]">
          {r.fueraDeFlota} placas con contrato no están en la flota.{" "}
          {fuera.length > 0 && `Última carga: ${fuera.slice(0, 8).join(", ")}${fuera.length > 8 ? "…" : ""}.`}
        </p>
      )}
      <input type="search" value={l.q} onChange={(e) => l.setQ(e.target.value)} placeholder="Buscar placa o contrato" aria-label="Buscar" className={`${CAMPO} !w-64`} />
      <DataTable
        ariaLabel="Contratos" columns={columnas} rows={l.datos?.contratos ?? []} getRowKey={(c) => c.id} onRowClick={(c) => router.push(`/activos/vehiculo/${c.placa}`)}
        status={l.estado(l.datos?.contratos.length ?? 0)} emptyMessage={l.filtrado ? "Ningún contrato coincide." : "Aún no hay contratos. Cárgalos desde un archivo."}
        errorMessage="No se pudieron cargar los contratos." onRetry={l.recargar}
        pagination={{ page: l.pagina, pageSize: TAMANO, totalCount: l.datos?.total ?? 0, onPageChange: l.setPagina }}
      />
      <CargaArchivoModal
        open={carga} onClose={() => setCarga(false)} onHecho={() => { l.recargar(); recargarResumen(); }} titulo="Cargar contratos"
        descripcion="Sube un CSV o Excel (.xlsx) con placa, número de contrato y fecha de inicio (y de fin, si la hay). Nunca se leen nombres ni documentos del cliente."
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
          return {
            filas: x.filas,
            avisos,
            columnas: [
              { etiqueta: "Placa", valor: x.columnas.placa ?? null },
              { etiqueta: "Contrato", valor: x.columnas.referencia ?? null },
              { etiqueta: "Inicio", valor: x.columnas.desde ?? null },
              { etiqueta: "Fin", valor: x.columnas.hasta ?? null },
            ],
          };
        }}
        enviar={async (filas) => {
          const x = await cargarContratos(filas, agregar);
          setFuera(x.fueraDeFlota);
          return `${x.nuevos} contratos nuevos, ${x.actualizados} actualizados${x.agregados ? `, ${x.agregados} placas agregadas a la flota` : ""}${x.fueraDeFlota.length ? `; ${x.fueraDeFlota.length} placas no están en la flota` : ""}.`;
        }}
      />
    </div>
  );
}

const AYUDA_ESTADO: Record<EstadoRecobro | "sin_contrato", string> = {
  por_cobrar: "Comparendos atribuidos a un contrato vigente en su fecha que aún no han sido cobrados al locatario.",
  cobrado: "Comparendos ya facturados o notificados al cliente, pendientes de confirmar pago o recuperación.",
  recuperado: "Comparendos cuyo valor ya fue recuperado exitosamente del locatario.",
  no_aplica: "Comparendos asumidos por la empresa o excluidos del recobro contractual.",
  sin_contrato: "Estos comparendos ocurrieron en una fecha sin contrato vigente para la placa; carga el contrato histórico correspondiente si deseas habilitarlos para recobro.",
};

export function RecobroVista({ puedeGestionar }: { puedeGestionar: boolean }) {
  const toast = useToast();
  const { r, recargar: recargarResumen } = useResumen();
  const [estado, setEstado] = useState<EstadoRecobro | "sin_contrato">("por_cobrar");
  const cargar = useCallback((p: { q: string; pagina: number }, s: AbortSignal) => listarRecobro({ estado, ...p }, s), [estado]);
  const l = useDatos<ListaRecobro>(cargar, estado);
  const [marcados, setMarcados] = useState<Set<string>>(new Set());
  const [nota, setNota] = useState("");
  const [enviando, setEnviando] = useState(false);

  useEffect(() => {
    const qParam = new URLSearchParams(window.location.search).get("q");
    if (qParam) l.setQ(qParam);
    // Solo al montar la página para heredar ?q= desde Contratos/Cumplimiento/Multas.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const alternar = (n: string) => setMarcados((previo) => { const s = new Set(previo); if (s.has(n)) s.delete(n); else s.add(n); return s; });
  const pasos = estado === "sin_contrato" ? [] : PASOS_RECOBRO[estado];

  const aplicarLista = async (numeros: string[], destino: EstadoRecobro) => {
    setEnviando(true);
    try {
      const x = await marcarRecobro(numeros, destino, nota);
      toast.show(
        x.cambiados ? `${x.cambiados} comparendos pasaron a «${RECOBRO[destino]}».` : "Ningún comparendo cambió.",
        x.cambiados ? "success" : "error",
      );
      setMarcados(new Set());
      setNota("");
      l.recargar();
      recargarResumen();
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo cambiar el recobro.", "error");
    } finally {
      setEnviando(false);
    }
  };

  const aplicarFiltro = async (destino: EstadoRecobro) => {
    if (!l.datos || l.datos.total === 0) return;
    if (!window.confirm(`¿Pasar hasta ${Math.min(l.datos.total, 500)} comparendos filtrados a «${RECOBRO[destino]}»?`)) return;
    setEnviando(true);
    try {
      const x = await marcarRecobroPorFiltro(estado, l.busqueda, destino, nota);
      toast.show(`${x.cambiados} comparendos pasaron a «${RECOBRO[destino]}».`);
      setMarcados(new Set());
      setNota("");
      l.recargar();
      recargarResumen();
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo aplicar la acción masiva.", "error");
    } finally {
      setEnviando(false);
    }
  };

  const cifraDe = (k: EstadoRecobro | "sin_contrato"): Cifra | undefined => {
    if (!r) return undefined;
    switch (k) {
      case "por_cobrar": return r.porCobrar;
      case "cobrado": return r.cobrado;
      case "recuperado": return r.recuperado;
      case "no_aplica": return r.noAplica;
      case "sin_contrato": return r.sinContrato;
    }
  };

  const columnas: DataTableColumn<ComparendoRecobro>[] = [
    ...(puedeGestionar && pasos.length
      ? [{ key: "sel", header: "", render: (k: ComparendoRecobro) => <input type="checkbox" aria-label={`Elegir ${k.numero}`} checked={marcados.has(k.numero)} onChange={() => alternar(k.numero)} onClick={(e) => e.stopPropagation()} /> }]
      : []),
    { key: "contrato", header: "Contrato", render: (k) => <span className="font-medium">{k.referencia ?? "Sin contrato"}</span> },
    { key: "placa", header: "Placa", render: (k) => <Link href={`/activos/vehiculo/${encodeURIComponent(k.placa)}`}><Placa placa={k.placa} /></Link> },
    { key: "num", header: "Comparendo", render: (k) => <span className="font-mono text-xs">{k.numero}</span> },
    { key: "fecha", header: "Fecha", render: (k) => fecha(k.fecha) },
    { key: "sit", header: "Situación", render: (k) => <StatusBadge tone="neutral" label={k.situacion || "Pendiente"} /> },
    { key: "valor", header: "Valor", align: "right", render: (k) => <span className="font-semibold tabular-nums">{pesos(k.valor)}</span> },
    { key: "nota", header: "Nota", render: (k) => k.nota ?? "—" },
  ];
  if (puedeGestionar && pasos.length > 0) {
    columnas.push({
      key: "rapido",
      header: "Acción rápida",
      align: "right",
      render: (k) => (
        <div className="flex flex-wrap justify-end gap-1">
          {pasos.map((p) => (
            <Button key={p} size="sm" variant="ghost" disabled={enviando} onClick={() => void aplicarLista([k.numero], p)}>
              {ACCION_RECOBRO[p]}
            </Button>
          ))}
        </div>
      ),
    });
  }

  return (
    <div className="flex flex-col gap-4 pb-8">
      <CabeceraModulo
        titulo={<span className="inline-flex items-center gap-2">Recobro <DescriptorAyuda clave="recobro" /></span>}
        descripcion="Control de cobro de cada comparendo al locatario del contrato vigente."
        acciones={
          <a
            className="inline-flex items-center rounded-md border border-[color:var(--di-border)] px-3 py-2 text-xs font-medium hover:bg-[color:var(--di-accent-soft)]"
            href={enlaceExportarRecobro(estado, l.busqueda)}
            download
          >
            Descargar Excel (.xlsx)
          </a>
        }
      />
      <Secciones actual="/contratos/recobro" />
      <Resumen r={r} />

      {/* 5 píldoras de estado con conteo y valor en $ */}
      <div className="flex flex-wrap gap-2">
        {([...ESTADOS_RECOBRO, "sin_contrato" as const]).map((v) => {
          const c = cifraDe(v);
          const activo = estado === v;
          return (
            <button
              key={v}
              type="button"
              onClick={() => { setEstado(v); setMarcados(new Set()); l.setPagina(1); }}
              className={`inline-flex items-center gap-1.5 rounded-full border px-3.5 py-1.5 text-xs font-medium transition ${
                activo
                  ? "border-[color:var(--di-action)] bg-[var(--kit-hover)] font-semibold text-[color:var(--di-action)]"
                  : "border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] text-[color:var(--di-text-secondary)] hover:bg-[color:var(--di-accent-soft)]"
              }`}
            >
              <span>{RECOBRO[v]}</span>
              {c && <span className="tabular-nums opacity-85">({c.n} · {pesos(c.valor)})</span>}
            </button>
          );
        })}
      </div>

      <p className="rounded-xl border border-[color:var(--di-divider)] bg-[var(--di-surface)] px-3.5 py-2 text-xs text-[color:var(--di-text-secondary)]">
        {AYUDA_ESTADO[estado]}
      </p>

      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex flex-wrap items-center gap-3">
          <input type="search" value={l.q} onChange={(e) => l.setQ(e.target.value)} placeholder="Buscar comparendo, placa o contrato" aria-label="Buscar" className={`${CAMPO} !w-72`} />
          {l.datos && <span className="text-xs font-medium">{l.datos.total} comparendos · {pesos(l.datos.valor)}</span>}
        </div>
        {puedeGestionar && pasos.length > 0 && l.datos && l.datos.total > 0 && l.busqueda && (
          <div className="flex flex-wrap items-center gap-2 rounded-xl border border-[color:var(--di-action)] bg-[color:var(--di-accent-soft)]/50 px-3 py-1.5 text-xs">
            <span>La búsqueda trae <strong>{l.datos.total}</strong> comparendos</span>
            <Button size="sm" cargando={enviando} onClick={() => void aplicarFiltro(pasos[0])}>
              {ACCION_RECOBRO[pasos[0]]} los {Math.min(l.datos.total, 500)}
            </Button>
          </div>
        )}
      </div>

      {puedeGestionar && marcados.size > 0 && pasos.length > 0 && (
        <div className="flex flex-wrap items-center gap-2 rounded-xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-3" role="group" aria-label="Acciones sobre los elegidos">
          <span className="text-xs font-semibold">{marcados.size} elegidos</span>
          <input value={nota} onChange={(e) => setNota(e.target.value)} maxLength={300} placeholder="Nota opcional (factura, soporte…)" aria-label="Nota" className={`${CAMPO} !w-64`} />
          {pasos.map((p) => <Button key={p} size="sm" cargando={enviando} onClick={() => void aplicarLista([...marcados], p)}>{ACCION_RECOBRO[p]}</Button>)}
        </div>
      )}

      <DataTable
        ariaLabel="Comparendos en recobro" columns={columnas} rows={l.datos?.filas ?? []} getRowKey={(k) => k.numero}
        status={l.estado(l.datos?.filas.length ?? 0)} emptyMessage="No hay comparendos en este estado."
        errorMessage="No se pudo cargar el recobro." onRetry={l.recargar}
        pagination={{ page: l.pagina, pageSize: TAMANO, totalCount: l.datos?.total ?? 0, onPageChange: l.setPagina }}
      />
    </div>
  );
}

export function CumplimientoVista() {
  const router = useRouter();
  const [nivel, setNivel] = useState("");
  const cargar = useCallback((p: { q: string; pagina: number }, s: AbortSignal) => cargarCumplimiento({ nivel, ...p }, s), [nivel]);
  const l = useDatos<Cumplimiento>(cargar, nivel);

  const columnas: DataTableColumn<CumplimientoFila>[] = [
    {
      key: "ref",
      header: "Contrato",
      render: (c) => (
        <Link className="font-semibold underline" href={`/contratos/recobro?q=${encodeURIComponent(c.referencia)}`} onClick={(e) => e.stopPropagation()}>
          {c.referencia}
        </Link>
      ),
    },
    {
      key: "placas",
      header: "Vehículos",
      render: (c) => (
        <div className="flex flex-wrap gap-1">
          {c.placas.slice(0, 4).map((p) => (
            <Link key={p} href={`/activos/vehiculo/${encodeURIComponent(p)}`} onClick={(e) => e.stopPropagation()}>
              <Placa placa={p} />
            </Link>
          ))}
          {c.placas.length > 4 && <span className="text-xs text-[color:var(--di-text-tertiary)]">+{c.placas.length - 4}</span>}
        </div>
      ),
    },
    { key: "nivel", header: "Riesgo", render: (c) => <BadgeNivel nivel={c.nivel} /> },
    { key: "pend", header: "Pendientes", align: "right", render: (c) => `${c.pendientes} · ${pesos(c.valor)}` },
    {
      key: "otros",
      header: "Otros pendientes",
      render: (c) => (
        <span className="text-xs">
          {c.documentosVencidos} docs · {c.impuestoMora} imp. mora · {c.siniestros12} sin. 12m
        </span>
      ),
    },
    {
      key: "cobrar",
      header: "Por cobrar al locatario",
      align: "right",
      render: (c) => (
        <Link className="font-semibold underline" href={`/contratos/recobro?q=${encodeURIComponent(c.referencia)}`} onClick={(e) => e.stopPropagation()}>
          {c.porCobrar.n} · {pesos(c.porCobrar.valor)}
        </Link>
      ),
    },
    { key: "mot", header: "Por qué", render: (c) => (c.motivos.length ? c.motivos.join(" · ") : "—") },
  ];

  const cuentas = l.datos?.cuentas;
  return (
    <div className="flex flex-col gap-4 pb-8">
      <CabeceraModulo titulo="Cumplimiento por contrato" descripcion="Lo que el locatario tiene pendiente con los vehículos vigentes hoy. Toca cualquier contrato o cifra por cobrar para ir a Recobro." />
      <Secciones actual="/contratos/cumplimiento" />
      <div className={METRICAS_GRID_CLS}>
        <TarjetaMetrica etiqueta="Contratos en riesgo alto" cifra={cuentas?.alto ?? "—"} colorCifra="var(--kit-rojo)" activa={nivel === "alto"} onAlternar={(s) => setNivel(s ? "alto" : "")} pendiente={!cuentas} />
        <TarjetaMetrica etiqueta="Riesgo medio" cifra={cuentas?.medio ?? "—"} activa={nivel === "medio"} onAlternar={(s) => setNivel(s ? "medio" : "")} pendiente={!cuentas} />
        <TarjetaMetrica etiqueta="Sin alertas" cifra={cuentas?.bajo ?? "—"} activa={nivel === "bajo"} onAlternar={(s) => setNivel(s ? "bajo" : "")} pendiente={!cuentas} />
        <TarjetaMetrica etiqueta="Vehículos sin contrato vigente" cifra={l.datos?.sinContrato ?? "—"} pie="Activos en inventario sin contrato hoy" pendiente={!l.datos} />
      </div>
      {l.datos && l.datos.sinContrato > 0 && (
        <p className="rounded-[9px] border border-[color:var(--badge-warning-border)] bg-[var(--badge-warning-bg)] px-4 py-2.5 text-xs text-[color:var(--badge-warning-fg)]">
          Hay <strong>{l.datos.sinContrato}</strong> vehículos activos en tu flota sin contrato vigente hoy.{" "}
          <Link className="font-semibold underline" href="/contratos">Cargar contratos →</Link>
        </p>
      )}
      <input type="search" value={l.q} onChange={(e) => l.setQ(e.target.value)} placeholder="Buscar contrato o placa" aria-label="Buscar" className={`${CAMPO} !w-64`} />
      <DataTable
        ariaLabel="Cumplimiento por contrato" columns={columnas} rows={l.datos?.filas ?? []} getRowKey={(c) => c.referencia}
        onRowClick={(c) => router.push(`/contratos/recobro?q=${encodeURIComponent(c.referencia)}`)}
        status={l.estado(l.datos?.filas.length ?? 0)} emptyMessage="Ningún contrato vigente coincide." errorMessage="No se pudo cargar el cumplimiento." onRetry={l.recargar}
        pagination={{ page: l.pagina, pageSize: TAMANO, totalCount: l.datos?.total ?? 0, onPageChange: l.setPagina }}
      />
    </div>
  );
}
