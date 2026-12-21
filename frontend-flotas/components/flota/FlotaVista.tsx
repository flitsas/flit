"use client";

import Link from "next/link";
import { useCallback, useEffect, useState } from "react";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { Placa } from "@flit/ui/Placa";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import type { UiStatus } from "@flit/ui/UiStateBoundary";
import { useToast } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import {
  cargarExposicion,
  cargarResumen,
  listarVehiculos,
  quitarVehiculo,
  verificarDocumentos,
  type EstadoDocumento,
  type FiltroDocumentos,
  type ListadoFlota,
  type ResumenFlota,
  type VehiculoFlota,
} from "@/lib/flota/api";
import { enlaceConstanciaFlota, enlaceConstanciaPlaca, enlaceExporte } from "@/lib/flota/archivos";
import { tarjetasExposicion, textoComparendos, textoImpuesto, type ExposicionFlota } from "@/lib/flota/pilares";
import { textoVencimiento } from "@/lib/flota/vencimientos";
import { AgregarPlacasModal } from "./AgregarPlacasModal";
import { CargarVencimientosModal } from "./CargarVencimientosModal";
import { EditarVencimientosModal } from "./EditarVencimientosModal";

const TONO: Record<EstadoDocumento["clave"], StatusTone> = { vencido: "danger", por_vencer: "warning", vigente: "success", sin_dato: "neutral", no_aplica_aun: "neutral" };

const FILTROS: { valor: FiltroDocumentos; etiqueta: string }[] = [
  { valor: "", etiqueta: "Todos" },
  { valor: "vencidos", etiqueta: "Con documentos vencidos" },
  { valor: "por_vencer", etiqueta: "Por vencer" },
  { valor: "sin_dato", etiqueta: "Sin fechas" },
];

const TAMANO = 50;

function fecha(iso: string | null): string {
  if (!iso) return "—";
  const [a, m, d] = iso.split("-");
  return `${d}/${m}/${a}`;
}

function Documento({ estado, vence }: { estado: EstadoDocumento; vence: string | null }) {
  return (
    <div className="flex flex-col items-start gap-1">
      <StatusBadge tone={TONO[estado.clave]} label={textoVencimiento(estado)} />
      <span className="text-xs text-[color:var(--di-text-tertiary)]">{fecha(vence)}</span>
    </div>
  );
}

