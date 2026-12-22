"use client";

import { useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { ActionsMenu } from "@flit/ui/ActionsMenu";
import { Button } from "@flit/ui/Button";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { Placa } from "@flit/ui/Placa";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { DescriptorAyuda } from "@/components/ui/DescriptorAyuda";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import type { UiStatus } from "@flit/ui/UiStateBoundary";
import { useToast } from "@/components/Toast";
import { EditarVencimientosModal } from "@/components/flota/EditarVencimientosModal";
import { ApiError } from "@/lib/api";
import {
  listarVehiculos,
  verificarDocumentos,
  type EstadoDocumento,
  type FiltroDocumentos,
  type ListadoFlota,
  type VehiculoFlota,
} from "@/lib/flota/api";
import { enlaceConstanciaPlaca, enlaceExporte } from "@/lib/flota/archivos";
import { nombreMes, porcentaje, TRAMOS, type Distribucion, type MonitorDocumento, type Monitores } from "@/lib/flota/monitores";
import { pesos } from "@/lib/flota/pilares";
import { textoVencimiento } from "@/lib/flota/vencimientos";

const TONO: Record<EstadoDocumento["clave"], StatusTone> = { vencido: "danger", por_vencer: "warning", vigente: "success", sin_dato: "neutral", no_aplica_aun: "neutral" };
const TAMANO = 50;

function fecha(iso: string | null): string {
  if (!iso) return "—";
  const [a, m, d] = iso.split("-");
  return `${d}/${m}/${a}`;
}

/** Vistas 3 y 4: Monitor especializado de Seguros (SOAT) o Revisión Técnico-Mecánica (RTM). */
export function VistaMonitorDocumento({
  tipo,
  monitores,
  puedeGestionar,
  onMutado,
}: {
  tipo: "soat" | "rtm";
  monitores: Monitores;
  puedeGestionar: boolean;
  onMutado?: () => void;
}) {
  const router = useRouter();
  const toast = useToast();
  const esSoat = tipo === "soat";
  const monitor: MonitorDocumento = esSoat ? monitores.soat : monitores.rtm;
  const dist = monitor.distribucion;
  const total = monitores.resumen.vehiculos;
  const vigentes = dist.hasta60 + dist.mas60;
  const proximos30 = dist.hasta7 + dist.hasta30;

  const [filtro, setFiltro] = useState<FiltroDocumentos>("");
  const [mes, setMes] = useState("");
  const [q, setQ] = useState("");
  const [busqueda, setBusqueda] = useState("");
  const [pagina, setPagina] = useState(1);
  const [version, setVersion] = useState(0);
  const [resultado, setResultado] = useState<{ clave: string; listado?: ListadoFlota; error?: boolean } | null>(null);
  const [editando, setEditando] = useState<VehiculoFlota | null>(null);
  const [verificando, setVerificando] = useState(false);

  useEffect(() => {
    const t = setTimeout(() => {
      setBusqueda(q);
      setPagina(1);
    }, 300);
    return () => clearTimeout(t);
  }, [q]);

  const clave = JSON.stringify([tipo, busqueda, filtro, mes, pagina, version]);
  useEffect(() => {
    const control = new AbortController();
    listarVehiculos({ q: busqueda, doc: filtro, mes: mes || undefined, pagina, tamano: TAMANO }, control.signal)
      .then((listado) => setResultado({ clave, listado }))
      .catch(() => {
        if (!control.signal.aborted) setResultado({ clave, error: true });
      });
    return () => control.abort();
  }, [clave, busqueda, filtro, mes, pagina]);

  const recargar = useCallback(() => {
    setVersion((v) => v + 1);
    onMutado?.();
  }, [onMutado]);

  const filtroPorTramo = (tramo: keyof Distribucion): FiltroDocumentos => {
    const p = esSoat ? "soat" : "rtm";
    switch (tramo) {
      case "vencidos": return `${p}_vencido` as FiltroDocumentos;
      case "hasta7": return `${p}_7` as FiltroDocumentos;
      case "hasta30": return `${p}_30` as FiltroDocumentos;
      case "hasta60": return `${p}_60` as FiltroDocumentos;
      case "mas60": return `${p}_mas60` as FiltroDocumentos;
      case "sinFecha": return `${p}_sin_dato` as FiltroDocumentos;
      case "noAplicaAun": return esSoat ? "" : "rtm_no_aplica";
    }
  };

  const listado = resultado?.listado ?? null;
  const estado: UiStatus =
    resultado?.clave !== clave ? "loading" : resultado.error ? "error" : (listado?.filas.length ?? 0) === 0 ? "empty" : "ready";

  const verificar = async () => {
    const placas = (listado?.filas ?? []).map((v) => v.placa);
    if (placas.length === 0) return;
    setVerificando(true);
    try {
      const r = await verificarDocumentos(placas);
      toast.show(`RUNT verificado: ${r.actualizados} actualizadas, ${r.sinDatos} sin datos.`, r.errores ? "error" : "success");
      recargar();
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo verificar en el RUNT.", "error");
    } finally {
      setVerificando(false);
    }
  };

  const prefijo = esSoat ? "soat" : "rtm";
  const noAplicaRtm = !esSoat ? (dist.noAplicaAun ?? 0) : 0;
  const pills: { valor: FiltroDocumentos; etiqueta: string; cuenta: number }[] = [
    { valor: "", etiqueta: "Todos", cuenta: total },
    { valor: `${prefijo}_vencido` as FiltroDocumentos, etiqueta: esSoat ? "Vencidos" : "Vencidas", cuenta: dist.vencidos },
    { valor: `${prefijo}_7` as FiltroDocumentos, etiqueta: "Urgentes ≤ 7d", cuenta: dist.hasta7 },
    { valor: `${prefijo}_hasta30` as FiltroDocumentos, etiqueta: "Próximos ≤ 30d", cuenta: proximos30 },
    { valor: `${prefijo}_al_dia` as FiltroDocumentos, etiqueta: "Al día", cuenta: vigentes },
    ...(!esSoat ? [{ valor: "rtm_no_aplica" as FiltroDocumentos, etiqueta: "No aplica aún", cuenta: noAplicaRtm }] : []),
    { valor: `${prefijo}_sin_dato` as FiltroDocumentos, etiqueta: "Sin dato", cuenta: dist.sinFecha },
  ];

  const maxMes = Math.max(...monitor.meses.map((m) => m.vencen), 1);

  const columnas: DataTableColumn<VehiculoFlota>[] = [
    {
      key: "placa",
      header: "Placa y vehículo",
      render: (v) => (
        <div className="flex flex-col items-start gap-0.5">
          <Link href={`/activos/vehiculo/${encodeURIComponent(v.placa)}?tab=runt&desde=${esSoat ? "soat" : "rtm"}`}>
            <Placa placa={v.placa} />
          </Link>
          {(v.marca || v.linea) && (
            <span className="text-xs text-[color:var(--di-text-secondary)]">
              {[v.marca, v.linea].filter(Boolean).join(" ")}
              {esSoat && v.valorActivo ? ` · ${pesos(v.valorActivo)}` : ""}
            </span>
          )}
        </div>
      ),
    },
    {
      key: "estado",
      header: esSoat ? "Estado SOAT" : "Estado RTM",
      render: (v) => {
        const docEstado = esSoat ? v.soat : v.rtm;
        return <StatusBadge tone={TONO[docEstado.clave]} label={textoVencimiento(docEstado)} />;
      },
    },
    {
      key: "vence",
      header: esSoat ? "Fecha vencimiento" : "Vencimiento / Primera RTM",
      render: (v) => {
        if (!esSoat && v.rtm.clave === "no_aplica_aun" && v.rtmAplicaDesde) {
          return <span className="text-xs font-medium tabular-nums text-[color:var(--di-text-secondary)]">Aplica desde {fecha(v.rtmAplicaDesde)}</span>;
        }
        return <span className="tabular-nums">{fecha(esSoat ? v.soatVence : v.rtmVence)}</span>;
      },
    },
    {
      key: "origen",
      header: "Origen y última consulta",
      render: (v) =>
        v.documentosAt
          ? `${v.documentosOrigen === "plataforma" ? "Verificado en RUNT" : "Cargado por empresa"} · ${fecha(v.documentosAt.slice(0, 10))}`
          : "—",
    },
    {
      key: "acciones",
      header: "Acciones",
      align: "right",
      render: (v) => (
        <ActionsMenu
          ariaLabel={`Acciones para ${v.placa}`}
          items={[
            {
              key: "ficha",
              label: "Ver Ficha RUNT y Documentos",
              onSelect: () => router.push(`/activos/vehiculo/${encodeURIComponent(v.placa)}?tab=runt&desde=${esSoat ? "soat" : "rtm"}`),
            },
            {
              key: "pdf",
              label: "Constancia PDF",
              onSelect: () => window.open(enlaceConstanciaPlaca(v.placa), "_blank", "noopener,noreferrer"),
            },
            ...(puedeGestionar ? [{ key: "editar", label: "Editar fecha", onSelect: () => setEditando(v) }] : []),
          ]}
        />
      ),
    },
  ];

  return (
    <div className="flex flex-col gap-6">
      {/* 4 KPIs superiores */}
      <section aria-label={`Indicadores de ${esSoat ? "SOAT" : "RTM"}`} className={METRICAS_GRID_CLS}>
        <TarjetaMetrica
          etiqueta={esSoat ? "SOAT vencidos (Críticos)" : "RTM vencidas (Riesgo C35)"}
          cifra={dist.vencidos}
          colorCifra="var(--kit-rojo)"
          pie={esSoat ? "Sin cobertura obligatoria" : "Riesgo de comparendo e inmovilización"}
          activa={filtro === `${prefijo}_vencido`}
          onAlternar={(a) => { setFiltro(a ? (`${prefijo}_vencido` as FiltroDocumentos) : ""); setPagina(1); }}
        />
        <TarjetaMetrica
          etiqueta="Próximos a vencer ≤ 30d"
          cifra={proximos30}
          pie={`${dist.hasta7} urgentes en ≤ 7 días`}
          activa={filtro === `${prefijo}_hasta30`}
          onAlternar={(a) => { setFiltro(a ? (`${prefijo}_hasta30` as FiltroDocumentos) : ""); setPagina(1); }}
        />
        <TarjetaMetrica
          etiqueta={esSoat ? "Vigentes confirmados" : "% Cumplimiento técnico"}
          cifra={esSoat ? vigentes : `${porcentaje(vigentes, total)}%`}
          pie={`${porcentaje(vigentes, total)}% de la flota (${vigentes.toLocaleString("es-CO")})`}
          activa={filtro === `${prefijo}_al_dia`}
          onAlternar={(a) => { setFiltro(a ? (`${prefijo}_al_dia` as FiltroDocumentos) : ""); setPagina(1); }}
        />
        <TarjetaMetrica
          etiqueta={esSoat ? "Valor registrado de activos" : "Sin fecha registrada"}
          cifra={esSoat ? pesos(monitores.resumenAmpliado?.valorActivos ?? 0) : dist.sinFecha}
          pie={esSoat ? `${dist.sinFecha} placas sin fecha de SOAT` : "Requiere carga o verificación RUNT"}
          activa={!esSoat && filtro === `${prefijo}_sin_dato`}
          onAlternar={!esSoat ? (a) => { setFiltro(a ? (`${prefijo}_sin_dato` as FiltroDocumentos) : ""); setPagina(1); } : undefined}
        />
      </section>

      {/* Panel estadístico doble */}
      <section className="grid gap-4 lg:grid-cols-2">
        <div className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4">
          <div className="mb-3 flex items-center gap-1.5">
            <h3 className="text-sm font-semibold text-[color:var(--di-heading)]">Tramos de urgencia (clic para filtrar)</h3>
            {!esSoat && <DescriptorAyuda clave="rtmPrimeraRevision" />}
          </div>
          <ul className="flex flex-col gap-2">
            {TRAMOS.map((t) => {
              const valor = dist[t.clave] ?? 0;
              const pct = porcentaje(valor, total);
              const f = filtroPorTramo(t.clave);
              const activo = filtro === f;
              return (
                <li key={t.clave}>
                  <button
                    type="button"
                    onClick={() => { setFiltro(activo ? "" : f); setPagina(1); }}
                    className={`grid w-full grid-cols-[8.5rem_1fr_5.5rem] items-center gap-3 rounded-lg px-2 py-1 text-left text-xs transition ${
                      activo ? "bg-[color:var(--di-accent-soft)] font-semibold" : "hover:bg-[color:var(--di-accent-soft)]/50"
                    }`}
                  >
                    <span>{t.etiqueta}</span>
                    <span className="h-2.5 overflow-hidden rounded-full bg-[color:var(--di-surface-sunken,#e5e7eb)]">
                      <span
                        className={`block h-full rounded-full ${
                          t.tono === "danger" ? "bg-[var(--kit-rojo)]" : t.tono === "warning" ? "bg-[var(--kit-naranja)]" : t.tono === "success" ? "bg-[var(--kit-verde)]" : "bg-[var(--kit-gris-disco)]"
                        }`}
                        style={{ width: `${pct}%` }}
                      />
                    </span>
                    <span className="text-right tabular-nums">{valor} · {pct}%</span>
                  </button>
                </li>
              );
            })}
            {!esSoat && (
              <li>
                <button
                  type="button"
                  onClick={() => { setFiltro(filtro === "rtm_no_aplica" ? "" : "rtm_no_aplica"); setPagina(1); }}
                  className={`grid w-full grid-cols-[8.5rem_1fr_5.5rem] items-center gap-3 rounded-lg px-2 py-1 text-left text-xs transition ${
                    filtro === "rtm_no_aplica" ? "bg-[color:var(--di-accent-soft)] font-semibold" : "hover:bg-[color:var(--di-accent-soft)]/50"
                  }`}
                >
                  <span>No aplica aún</span>
                  <span className="h-2.5 overflow-hidden rounded-full bg-[color:var(--di-surface-sunken,#e5e7eb)]">
                    <span className="block h-full rounded-full bg-[var(--kit-azul)]" style={{ width: `${porcentaje(noAplicaRtm, total)}%` }} />
                  </span>
                  <span className="text-right tabular-nums">{noAplicaRtm} · {porcentaje(noAplicaRtm, total)}%</span>
                </button>
              </li>
            )}
          </ul>
        </div>

        <div className="rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4">
          <h3 className="mb-3 text-sm font-semibold text-[color:var(--di-heading)]">
            {esSoat ? "Curva de renovaciones SOAT (12 meses)" : "Calendario de vencimientos RTM (12 meses)"}
          </h3>
          <div className="grid grid-cols-3 gap-2 sm:grid-cols-4">
            {monitor.meses.map((m) => {
              const activo = mes === m.mes;
              return (
                <button
                  key={m.mes}
                  type="button"
                  onClick={() => { setMes(activo ? "" : m.mes); setPagina(1); }}
                  className={`flex flex-col gap-1 rounded-xl border p-2.5 text-left text-xs transition ${
                    activo ? "border-[color:var(--di-action)] bg-[color:var(--di-accent-soft)]" : "border-[color:var(--di-divider)] hover:border-[color:var(--di-action)]"
                  }`}
                >
                  <span className="font-medium capitalize text-[color:var(--di-text-secondary)]">{nombreMes(m.mes)}</span>
                  <span className="text-base font-bold tabular-nums">{m.vencen}</span>
                  <span className="h-1.5 w-full overflow-hidden rounded-full bg-[color:var(--di-surface-sunken,#e5e7eb)]">
                    <span className="block h-full rounded-full bg-[var(--kit-azul)]" style={{ width: `${porcentaje(m.vencen, maxMes)}%` }} />
                  </span>
                </button>
              );
            })}
          </div>
        </div>
      </section>

      {/* Sub-pills + buscador + exportar */}
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex flex-wrap items-center gap-2">
          {pills.map((p) => (
            <button
              key={p.valor || "todos"}
              type="button"
              onClick={() => { setFiltro(p.valor); setPagina(1); }}
              className={`rounded-full border px-3 py-1 text-xs font-medium transition ${
                filtro === p.valor
                  ? "border-[color:var(--di-action)] bg-[var(--kit-hover)] font-semibold text-[color:var(--di-action)]"
                  : "border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] text-[color:var(--di-text-secondary)]"
              }`}
            >
              {p.etiqueta} ({p.cuenta.toLocaleString("es-CO")})
            </button>
          ))}
          {mes && (
            <button type="button" onClick={() => setMes("")} className="rounded-full border border-[color:var(--badge-warning-border)] bg-[var(--badge-warning-bg)] px-3 py-1 text-xs font-semibold text-[color:var(--badge-warning-fg)]">
              Mes: {nombreMes(mes)} ×
            </button>
          )}
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <input
            type="search"
            value={q}
            onChange={(e) => setQ(e.target.value)}
            placeholder="Buscar placa, marca o línea…"
            aria-label="Buscar vehículo"
            className="min-h-9 w-56 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] px-3 text-xs"
          />
          {puedeGestionar && (
            <Button size="sm" variant="secondary" onClick={() => void verificar()} cargando={verificando} disabled={estado !== "ready"}>
              Verificar RUNT
            </Button>
          )}
          <a
            className="inline-flex items-center rounded-md border border-[color:var(--di-border)] px-3 py-1.5 text-xs font-medium hover:bg-[color:var(--di-accent-soft)]"
            href={enlaceExporte({ q: busqueda, doc: filtro, mes: mes || undefined, frente: tipo })}
            download
          >
            Exportar Excel {esSoat ? "SOAT" : "RTM"}
          </a>
        </div>
      </div>

      <DataTable
        ariaLabel={`Tabla detallada ${esSoat ? "SOAT" : "RTM"}`}
        columns={columnas}
        rows={listado?.filas ?? []}
        getRowKey={(v) => v.id}
        status={estado}
        emptyMessage="Ningún vehículo coincide con el filtro."
        errorMessage="No se pudo cargar la tabla de vehículos."
        onRetry={recargar}
        pagination={{ page: pagina, pageSize: TAMANO, totalCount: listado?.total ?? 0, onPageChange: setPagina }}
      />

      <EditarVencimientosModal vehiculo={editando} onClose={() => setEditando(null)} onHecho={recargar} />
    </div>
  );
}
