"use client";

import { useCallback, useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { Placa } from "@flit/ui/Placa";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import type { UiStatus } from "@flit/ui/UiStateBoundary";
import { cargarIndicadores, type Indicadores } from "@/lib/contratos/api";
import { cargarDatosActivos, cargarResumenActivos, listarActivos, type ActivoFila, type ListadoActivos, type ResumenActivos } from "@/lib/activos/api";
import { ESTADOS_ACTIVO, ESTADO_ACTIVO_TEXTO } from "@/lib/activos/catalogos";
import { activosDeTabla } from "@/lib/activos/lectura";
import { porcentaje } from "@/lib/flota/monitores";
import { BarraActivos } from "./BarraActivos";
import { DescriptorAyuda } from "@/components/ui/DescriptorAyuda";
import { CargaArchivoModal } from "./CargaArchivoModal";
import { BadgeNivel, CAMPO, pesos } from "./utiles";

const TAMANO = 50;

/** Activos 2.0: riesgo por vehículo, Costo conocido 12m, barras interactivas de motivos e indicadores gerenciales clicables. */
export function ActivosVista({ puedeGestionar }: { puedeGestionar: boolean }) {
  const router = useRouter();
  const [resumen, setResumen] = useState<ResumenActivos | null>(null);
  const [resultado, setResultado] = useState<{ clave: string; listado?: ListadoActivos; error?: boolean } | null>(null);
  const [q, setQ] = useState("");
  const [busqueda, setBusqueda] = useState("");
  const [nivel, setNivel] = useState("");
  const [estado, setEstado] = useState("");
  const [motivo, setMotivo] = useState("");
  const [grupo, setGrupo] = useState<"" | "propios" | "administrados">("");
  const [pagina, setPagina] = useState(1);
  const [version, setVersion] = useState(0);
  const [carga, setCarga] = useState(false);
  const [ind, setInd] = useState<Indicadores | null>(null);

  useEffect(() => {
    void cargarIndicadores().then(setInd).catch(() => undefined);
  }, []);

  useEffect(() => {
    const t = setTimeout(() => { setBusqueda(q); setPagina(1); }, 300);
    return () => clearTimeout(t);
  }, [q]);

  const clave = JSON.stringify([busqueda, nivel, estado, motivo, grupo, pagina, version]);
  useEffect(() => {
    const control = new AbortController();
    Promise.all([
      cargarResumenActivos(grupo || undefined, control.signal),
      listarActivos({ q: busqueda, nivel, estado, motivo, grupo: grupo || undefined, pagina, tamano: TAMANO }, control.signal),
    ])
      .then(([r, l]) => { setResumen(r); setResultado({ clave, listado: l }); })
      .catch(() => { if (!control.signal.aborted) setResultado({ clave, error: true }); });
    return () => control.abort();
  }, [clave, busqueda, nivel, estado, motivo, grupo, pagina]);

  const recargar = useCallback(() => setVersion((v) => v + 1), []);
  const listado = resultado?.listado ?? null;
  const status: UiStatus =
    resultado?.clave !== clave ? "loading" : resultado.error ? "error" : (listado?.filas.length ?? 0) === 0 ? "empty" : "ready";

  const columnas: DataTableColumn<ActivoFila>[] = [
    { key: "placa", header: "Placa", render: (a) => <Placa placa={a.placa} /> },
    { key: "vehiculo", header: "Vehículo", render: (a) => [a.marca, a.linea].filter(Boolean).join(" ") || "—" },
    {
      key: "titularidad",
      header: "Titularidad RUNT",
      render: (a) =>
        a.esActivoPropio === false
          ? <StatusBadge tone="warning" label="Administrado" />
          : <StatusBadge tone="success" label="Activo propio" />,
    },
    { key: "estado", header: "Estado", render: (a) => ESTADO_ACTIVO_TEXTO[a.estado] },
    { key: "riesgo", header: "Riesgo", render: (a) => <BadgeNivel nivel={a.nivel} /> },
    { key: "costo", header: "Costo 12m", align: "right", render: (a) => (a.costo12m ? pesos(a.costo12m) : "—") },
    { key: "motivos", header: "Por qué", render: (a) => (a.motivos.length ? a.motivos.map((m) => m.texto).join(" · ") : "—") },
  ];

  const filtrarNivel = (n: string) => (s: boolean) => { setNivel(s ? n : ""); setPagina(1); };
  const motivos = resumen?.motivos ?? [];
  const motivoActivo = motivos.find((m) => m.clave === motivo);
  const costo = resumen?.costo12m;
  const totalCosto = (costo?.total ?? 0) + (ind?.exposicion.valor ?? 0);

  return (
    <div className="flex flex-col gap-5 pb-8">
      <CabeceraModulo
        titulo="Activos"
        descripcion="El riesgo de cada vehículo para la empresa propietaria: documentos, siniestros, costos y conciliación del inventario."
        acciones={puedeGestionar ? <Button onClick={() => setCarga(true)}>Cargar datos del activo</Button> : undefined}
      />
      <BarraActivos />

      {/* Separador Patrimonio Propio vs. Flota Administrada (§2.2, §2.8) */}
      <div className="flex flex-wrap items-center gap-2">
        {(
          [
            { v: "" as const, l: "Todo el universo", c: (resumen?.propios ?? 0) + (resumen?.administrados ?? 0) || resumen?.total },
            { v: "propios" as const, l: "Activos propios (Patrimonio)", c: resumen?.propios },
            { v: "administrados" as const, l: "Administrados en flota", c: resumen?.administrados },
          ]
        ).map((opt) => (
          <button
            key={opt.v || "todos"}
            type="button"
            onClick={() => { setGrupo(opt.v); setPagina(1); }}
            className={`inline-flex items-center gap-1.5 rounded-full border px-3.5 py-1.5 text-xs font-medium transition ${
              grupo === opt.v
                ? "border-[color:var(--di-action)] bg-[var(--kit-hover)] font-semibold text-[color:var(--di-action)]"
                : "border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] text-[color:var(--di-text-secondary)] hover:bg-[color:var(--di-accent-soft)]"
            }`}
          >
            <span>{opt.l}</span>
            {opt.c !== undefined && <span className="tabular-nums opacity-85">({opt.c.toLocaleString("es-CO")})</span>}
          </button>
        ))}
      </div>

      {/* KPIs de riesgo */}
      <div className={METRICAS_GRID_CLS}>
        <TarjetaMetrica etiqueta="Vehículos" cifra={resumen?.total ?? "—"} pendiente={!resumen} />
        <TarjetaMetrica etiqueta="Riesgo alto" cifra={resumen?.alto ?? "—"} colorCifra="var(--kit-rojo)" activa={nivel === "alto"} onAlternar={filtrarNivel("alto")} pendiente={!resumen} />
        <TarjetaMetrica etiqueta="Riesgo medio" cifra={resumen?.medio ?? "—"} activa={nivel === "medio"} onAlternar={filtrarNivel("medio")} pendiente={!resumen} />
        <TarjetaMetrica etiqueta="Sin alertas" cifra={resumen?.bajo ?? "—"} activa={nivel === "bajo"} onAlternar={filtrarNivel("bajo")} pendiente={!resumen} />
      </div>

      {/* Panel Costo conocido 12 meses + Ranking interactivo de motivos */}
      <section className="grid gap-4 lg:grid-cols-2">
        <div className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4">
          <div className="flex items-center gap-1.5">
            <p className="text-xs font-medium text-[color:var(--di-text-secondary)]">Costo conocido en los últimos 12 meses</p>
            <DescriptorAyuda clave="costo12m" />
          </div>
          <p className="mt-1 text-2xl font-bold tabular-nums text-[color:var(--di-heading)]">{pesos(totalCosto)}</p>
          <p className="mt-1 text-xs text-[color:var(--di-text-tertiary)]">
            Suma de comparendos activos, siniestros netos tras indemnización y mantenimientos registrados.
          </p>
          <dl className="mt-4 grid grid-cols-3 gap-2 border-t border-[color:var(--di-divider)] pt-3 text-xs">
            <div>
              <dt className="text-[color:var(--di-text-tertiary)]">Comparendos</dt>
              <dd className="mt-0.5 font-semibold tabular-nums">{pesos(ind?.exposicion.valor ?? 0)}</dd>
            </div>
            <div>
              <dt className="text-[color:var(--di-text-tertiary)]">Siniestros neto</dt>
              <dd className="mt-0.5 font-semibold tabular-nums">{pesos(costo?.siniestrosNeto ?? 0)}</dd>
            </div>
            <div>
              <dt className="text-[color:var(--di-text-tertiary)]">Mantenimiento</dt>
              <dd className="mt-0.5 font-semibold tabular-nums">{pesos(costo?.mantenimiento ?? 0)}</dd>
            </div>
          </dl>
        </div>

        <div className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4">
          <div className="flex items-center gap-1.5">
            <h3 className="text-sm font-semibold text-[color:var(--di-heading)]">Por qué: Lo que más pesa en el riesgo de la flota</h3>
            <DescriptorAyuda clave="riesgoAlto" />
          </div>
          <p className="mb-3 text-xs text-[color:var(--di-text-tertiary)]">Haz clic en cualquier motivo para filtrar la tabla inferior.</p>
          {motivos.length === 0 ? (
            <p className="text-xs text-[color:var(--di-text-secondary)]">Sin alertas de riesgo registradas en la flota.</p>
          ) : (
            <ul className="flex flex-col gap-2">
              {motivos.slice(0, 6).map((m) => {
                const pct = porcentaje(m.vehiculos, resumen?.total ?? 0);
                const activo = motivo === m.clave;
                return (
                  <li key={m.clave}>
                    <button
                      type="button"
                      onClick={() => { setMotivo(activo ? "" : m.clave); setPagina(1); }}
                      className={`grid w-full grid-cols-[1fr_7rem_4.5rem] items-center gap-2 rounded-lg px-2 py-1 text-left text-xs transition ${
                        activo ? "bg-[color:var(--di-accent-soft)] font-semibold" : "hover:bg-[color:var(--di-accent-soft)]/50"
                      }`}
                    >
                      <span className="truncate">{m.texto}</span>
                      <span className="h-2 overflow-hidden rounded-full bg-[color:var(--di-surface-sunken,#e5e7eb)]">
                        <span
                          className={`block h-full rounded-full ${m.nivel === "alto" ? "bg-[var(--kit-rojo)]" : "bg-[var(--kit-naranja)]"}`}
                          style={{ width: `${pct}%` }}
                        />
                      </span>
                      <span className="text-right tabular-nums">{m.vehiculos} ({pct}%)</span>
                    </button>
                  </li>
                );
              })}
            </ul>
          )}
        </div>
      </section>

      {/* Indicadores del mes (clicables con %) */}
      {ind && (
        <section aria-label="Indicadores del mes para gerencia" className="flex flex-col gap-2">
          <div className="flex items-center gap-1.5">
            <h3 className="text-sm font-semibold text-[color:var(--di-heading)]">Indicadores del mes (clic para ir al detalle)</h3>
            <DescriptorAyuda clave="portafolioSeguridad" />
          </div>
          <div className={METRICAS_GRID_CLS}>
            <TarjetaMetrica
              etiqueta="Exposición por comparendos"
              cifra={pesos(ind.exposicion.valor)}
              pie={`${porcentaje(ind.exposicion.vehiculos, ind.exposicion.base)}% de la flota (${ind.exposicion.vehiculos} de ${ind.exposicion.base})`}
              onAlternar={() => router.push("/monitores?vista=multas")}
            />
            <TarjetaMetrica
              etiqueta="Por cobrar al cliente"
              cifra={pesos(ind.recobro.porCobrar)}
              pie={`Cobrado ${pesos(ind.recobro.cobrado)} · Recuperado ${pesos(ind.recobro.recuperado)}`}
              onAlternar={() => router.push("/contratos/recobro")}
            />
            <TarjetaMetrica
              etiqueta="Siniestros (12 meses)"
              cifra={ind.siniestralidad.siniestros}
              pie={`${porcentaje(ind.siniestralidad.siniestros, ind.siniestralidad.base)}% sobre ${ind.siniestralidad.base} activos`}
              onAlternar={() => router.push("/activos/siniestros")}
            />
            <TarjetaMetrica
              etiqueta="Con documentos vencidos"
              cifra={`${porcentaje(ind.documentos.vencidos, ind.documentos.base)}%`}
              pie={`${ind.documentos.vencidos} de ${ind.documentos.base} vehículos`}
              colorCifra={ind.documentos.vencidos > 0 ? "var(--kit-rojo)" : undefined}
              onAlternar={() => { setMotivo("documentos_vencidos"); setPagina(1); }}
            />
            <TarjetaMetrica
              etiqueta="Activos sin control"
              cifra={`${porcentaje(ind.sinControl.vehiculos, ind.documentos.base)}%`}
              pie={`${ind.sinControl.vehiculos} por conciliar o por aclarar`}
              onAlternar={() => router.push("/activos/conciliacion")}
            />
            <TarjetaMetrica
              etiqueta="Contratos en causal"
              cifra={ind.contratosEnCausal}
              pie={ind.contratos > 0 ? `de ${ind.contratos} contratos vigentes` : "Carga tus contratos para controlar causales"}
              onAlternar={() => router.push("/contratos/cumplimiento")}
            />
          </div>
        </section>
      )}

      {/* Filtros + chip activo de motivo */}
      <div className="flex flex-wrap items-center gap-3">
        <input type="search" value={q} onChange={(e) => setQ(e.target.value)} placeholder="Buscar placa" aria-label="Buscar placa" className={`${CAMPO} !w-60`} />
        <select value={estado} onChange={(e) => { setEstado(e.target.value); setPagina(1); }} aria-label="Filtrar por estado" className={`${CAMPO} !w-auto`}>
          <option value="">Todos los estados</option>
          {ESTADOS_ACTIVO.map((v) => <option key={v} value={v}>{ESTADO_ACTIVO_TEXTO[v]}</option>)}
        </select>
        {motivo && (
          <button
            type="button"
            onClick={() => { setMotivo(""); setPagina(1); }}
            className="inline-flex items-center gap-1.5 rounded-full border border-[color:var(--badge-warning-border)] bg-[var(--badge-warning-bg)] px-3 py-1 text-xs font-semibold text-[color:var(--badge-warning-fg)]"
          >
            Solo vehículos con: {motivoActivo?.texto ?? motivo} · Quitar filtro ×
          </button>
        )}
      </div>

      <DataTable
        ariaLabel="Activos de la flota" columns={columnas} rows={listado?.filas ?? []} getRowKey={(a) => a.id}
        onRowClick={(a) => router.push(`/activos/vehiculo/${encodeURIComponent(a.placa)}?tab=resumen&desde=activos`)}
        status={status} emptyMessage={nivel || estado || busqueda || motivo || grupo ? "Ningún vehículo coincide con el filtro." : "Aún no hay vehículos. Agrégalos en Flota."}
        errorMessage="No se pudieron cargar los activos." onRetry={recargar}
        pagination={{ page: pagina, pageSize: TAMANO, totalCount: listado?.total ?? 0, onPageChange: setPagina }}
      />

      <CargaArchivoModal
        open={carga} onClose={() => setCarga(false)} onHecho={recargar}
        titulo="Cargar datos del activo"
        descripcion="Sube un CSV o Excel (.xlsx) con la placa y, si los tienes, marca, línea, VIN, fecha de entrega, valor y kilometraje."
        leer={(t) => {
          const r = activosDeTabla(t);
          const avisos: string[] = [];
          if (!r.conTitulos) avisos.push("No se encontró la fila de títulos con la columna «Placa».");
          if (r.incompletas) avisos.push(`${r.incompletas} filas sin placa válida o sin ningún dato se omiten.`);
          if (r.vinInvalidos) avisos.push(`${r.vinInvalidos} VIN no son válidos y se descartan.`);
          return { filas: r.filas, avisos };
        }}
        enviar={async (filas) => {
          const r = await cargarDatosActivos(filas);
          return `Datos actualizados en ${r.actualizados.toLocaleString("es-CO")} vehículos${r.fueraDeFlota ? `; ${r.fueraDeFlota} placas no están en la flota` : ""}${r.kmDescartados ? `; ${r.kmDescartados} kilometrajes incoherentes se descartaron` : ""}.`;
        }}
      />
    </div>
  );
}
