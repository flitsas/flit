"use client";

import { useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { ActionsMenu } from "@flit/ui/ActionsMenu";
import { Button } from "@flit/ui/Button";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { Placa } from "@flit/ui/Placa";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import type { UiStatus } from "@flit/ui/UiStateBoundary";
import { useToast } from "@/components/Toast";
import { AgregarPlacasModal } from "@/components/flota/AgregarPlacasModal";
import { CargarVencimientosModal } from "@/components/flota/CargarVencimientosModal";
import { EditarVencimientosModal } from "@/components/flota/EditarVencimientosModal";
import { ApiError } from "@/lib/api";
import {
  listarVehiculos,
  quitarVehiculo,
  verificarDocumentos,
  type EstadoDocumento,
  type FiltroDocumentos,
  type ListadoFlota,
  type VehiculoFlota,
} from "@/lib/flota/api";
import { enlaceConstanciaFlota, enlaceConstanciaPlaca, enlaceExporte } from "@/lib/flota/archivos";
import { nombreMes, type Monitores } from "@/lib/flota/monitores";
import { textoComparendos, textoImpuesto } from "@/lib/flota/pilares";
import { textoVencimiento } from "@/lib/flota/vencimientos";

const TONO: Record<EstadoDocumento["clave"], StatusTone> = { vencido: "danger", por_vencer: "warning", vigente: "success", sin_dato: "neutral", no_aplica_aun: "neutral" };
const TAMANO = 50;

function fecha(iso: string | null): string {
  if (!iso) return "—";
  const [a, m, d] = iso.split("-");
  return `${d}/${m}/${a}`;
}

function estadoGlobal(v: VehiculoFlota): { tono: StatusTone; texto: string } {
  const bloqueado =
    v.soat.clave === "vencido" ||
    v.rtm.clave === "vencido" ||
    v.documentosResultado === "otro_propietario" ||
    v.estadoActivo === "por_aclarar" ||
    (v.comparendos?.coactivo ?? 0) > 0 ||
    v.impuesto?.situacion === "COACTIVO";
  if (bloqueado) return { tono: "danger", texto: "Bloqueado" };
  const preventivo =
    v.soat.clave === "por_vencer" ||
    v.rtm.clave === "por_vencer" ||
    (v.comparendos?.pendientes ?? 0) > 0 ||
    v.impuesto?.conDeuda === true;
  if (preventivo) return { tono: "warning", texto: "Preventivo" };
  return { tono: "success", texto: "Apto" };
}

/** Vista 2: Matriz Maestra Consolidada Flota 360° por placa. */
export function VistaFlota360({
  puedeGestionar,
  monitores,
  filtroInicial = "",
  mesInicial = "",
  onLimpiarMes,
  onMutado,
}: {
  puedeGestionar: boolean;
  monitores: Monitores;
  filtroInicial?: FiltroDocumentos;
  mesInicial?: string;
  onLimpiarMes?: () => void;
  onMutado?: () => void;
}) {
  const router = useRouter();
  const toast = useToast();
  const [q, setQ] = useState("");
  const [busqueda, setBusqueda] = useState("");
  const [doc, setDoc] = useState<FiltroDocumentos>(filtroInicial);
  const [mes, setMes] = useState<string>(mesInicial);
  const [pagina, setPagina] = useState(1);
  const [version, setVersion] = useState(0);
  const [resultado, setResultado] = useState<{ clave: string; listado?: ListadoFlota; error?: boolean } | null>(null);
  const [modal, setModal] = useState<"alta" | "carga" | null>(null);
  const [editando, setEditando] = useState<VehiculoFlota | null>(null);
  const [verificando, setVerificando] = useState(false);

  useEffect(() => {
    const t = setTimeout(() => {
      setBusqueda(q);
      setPagina(1);
    }, 300);
    return () => clearTimeout(t);
  }, [q]);

  const clave = JSON.stringify([busqueda, doc, mes, pagina, version]);
  useEffect(() => {
    const control = new AbortController();
    listarVehiculos({ q: busqueda, doc, mes: mes || undefined, pagina, tamano: TAMANO }, control.signal)
      .then((listado) => setResultado({ clave, listado }))
      .catch(() => {
        if (!control.signal.aborted) setResultado({ clave, error: true });
      });
    return () => control.abort();
  }, [clave, busqueda, doc, mes, pagina]);

  const recargar = useCallback(() => {
    setVersion((v) => v + 1);
    onMutado?.();
  }, [onMutado]);

  const listado = resultado?.listado ?? null;
  const estado: UiStatus =
    resultado?.clave !== clave ? "loading" : resultado.error ? "error" : (listado?.filas.length ?? 0) === 0 ? "empty" : "ready";

  const verificar = async () => {
    const placas = (listado?.filas ?? []).map((v) => v.placa);
    if (placas.length === 0) return;
    setVerificando(true);
    try {
      const r = await verificarDocumentos(placas);
      toast.show(`RUNT verificado: ${r.actualizados} actualizadas, ${r.sinDatos} sin datos${r.errores ? `, ${r.errores} con error` : ""}.`, r.errores ? "error" : "success");
      recargar();
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo verificar en el RUNT.", "error");
    } finally {
      setVerificando(false);
    }
  };

  const quitar = async (v: VehiculoFlota) => {
    if (!window.confirm(`¿Quitar la placa ${v.placa} de la flota?`)) return;
    try {
      await quitarVehiculo(v.id);
      toast.show(`La placa ${v.placa} salió de la flota.`);
      recargar();
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo quitar el vehículo.", "error");
    }
  };

  const amp = monitores.resumenAmpliado;
  const subPills: { valor: FiltroDocumentos; etiqueta: string; cuenta?: number }[] = [
    { valor: "", etiqueta: "Todos", cuenta: monitores.resumen.vehiculos },
    { valor: "vencidos", etiqueta: "Bloqueados / Vencidos", cuenta: amp?.bloqueados ?? monitores.resumen.soatVencidos + monitores.resumen.rtmVencidos },
    { valor: "por_vencer", etiqueta: "Preventivo (≤ 30d)", cuenta: amp?.preventivos },
    { valor: "al_dia", etiqueta: "Al día", cuenta: monitores.resumen.alDia },
    { valor: "propios", etiqueta: "Activos propios" },
    { valor: "administrados", etiqueta: "Administrados" },
    { valor: "sin_conciliar", etiqueta: "Sin conciliar", cuenta: amp?.sinConciliar },
    { valor: "sin_dato", etiqueta: "Sin fechas", cuenta: monitores.resumen.sinFechas },
  ];

  const columnas: DataTableColumn<VehiculoFlota>[] = [
    {
      key: "placa",
      header: "Placa y vehículo",
      render: (v) => (
        <div className="flex flex-col items-start gap-1">
          <Link href={`/activos/vehiculo/${encodeURIComponent(v.placa)}?tab=resumen&desde=flota360`} className="hover:opacity-85">
            <Placa placa={v.placa} />
          </Link>
          {(v.marca || v.linea) && (
            <span className="text-xs text-[color:var(--di-text-secondary)]">{[v.marca, v.linea].filter(Boolean).join(" ")}</span>
          )}
          {v.documentosResultado === "otro_propietario" && (
            <StatusBadge tone="warning" label="Otro propietario" />
          )}
        </div>
      ),
    },
    {
      key: "soat",
      header: "SOAT",
      render: (v) => (
        <div className="flex flex-col items-start gap-1">
          <StatusBadge tone={TONO[v.soat.clave]} label={textoVencimiento(v.soat)} />
          <span className="text-xs text-[color:var(--di-text-tertiary)]">{fecha(v.soatVence)}</span>
        </div>
      ),
    },
    {
      key: "rtm",
      header: "RTM",
      render: (v) => (
        <div className="flex flex-col items-start gap-1">
          <StatusBadge tone={TONO[v.rtm.clave]} label={textoVencimiento(v.rtm)} />
          <span className="text-xs text-[color:var(--di-text-tertiary)]">{fecha(v.rtmVence)}</span>
        </div>
      ),
    },
    {
      key: "impuesto",
      header: "Impuesto",
      render: (v) => {
        const t = textoImpuesto(v.impuesto);
        return (
          <div className="flex flex-col items-start gap-1">
            <StatusBadge tone={t.tono} label={t.texto} />
            {t.detalle && <span className="text-xs text-[color:var(--di-text-tertiary)]">{t.detalle}</span>}
          </div>
        );
      },
    },
    {
      key: "comparendos",
      header: "Multas (SIMIT)",
      render: (v) => {
        const t = textoComparendos(v.comparendos);
        return (
          <div className="flex flex-col items-start gap-1">
            <StatusBadge tone={t.tono} label={t.texto} />
            {t.detalle && <span className="text-xs text-[color:var(--di-text-tertiary)]">{t.detalle}</span>}
          </div>
        );
      },
    },
    {
      key: "global",
      header: "Estado Global",
      render: (v) => {
        const g = estadoGlobal(v);
        return <StatusBadge tone={g.tono} label={g.texto} />;
      },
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
              label: "Abrir Ficha 360°",
              onSelect: () => router.push(`/activos/vehiculo/${encodeURIComponent(v.placa)}?tab=resumen&desde=flota360`),
            },
            {
              key: "pdf",
              label: "Constancia PDF",
              onSelect: () => window.open(enlaceConstanciaPlaca(v.placa), "_blank", "noopener,noreferrer"),
            },
            ...(puedeGestionar
              ? [
                  { key: "fechas", label: "Editar fechas SOAT/RTM", onSelect: () => setEditando(v) },
                  { key: "quitar", label: "Quitar de la flota", tone: "danger" as const, onSelect: () => void quitar(v) },
                ]
              : []),
          ]}
        />
      ),
    },
  ];

  return (
    <div className="flex flex-col gap-4">
      {/* Sub-pills */}
      <div className="flex flex-wrap items-center gap-2">
        {subPills.map((p) => (
          <button
            key={p.valor || "todos"}
            type="button"
            onClick={() => {
              setDoc(p.valor);
              setPagina(1);
            }}
            className={`inline-flex items-center gap-1.5 rounded-full border px-3 py-1.5 text-xs font-medium transition ${
              doc === p.valor
                ? "border-[color:var(--di-action)] bg-[var(--kit-hover)] font-semibold text-[color:var(--di-action)]"
                : "border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] text-[color:var(--di-text-secondary)] hover:bg-[color:var(--di-accent-soft)]"
            }`}
          >
            <span>{p.etiqueta}</span>
            {p.cuenta !== undefined && <span className="tabular-nums opacity-80">({p.cuenta.toLocaleString("es-CO")})</span>}
          </button>
        ))}
        {mes && (
          <button
            type="button"
            onClick={() => {
              setMes("");
              onLimpiarMes?.();
            }}
            className="inline-flex items-center gap-1 rounded-full border border-[color:var(--badge-warning-border)] bg-[var(--badge-warning-bg)] px-3 py-1.5 text-xs font-semibold text-[color:var(--badge-warning-fg)]"
          >
            Mes: {nombreMes(mes)} ×
          </button>
        )}
      </div>

      {/* Buscador y acciones */}
      <div className="flex flex-wrap items-center justify-between gap-3">
        <input
          type="search"
          value={q}
          onChange={(e) => setQ(e.target.value)}
          placeholder="Buscar por placa, marca o línea…"
          aria-label="Buscar vehículo"
          className="min-h-10 w-72 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] px-3 text-sm"
        />
        <div className="flex flex-wrap gap-2">
          <a
            className="inline-flex items-center rounded-md border border-[color:var(--di-border)] px-3 py-2 text-xs font-medium hover:bg-[color:var(--di-accent-soft)]"
            href={enlaceExporte({ q: busqueda, doc, mes: mes || undefined, frente: "flota360" })}
            download
          >
            Excel 360° (.xlsx)
          </a>
          <a
            className="inline-flex items-center rounded-md border border-[color:var(--di-border)] px-3 py-2 text-xs font-medium hover:bg-[color:var(--di-accent-soft)]"
            href={enlaceConstanciaFlota({ q: busqueda, doc, mes: mes || undefined })}
            target="_blank"
            rel="noreferrer"
          >
            Constancia PDF
          </a>
          {puedeGestionar && (
            <>
              <Button size="sm" variant="secondary" onClick={() => void verificar()} cargando={verificando} disabled={estado !== "ready"}>
                Verificar en RUNT
              </Button>
              <Button size="sm" variant="secondary" onClick={() => setModal("carga")}>
                Cargar vencimientos
              </Button>
              <Button size="sm" onClick={() => setModal("alta")}>
                + Agregar vehículos
              </Button>
            </>
          )}
        </div>
      </div>

      <DataTable
        ariaLabel="Matriz maestra Flota 360°"
        columns={columnas}
        rows={listado?.filas ?? []}
        getRowKey={(v) => v.id}
        status={estado}
        emptyMessage="Ningún vehículo coincide con el filtro."
        errorMessage="No se pudo cargar la matriz Flota 360°."
        onRetry={recargar}
        pagination={{ page: pagina, pageSize: TAMANO, totalCount: listado?.total ?? 0, onPageChange: setPagina }}
      />

      <AgregarPlacasModal open={modal === "alta"} onClose={() => setModal(null)} onHecho={recargar} />
      <CargarVencimientosModal open={modal === "carga"} onClose={() => setModal(null)} onHecho={recargar} />
      <EditarVencimientosModal vehiculo={editando} onClose={() => setEditando(null)} onHecho={recargar} />
    </div>
  );
}
