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
import { PanelAgregadosImpuestos } from "./PanelAgregadosImpuestos";
import { cargarSoloFlotas, consultarImpuestoExterno, textoResultadoImpuesto, type EstadoSoloFlotas } from "@/lib/flota/integraciones";
import { porcentaje, type Monitores } from "@/lib/flota/monitores";
import { MOTIVO_SIN_CIFRAS, pesos, textoImpuesto } from "@/lib/flota/pilares";

const TAMANO = 50;

/** Vista 5: Monitor Especializado de Impuesto Vehicular. */
export function VistaMonitorImpuestos({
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
  const imp = monitores.impuesto;
  const dist = monitores.impuestoDistribucion;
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

  const clave = JSON.stringify(["imp", busqueda, pilar, pagina, version]);
  useEffect(() => {
    if (!imp || imp.estado !== "ok") return;
    const control = new AbortController();
    listarVehiculos({ q: busqueda, pilar: pilar || undefined, pagina, tamano: TAMANO }, control.signal)
      .then((listado) => setResultado({ clave, listado }))
      .catch(() => { if (!control.signal.aborted) setResultado({ clave, error: true }); });
    return () => control.abort();
  }, [clave, imp, busqueda, pilar, pagina]);

  const recargar = useCallback(() => {
    setVersion((v) => v + 1);
    onMutado?.();
  }, [onMutado]);

  const consultarExterno = async () => {
    setConsultando(true);
    try {
      const r = await consultarImpuestoExterno();
      toast.show(textoResultadoImpuesto(r));
      setSolo(await cargarSoloFlotas());
      recargar();
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo consultar el impuesto.", "error");
    } finally {
      setConsultando(false);
    }
  };

  if (!imp || imp.estado !== "ok") {
    const motivo = !monitores.pilares
      ? "El monitor tributario no está activo todavía para tu compañía."
      : !imp || imp.estado === "ok"
        ? "No disponible"
        : MOTIVO_SIN_CIFRAS[imp.estado];
    return (
      <div className="rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-6">
        <p className="text-sm font-medium" role="status">{motivo}</p>
        <p className="mt-1 text-xs text-[color:var(--di-text-secondary)]">
          Si tu compañía usa el modo Solo Flotas, puedes activar las consultas externas desde{" "}
          <Link className="underline" href="/configuracion/consultas">Configuración → Consultas externas</Link>.
        </p>
      </div>
    );
  }

  const listado = resultado?.listado ?? null;
  const estado: UiStatus =
    resultado?.clave !== clave ? "loading" : resultado.error ? "error" : (listado?.filas.length ?? 0) === 0 ? "empty" : "ready";

  const barras: { clave: FiltroPilar; etiqueta: string; valor: number; color: string }[] = [
    { clave: "impuesto_al_dia", etiqueta: "Al día", valor: dist?.alDia ?? 0, color: "bg-[var(--kit-verde)]" },
    { clave: "impuesto_mora", etiqueta: "Con deuda / En mora", valor: dist?.conDeuda ?? imp.placasConDeuda, color: "bg-[var(--kit-naranja)]" },
    { clave: "impuesto_coactivo", etiqueta: "Cobro coactivo", valor: dist?.coactivo ?? imp.coactivo, color: "bg-[var(--kit-rojo)]" },
    { clave: "impuesto_sin_cobertura", etiqueta: "No aplica / Sin cobertura / Sin consultar", valor: (dist?.noAplica ?? 0) + (dist?.sinCobertura ?? 0) + (dist?.sinConsultar ?? 0), color: "bg-[var(--kit-gris-disco)]" },
  ];

  const columnas: DataTableColumn<VehiculoFlota>[] = [
    {
      key: "placa",
      header: "Placa y vehículo",
      render: (v) => (
        <div className="flex flex-col items-start gap-0.5">
          <Link href={`/activos/vehiculo/${encodeURIComponent(v.placa)}?tab=impuestos&desde=impuestos`}><Placa placa={v.placa} /></Link>
          {(v.marca || v.linea) && <span className="text-xs text-[color:var(--di-text-secondary)]">{[v.marca, v.linea].filter(Boolean).join(" ")}</span>}
        </div>
      ),
    },
    {
      key: "situacion",
      header: "Situación tributaria",
      render: (v) => {
        const t = textoImpuesto(v.impuesto);
        return <StatusBadge tone={t.tono} label={t.texto} />;
      },
    },
    {
      key: "departamento",
      header: "Departamento / Entidad",
      render: (v) => {
        const depto = v.impuesto?.departamentoNombre ?? v.impuesto?.departamentoCodigo;
        return (
          <div className="flex flex-col text-xs">
            <span className="font-medium">{depto ?? "—"}</span>
            <span className="text-[color:var(--di-text-tertiary)]">
              {depto ? `Sec. Hacienda ${depto}` : v.organismoTransito ?? "Sin entidad reportada"}
            </span>
          </div>
        );
      },
    },
    {
      key: "total",
      header: "Obligaciones pendientes",
      align: "right",
      render: (v) => <span className="font-semibold tabular-nums">{v.impuesto?.total != null ? pesos(v.impuesto.total) : "—"}</span>,
    },
    {
      key: "consulta",
      header: "Última consulta",
      render: (v) => <span className="text-xs tabular-nums text-[color:var(--di-text-secondary)]">{v.impuesto?.consultadoEn ? v.impuesto.consultadoEn.slice(0, 10) : "—"}</span>,
    },
    {
      key: "acciones",
      header: "Acciones",
      align: "right",
      render: (v) => (
        <div onClick={(e) => e.stopPropagation()}>
          <ActionsMenu
            ariaLabel={`Acciones tributarias para ${v.placa}`}
            items={[
              {
                key: "periodos",
                label: "Ver períodos (vigencias)",
                onSelect: () => setPlacaDetalle(v.placa),
              },
              {
                key: "ficha",
                label: "Abrir Ficha 360° (Impuestos)",
                onSelect: () => router.push(`/activos/vehiculo/${encodeURIComponent(v.placa)}?tab=impuestos&desde=impuestos`),
              },
            ]}
          />
        </div>
      ),
    },
  ];

  return (
    <div className="flex flex-col gap-6">
      <section aria-label="KPIs de Impuesto Vehicular" className={METRICAS_GRID_CLS}>
        <TarjetaMetrica
          etiqueta="Impuestos en mora"
          cifra={pesos(imp.total)}
          pie={`${imp.placasConDeuda.toLocaleString("es-CO")} placas con deuda`}
          colorCifra={imp.placasConDeuda > 0 ? "var(--kit-rojo)" : undefined}
          activa={pilar === "impuesto_mora"}
          onAlternar={(a) => { setPilar(a ? "impuesto_mora" : ""); setPagina(1); }}
        />
        <TarjetaMetrica
          etiqueta="En cobro coactivo"
          cifra={imp.coactivo}
          colorCifra={imp.coactivo > 0 ? "var(--kit-rojo)" : undefined}
          pie="Prioridad jurídica"
          activa={pilar === "impuesto_coactivo"}
          onAlternar={(a) => { setPilar(a ? "impuesto_coactivo" : ""); setPagina(1); }}
        />
        <TarjetaMetrica
          etiqueta="Al día / No aplica"
          cifra={(dist?.alDia ?? 0) + (dist?.noAplica ?? 0)}
          pie={`${dist?.alDia ?? 0} al día · ${dist?.noAplica ?? 0} servicio público`}
          activa={pilar === "impuesto_al_dia"}
          onAlternar={(a) => { setPilar(a ? "impuesto_al_dia" : ""); setPagina(1); }}
        />
        <TarjetaMetrica
          etiqueta="Sin cobertura / Pendientes"
          cifra={(dist?.sinCobertura ?? 0) + (dist?.sinConsultar ?? 0)}
          pie={`${dist?.sinConsultar ?? 0} sin consulta previa`}
          activa={pilar === "impuesto_sin_cobertura"}
          onAlternar={(a) => { setPilar(a ? "impuesto_sin_cobertura" : ""); setPagina(1); }}
        />
      </section>

      <section className="rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4">
        <h3 className="mb-3 text-sm font-semibold text-[color:var(--di-heading)]">Distribución por situación tributaria</h3>
        <ul className="flex flex-col gap-2">
          {barras.map((b) => {
            const pct = porcentaje(b.valor, total);
            const activo = pilar === b.clave;
            return (
              <li key={b.clave}>
                <button
                  type="button"
                  onClick={() => { setPilar(activo ? "" : b.clave); setPagina(1); }}
                  className={`grid w-full grid-cols-[14rem_1fr_6rem] items-center gap-3 rounded-lg px-2 py-1 text-left text-xs ${
                    activo ? "bg-[color:var(--di-accent-soft)] font-semibold" : "hover:bg-[color:var(--di-accent-soft)]/50"
                  }`}
                >
                  <span>{b.etiqueta}</span>
                  <span className="h-2.5 overflow-hidden rounded-full bg-[color:var(--di-surface-sunken,#e5e7eb)]">
                    <span className={`block h-full rounded-full ${b.color}`} style={{ width: `${pct}%` }} />
                  </span>
                  <span className="text-right tabular-nums">{b.valor} · {pct}%</span>
                </button>
              </li>
            );
          })}
        </ul>
      </section>

      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex flex-wrap gap-2">
          {[
            { v: "" as FiltroPilar, l: "Todos" },
            { v: "impuesto_mora" as FiltroPilar, l: "En mora" },
            { v: "impuesto_coactivo" as FiltroPilar, l: "Cobro coactivo" },
            { v: "impuesto_al_dia" as FiltroPilar, l: "Al día" },
            { v: "impuesto_sin_cobertura" as FiltroPilar, l: "No aplica / Sin cobertura" },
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
          {puedeGestionar && solo?.habilitada && solo.impuestoDisponible && (
            <Button size="sm" variant="secondary" onClick={() => void consultarExterno()} cargando={consultando}>
              Consultar impuesto ({Math.max(0, solo.topeDiario - solo.consumoHoy)} cupo)
            </Button>
          )}
          <a
            className="inline-flex items-center rounded-md border border-[color:var(--di-border)] px-3 py-1.5 text-xs font-medium hover:bg-[color:var(--di-accent-soft)]"
            href={enlaceExporte({ q: busqueda, pilar: pilar || undefined, frente: "impuestos" })}
            download
          >
            Exportar Excel Impuestos
          </a>
        </div>
      </div>

      <PanelAgregadosImpuestos placaDetalle={placaDetalle} onCerrarDetalle={() => setPlacaDetalle(null)} />

      <DataTable
        ariaLabel="Tabla detallada de Impuesto Vehicular"
        columns={columnas}
        rows={listado?.filas ?? []}
        getRowKey={(v) => v.id}
        onRowClick={(v) => setPlacaDetalle(v.placa)}
        status={estado}
        emptyMessage="Ningún vehículo coincide con el filtro tributario."
        errorMessage="No se pudo cargar el monitor de impuestos."
        onRetry={recargar}
        pagination={{ page: pagina, pageSize: TAMANO, totalCount: listado?.total ?? 0, onPageChange: setPagina }}
      />
    </div>
  );
}
