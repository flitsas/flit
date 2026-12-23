"use client";

import Link from "next/link";
import { useCallback, useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { ActionsMenu } from "@flit/ui/ActionsMenu";
import { Button } from "@flit/ui/Button";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { Placa } from "@flit/ui/Placa";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import type { UiStatus } from "@flit/ui/UiStateBoundary";
import { useToast } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import { listarVehiculos, type FiltroPilar, type ListadoFlota, type VehiculoFlota } from "@/lib/flota/api";
import { enlaceExporte } from "@/lib/flota/archivos";
import { PanelAgregadosMultas } from "./PanelAgregadosMultas";
import { cargarSoloFlotas, consultarExternas, textoResultadoExterno, type EstadoSoloFlotas } from "@/lib/flota/integraciones";
import { porcentaje, type Monitores } from "@/lib/flota/monitores";
import { MOTIVO_SIN_CIFRAS, pesos } from "@/lib/flota/pilares";

const TAMANO = 50;

/** Vista 6: Monitor Especializado de Multas / Comparendos SIMIT. */
export function VistaMonitorMultas({
  monitores,
  puedeGestionar,
  onMutado,
}: {
  monitores: Monitores;
  puedeGestionar: boolean;
  onMutado?: () => void;
}) {
  const router = useRouter();
  const toast = useToast();
  const comp = monitores.comparendos;
  const dist = monitores.multasDistribucion;
  const total = monitores.resumen.vehiculos;

  const [pilar, setPilar] = useState<FiltroPilar>("");
  const [q, setQ] = useState("");
  const [busqueda, setBusqueda] = useState("");
  const [pagina, setPagina] = useState(1);
  const [version, setVersion] = useState(0);
  const [resultado, setResultado] = useState<{ clave: string; listado?: ListadoFlota; error?: boolean } | null>(null);
  const [solo, setSolo] = useState<EstadoSoloFlotas | null>(null);
  const [consultando, setConsultando] = useState(false);
  const [placaDetalle, setPlacaDetalle] = useState<string | null>(null);

  useEffect(() => {
    const control = new AbortController();
    cargarSoloFlotas(control.signal).then(setSolo).catch(() => undefined);
    return () => control.abort();
  }, []);

  useEffect(() => {
    const t = setTimeout(() => { setBusqueda(q); setPagina(1); }, 300);
    return () => clearTimeout(t);
  }, [q]);

  const clave = JSON.stringify(["mul", busqueda, pilar, pagina, version]);
  useEffect(() => {
    if (!comp || comp.estado !== "ok") return;
    const control = new AbortController();
    listarVehiculos({ q: busqueda, pilar: pilar || undefined, pagina, tamano: TAMANO }, control.signal)
      .then((listado) => setResultado({ clave, listado }))
      .catch(() => { if (!control.signal.aborted) setResultado({ clave, error: true }); });
    return () => control.abort();
  }, [clave, comp, busqueda, pilar, pagina]);

  const recargar = useCallback(() => {
    setVersion((v) => v + 1);
    onMutado?.();
  }, [onMutado]);

  const consultarAhora = async () => {
    setConsultando(true);
    try {
      const r = await consultarExternas();
      toast.show(textoResultadoExterno(r));
      setSolo(await cargarSoloFlotas());
      recargar();
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo consultar comparendos.", "error");
    } finally {
      setConsultando(false);
    }
  };

  if (!comp || comp.estado !== "ok") {
    const motivo = !monitores.pilares
      ? "El monitor de comparendos no está activo todavía para tu compañía."
      : !comp || comp.estado === "ok"
        ? "No disponible"
        : MOTIVO_SIN_CIFRAS[comp.estado];
    return (
      <div className="rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-6">
        <p className="text-sm font-medium" role="status">{motivo}</p>
        <p className="mt-1 text-xs text-[color:var(--di-text-secondary)]">
          Si tu compañía usa el modo Solo Flotas, puedes habilitar las consultas SIMIT en{" "}
          <Link className="underline" href="/configuracion/consultas">Configuración → Consultas externas</Link>.
        </p>
      </div>
    );
  }

  const listado = resultado?.listado ?? null;
  const estado: UiStatus =
    resultado?.clave !== clave ? "loading" : resultado.error ? "error" : (listado?.filas.length ?? 0) === 0 ? "empty" : "ready";

  const columnas: DataTableColumn<VehiculoFlota>[] = [
    {
      key: "placa",
      header: "Placa y vehículo",
      render: (v) => (
        <div className="flex flex-col items-start gap-0.5">
          <Link href={`/activos/vehiculo/${encodeURIComponent(v.placa)}?tab=multas&desde=multas`}><Placa placa={v.placa} /></Link>
          {(v.marca || v.linea) && <span className="text-xs text-[color:var(--di-text-secondary)]">{[v.marca, v.linea].filter(Boolean).join(" ")}</span>}
        </div>
      ),
    },
    {
      key: "pendientes",
      header: "Pendientes",
      align: "right",
      render: (v) => <span className="font-semibold tabular-nums">{v.comparendos?.pendientes ?? 0}</span>,
    },
    {
      key: "modalidad",
      header: "Estado / Modalidad de cobro",
      render: (v) => {
        const pend = v.comparendos?.pendientes ?? 0;
        if (pend === 0) return <StatusBadge tone="success" label="Al día ($0)" />;
        const mod = v.comparendos?.modalidadCobro ?? ((v.comparendos?.coactivo ?? 0) > 0 ? "COACTIVO" : "ORDINARIO");
        return (
          <div className="flex flex-col items-start gap-0.5">
            <div className="flex flex-wrap gap-1">
              {(v.comparendos?.coactivo ?? 0) > 0 && <StatusBadge tone="danger" label={`${v.comparendos!.coactivo} coactivo`} />}
              <StatusBadge tone={mod === "COACTIVO" ? "danger" : mod === "ORDINARIO" ? "warning" : "neutral"} label={mod} />
            </div>
            {v.comparendos?.organismoTransito && (
              <span className="text-[11px] text-[color:var(--di-text-tertiary)]">{v.comparendos.organismoTransito}</span>
            )}
          </div>
        );
      },
    },
    {
      key: "valor",
      header: "Valor por pagar",
      align: "right",
      render: (v) => <span className="font-semibold tabular-nums">{pesos(v.comparendos?.valor ?? 0)}</span>,
    },
    {
      key: "contrato",
      header: "Contrato / Última consulta",
      render: (v) => {
        const fechaCons = v.comparendos?.consultadoEn ?? v.documentosAt;
        return (
          <div className="flex flex-col text-xs">
            <span className="font-medium">{v.contratoVigente ?? "Sin contrato activo"}</span>
            <span className="tabular-nums text-[color:var(--di-text-tertiary)]">{fechaCons ? fechaCons.slice(0, 10) : "—"}</span>
          </div>
        );
      },
    },
    {
      key: "acciones",
      header: "Acciones",
      align: "right",
      render: (v) => (
        <div onClick={(e) => e.stopPropagation()}>
          <ActionsMenu
            ariaLabel={`Acciones para ${v.placa}`}
            items={[
              {
                key: "multas",
                label: "Ver detalle de multas",
                onSelect: () => setPlacaDetalle(v.placa),
              },
              {
                key: "ficha",
                label: "Abrir Ficha 360° (Multas)",
                onSelect: () => router.push(`/activos/vehiculo/${encodeURIComponent(v.placa)}?tab=multas&desde=multas`),
              },
              {
                key: "recobro",
                label: "Ir a Recobro",
                onSelect: () => router.push(`/contratos/recobro?q=${encodeURIComponent(v.placa)}`),
              },
            ]}
          />
        </div>
      ),
    },
  ];

  return (
    <div className="flex flex-col gap-6">
      <section aria-label="KPIs de Comparendos" className={METRICAS_GRID_CLS}>
        <TarjetaMetrica
          etiqueta="¿Cuánto debo en comparendos hoy?"
          cifra={pesos(comp.valor)}
          pie={`${(monitores.alertasPorFrente?.multas ?? comp.placasConPendientes).toLocaleString("es-CO")} comparendos pendientes`}
          colorCifra={comp.valor > 0 ? "var(--kit-rojo)" : undefined}
        />
        <TarjetaMetrica
          etiqueta="En cobro coactivo"
          cifra={comp.coactivo}
          colorCifra={comp.coactivo > 0 ? "var(--kit-rojo)" : undefined}
          pie="Alerta jurídica de embargo"
          activa={pilar === "multas_coactivo"}
          onAlternar={(a) => { setPilar(a ? "multas_coactivo" : ""); setPagina(1); }}
        />
        <TarjetaMetrica
          etiqueta="Vehículos con multas"
          cifra={comp.placasConPendientes}
          pie={`${porcentaje(comp.placasConPendientes, total)}% de exposición de la flota`}
          activa={pilar === "multas_con"}
          onAlternar={(a) => { setPilar(a ? "multas_con" : ""); setPagina(1); }}
        />
        <TarjetaMetrica
          etiqueta="Atribución y recobro"
          cifra="Ir a Recobro"
          pie="Gestionar cobro a locatarios y conductores"
          onAlternar={() => { window.location.href = "/contratos/recobro"; }}
        />
      </section>

      <section className="grid gap-4 lg:grid-cols-2">
        <div className="rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4">
          <h3 className="mb-3 text-sm font-semibold text-[color:var(--di-heading)]">Distribución de exposición</h3>
          <ul className="flex flex-col gap-2 text-xs">
            {[
              { c: "multas_al_dia" as FiltroPilar, l: "Sin multas", v: dist?.sinMultas ?? Math.max(0, total - comp.placasConPendientes), col: "bg-[var(--kit-verde)]" },
              { c: "multas_con" as FiltroPilar, l: "Con comparendos ordinarios", v: dist?.ordinarios ?? comp.placasConPendientes, col: "bg-[var(--kit-naranja)]" },
              { c: "multas_coactivo" as FiltroPilar, l: "En cobro coactivo", v: dist?.coactivo ?? 0, col: "bg-[var(--kit-rojo)]" },
            ].map((b) => {
              const pct = porcentaje(b.v, total);
              return (
                <li key={b.c}>
                  <button
                    type="button"
                    onClick={() => { setPilar(pilar === b.c ? "" : b.c); setPagina(1); }}
                    className={`grid w-full grid-cols-[12rem_1fr_5.5rem] items-center gap-3 rounded-lg px-2 py-1 text-left ${
                      pilar === b.c ? "bg-[color:var(--di-accent-soft)] font-semibold" : "hover:bg-[color:var(--di-accent-soft)]/50"
                    }`}
                  >
                    <span>{b.l}</span>
                    <span className="h-2.5 overflow-hidden rounded-full bg-[color:var(--di-surface-sunken,#e5e7eb)]">
                      <span className={`block h-full rounded-full ${b.col}`} style={{ width: `${pct}%` }} />
                    </span>
                    <span className="text-right tabular-nums">{b.v} · {pct}%</span>
                  </button>
                </li>
              );
            })}
          </ul>
        </div>

        <div className="rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4">
          <h3 className="mb-3 text-sm font-semibold text-[color:var(--di-heading)]">Top placas con mayor exposición financiera</h3>
          {comp.placas.length === 0 ? (
            <p className="text-xs text-[color:var(--di-text-secondary)]">Sin comparendos pendientes en la flota.</p>
          ) : (
            <ul className="flex flex-col gap-1.5 text-xs">
              {comp.placas.slice(0, 6).map((p) => (
                <li key={p.placa} className="flex items-center justify-between gap-2 rounded-lg px-2 py-1 hover:bg-[color:var(--di-accent-soft)]/40">
                  <div className="flex items-center gap-2">
                    <Button
                      size="sm"
                      variant="ghost"
                      onClick={() => router.push(`/activos/vehiculo/${encodeURIComponent(p.placa)}?tab=multas&desde=multas`)}
                    >
                      <Placa placa={p.placa} />
                    </Button>
                    <span className="text-[color:var(--di-text-secondary)]">{p.pendientes} pend.</span>
                    {p.coactivo > 0 && <StatusBadge tone="danger" label={`${p.coactivo} coactivo`} />}
                  </div>
                  <span className="font-semibold tabular-nums">{pesos(p.valor)}</span>
                </li>
              ))}
            </ul>
          )}
        </div>
      </section>

      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex flex-wrap gap-2">
          {[
            { v: "" as FiltroPilar, l: "Todos" },
            { v: "multas_con" as FiltroPilar, l: "Con multas" },
            { v: "multas_coactivo" as FiltroPilar, l: "En cobro coactivo" },
            { v: "multas_al_dia" as FiltroPilar, l: "Al día" },
          ].map((p) => (
            <button
              key={p.v || "todos"}
              type="button"
              onClick={() => { setPilar(p.v); setPagina(1); }}
              className={`rounded-full border px-3 py-1 text-xs font-medium ${
                pilar === p.v
                  ? "border-[color:var(--di-action)] bg-[var(--kit-hover)] font-semibold text-[color:var(--di-action)]"
                  : "border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] text-[color:var(--di-text-secondary)]"
              }`}
            >
              {p.l}
            </button>
          ))}
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <input
            type="search"
            value={q}
            onChange={(e) => setQ(e.target.value)}
            placeholder="Buscar placa, marca o línea…"
            className="min-h-9 w-56 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] px-3 text-xs"
          />
          {puedeGestionar && solo?.habilitada && (
            <Button size="sm" variant="secondary" onClick={() => void consultarAhora()} cargando={consultando}>
              Consultar comparendos ahora
            </Button>
          )}
          <a
            className="inline-flex items-center rounded-md border border-[color:var(--di-border)] px-3 py-1.5 text-xs font-medium hover:bg-[color:var(--di-accent-soft)]"
            href={enlaceExporte({ q: busqueda, pilar: pilar || undefined, frente: "multas" })}
            download
          >
            Exportar Excel Multas
          </a>
        </div>
      </div>

      <PanelAgregadosMultas placaDetalle={placaDetalle} onCerrarDetalle={() => setPlacaDetalle(null)} />

      <DataTable
        ariaLabel="Tabla detallada de Comparendos"
        columns={columnas}
        rows={listado?.filas ?? []}
        getRowKey={(v) => v.id}
        onRowClick={(v) => setPlacaDetalle(v.placa)}
        status={estado}
        emptyMessage="Ningún vehículo coincide con el filtro de multas."
        errorMessage="No se pudo cargar el monitor de comparendos."
        onRetry={recargar}
        pagination={{ page: pagina, pageSize: TAMANO, totalCount: listado?.total ?? 0, onPageChange: setPagina }}
      />
    </div>
  );
}