/** Flota: KPIs, filtros por documentos, tabla de vehículos y las acciones de alta, baja y vencimientos. */
export function FlotaVista({ puedeGestionar }: { puedeGestionar: boolean }) {
  const toast = useToast();
  const [resumen, setResumen] = useState<ResumenFlota | null>(null);
  // El resultado lleva la consulta que lo produjo: si no coincide con la actual, la pantalla está cargando.
  const [resultado, setResultado] = useState<{ clave: string; listado?: ListadoFlota; error?: boolean } | null>(null);
  const [q, setQ] = useState("");
  const [busqueda, setBusqueda] = useState("");
  const [doc, setDoc] = useState<FiltroDocumentos>("");
  const [pagina, setPagina] = useState(1);
  const [version, setVersion] = useState(0);
  const [modal, setModal] = useState<"alta" | "carga" | null>(null);
  const [editando, setEditando] = useState<VehiculoFlota | null>(null);
  const [verificando, setVerificando] = useState(false);
  const [exposicion, setExposicion] = useState<ExposicionFlota | null>(null);

  // La búsqueda espera a que se deje de escribir.
  useEffect(() => {
    const t = setTimeout(() => { setBusqueda(q); setPagina(1); }, 300);
    return () => clearTimeout(t);
  }, [q]);

  const clave = JSON.stringify([busqueda, doc, pagina, version]);
  useEffect(() => {
    const control = new AbortController();
    Promise.all([cargarResumen(), listarVehiculos({ q: busqueda, doc, pagina, tamano: TAMANO }, control.signal)])
      .then(([r, l]) => { setResumen(r); setResultado({ clave, listado: l }); })
      .catch((e: unknown) => {
        if (control.signal.aborted) return;
        setResultado({ clave, error: true });
        if (e instanceof ApiError && e.status === 403) toast.show(e.message, "error");
      });
    return () => control.abort();
  }, [clave, busqueda, doc, pagina, toast]);

  // Las cifras de toda la flota llegan aparte: si tardan o fallan, la tabla ya está en pantalla.
  useEffect(() => {
    const control = new AbortController();
    cargarExposicion(control.signal)
      .then((r) => setExposicion(r.habilitado ? r.exposicion : null))
      .catch(() => { if (!control.signal.aborted) setExposicion(null); });
    return () => control.abort();
  }, [version]);

  const listado = resultado?.listado ?? null;
  const estado: UiStatus = resultado?.clave !== clave ? "loading" : resultado.error ? "error" : (listado?.filas.length ?? 0) === 0 ? "empty" : "ready";

  const recargar = useCallback(() => setVersion((v) => v + 1), []);

  /** Verifica en el RUNT las placas que se ven en la página (hasta 50). */
  const verificar = async () => {
    const placas = (listado?.filas ?? []).map((v) => v.placa);
    if (placas.length === 0) return;
    setVerificando(true);
    try {
      const r = await verificarDocumentos(placas);
      toast.show(`Verificadas en el RUNT: ${r.actualizados} actualizadas, ${r.sinDatos} sin datos${r.errores ? `, ${r.errores} con error (se pueden reintentar)` : ""}.`, r.errores ? "error" : "success");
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

  const columnas: DataTableColumn<VehiculoFlota>[] = [
    { key: "placa", header: "Placa", render: (v) => <Placa placa={v.placa} /> },
    { key: "soat", header: "SOAT", render: (v) => <Documento estado={v.soat} vence={v.soatVence} /> },
    { key: "rtm", header: "Revisión técnico-mecánica", render: (v) => <Documento estado={v.rtm} vence={v.rtmVence} /> },
    {
      key: "origen",
      header: "Fuente",
      render: (v) => (v.documentosAt ? (v.documentosOrigen === "plataforma" ? "Verificado en RUNT" : "Cargado por la empresa") : "—"),
    },
  ];
  columnas.push({ key: "constancia", header: "", align: "right", render: (v) => <a className="text-sm underline" href={enlaceConstanciaPlaca(v.placa)} target="_blank" rel="noreferrer">Constancia</a> });
  if (listado?.pilares) {
    columnas.splice(3, 0,
      {
        key: "comparendos",
        header: "Comparendos pendientes",
        render: (v) => {
          const t = textoComparendos(v.comparendos);
          return <div className="flex flex-col items-start gap-1"><StatusBadge tone={t.tono} label={t.texto} />{t.detalle && <span className="text-xs text-[color:var(--di-text-tertiary)]">{t.detalle}</span>}</div>;
        },
      },
      {
        key: "impuesto",
        header: "Impuesto vehicular",
        render: (v) => {
          const t = textoImpuesto(v.impuesto);
          return <div className="flex flex-col items-start gap-1"><StatusBadge tone={t.tono} label={t.texto} />{t.detalle && <span className="text-xs text-[color:var(--di-text-tertiary)]">{t.detalle}</span>}</div>;
        },
      },
    );
    columnas.push({ key: "ficha", header: "", align: "right", render: (v) => <Link className="text-sm underline" href={`/activos/vehiculo/${v.placa}`}>Ver ficha</Link> });
  }
  if (puedeGestionar) {
    columnas.push({
      key: "acciones",
      header: "",
      align: "right",
      render: (v) => (
        <div className="flex justify-end gap-2">
          <Button size="sm" variant="ghost" onClick={() => setEditando(v)}>Fechas</Button>
          <Button size="sm" variant="ghost" onClick={() => void quitar(v)}>Quitar</Button>
        </div>
      ),
    });
  }

  return (
    <>
      <CabeceraModulo
        titulo="Flota"
        descripcion="Los vehículos de tu compañía y los vencimientos de su SOAT y revisión técnico-mecánica."
        acciones={
          <div className="flex flex-wrap gap-2">
            <a className="inline-flex items-center rounded-md border px-3 py-2 text-sm" href={enlaceExporte({ q: busqueda, doc })} download>Exportar Excel</a>
            <a className="inline-flex items-center rounded-md border px-3 py-2 text-sm" href={enlaceConstanciaFlota({ q: busqueda, doc })} target="_blank" rel="noreferrer">Constancia PDF</a>
            {puedeGestionar && (<>
              <Button variant="secondary" onClick={() => void verificar()} cargando={verificando} disabled={estado !== "ready"}>Verificar en el RUNT</Button>
              <Button variant="secondary" onClick={() => setModal("carga")}>Cargar vencimientos</Button>
              <Button onClick={() => setModal("alta")}>Agregar placas</Button>
            </>)}
          </div>
        }
      />
      <div className={METRICAS_GRID_CLS}>
        <TarjetaMetrica etiqueta="Vehículos" cifra={resumen?.vehiculos ?? "—"} pendiente={!resumen} />
        <TarjetaMetrica etiqueta="Con documentos vencidos" cifra={resumen?.vencidos ?? "—"} colorCifra="var(--kit-rojo)" activa={doc === "vencidos"} onAlternar={(s) => { setDoc(s ? "vencidos" : ""); setPagina(1); }} pendiente={!resumen} />
        <TarjetaMetrica etiqueta={`Por vencer (${resumen?.avisoDias ?? 30} días)`} cifra={resumen?.porVencer ?? "—"} activa={doc === "por_vencer"} onAlternar={(s) => { setDoc(s ? "por_vencer" : ""); setPagina(1); }} pendiente={!resumen} />
        <TarjetaMetrica etiqueta="Sin fechas" cifra={resumen?.sinDato ?? "—"} activa={doc === "sin_dato"} onAlternar={(s) => { setDoc(s ? "sin_dato" : ""); setPagina(1); }} pendiente={!resumen} />
      </div>
      {exposicion && (() => {
        const t = tarjetasExposicion(exposicion);
        return (
          <section aria-label="Exposición de la flota" className={METRICAS_GRID_CLS}>
            <TarjetaMetrica etiqueta="Comparendos por pagar" cifra={t.comparendos.cifra} pie={t.comparendos.pie} colorCifra={exposicion.comparendosCoactivo > 0 ? "var(--kit-rojo)" : undefined} />
            <TarjetaMetrica etiqueta="Vehículos con impuesto en mora" cifra={t.impuesto.cifra} pie={t.impuesto.pie} />
          </section>
        );
      })()}
      <div className="flex flex-wrap items-center gap-3">
        <input
          type="search"
          value={q}
          onChange={(e) => setQ(e.target.value)}
          placeholder="Buscar placa"
          aria-label="Buscar placa"
          className="min-h-11 w-60 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] px-3 text-sm"
        />
        <select
          value={doc}
          onChange={(e) => { setDoc(e.target.value as FiltroDocumentos); setPagina(1); }}
          aria-label="Filtrar por documentos"
          className="min-h-11 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] px-3 text-sm"
        >
          {FILTROS.map((f) => <option key={f.valor} value={f.valor}>{f.etiqueta}</option>)}
        </select>
      </div>
      <DataTable
        ariaLabel="Vehículos de la flota"
        columns={columnas}
        rows={listado?.filas ?? []}
        getRowKey={(v) => v.id}
        status={estado}
        emptyMessage={doc || busqueda ? "Ningún vehículo coincide con el filtro." : "Aún no hay vehículos en la flota. Agrega las placas para empezar."}
        errorMessage="No se pudo cargar la flota."
        onRetry={recargar}
        pagination={{ page: pagina, pageSize: TAMANO, totalCount: listado?.total ?? 0, onPageChange: setPagina }}
      />
      <AgregarPlacasModal open={modal === "alta"} onClose={() => setModal(null)} onHecho={recargar} />
      <CargarVencimientosModal open={modal === "carga"} onClose={() => setModal(null)} onHecho={recargar} />
      <EditarVencimientosModal vehiculo={editando} onClose={() => setEditando(null)} onHecho={recargar} />
    </>
  );
}
