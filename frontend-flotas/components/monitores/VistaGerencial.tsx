"use client";

import Link from "next/link";
import { DescriptorAyuda } from "@/components/ui/DescriptorAyuda";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { nombreMes, porcentaje, type Monitores } from "@/lib/flota/monitores";
import { pesos } from "@/lib/flota/pilares";
import type { VistaMonitor } from "./BarraMonitores";

interface SemaforoAreaProps {
  titulo: string;
  subtitulo: string;
  alDia: number;
  criticos: number;
  alerta: number;
  total: number;
  etiquetaCriticos: string;
  etiquetaAlerta: string;
  onAbrir: () => void;
}

function SemaforoArea({
  titulo,
  subtitulo,
  alDia,
  criticos,
  alerta,
  total,
  etiquetaCriticos,
  etiquetaAlerta,
  onAbrir,
}: SemaforoAreaProps) {
  const pct = porcentaje(alDia, total);
  const tono = pct >= 85 && criticos === 0 ? "success" : pct >= 60 ? "warning" : "danger";
  const colorBarra =
    tono === "success" ? "bg-[var(--kit-verde)]" : tono === "warning" ? "bg-[var(--kit-naranja)]" : "bg-[var(--kit-rojo)]";

  return (
    <button
      type="button"
      onClick={onAbrir}
      className="flex flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4 text-left transition hover:border-[color:var(--di-action)]"
    >
      <div className="flex items-start justify-between gap-2">
        <div>
          <h3 className="text-sm font-semibold text-[color:var(--di-heading)]">{titulo}</h3>
          <p className="text-xs text-[color:var(--di-text-tertiary)]">{subtitulo}</p>
        </div>
        <StatusBadge tone={tono} label={`${pct}% al día`} />
      </div>
      <div className="h-2 w-full overflow-hidden rounded-full bg-[color:var(--di-surface-sunken,#e5e7eb)]" role="presentation">
        <div className={`h-full rounded-full ${colorBarra}`} style={{ width: `${pct}%` }} />
      </div>
      <div className="flex flex-wrap items-center gap-2 text-xs">
        <span className="inline-flex items-center gap-1 rounded-full bg-[var(--badge-danger-bg)] px-2 py-0.5 font-medium text-[color:var(--badge-danger-fg)]">
          <span className="size-1.5 rounded-full bg-[var(--kit-rojo)]" aria-hidden="true" />
          {criticos.toLocaleString("es-CO")} {etiquetaCriticos}
        </span>
        <span className="inline-flex items-center gap-1 rounded-full bg-[var(--badge-warning-bg)] px-2 py-0.5 font-medium text-[color:var(--badge-warning-fg)]">
          <span className="size-1.5 rounded-full bg-[var(--kit-naranja)]" aria-hidden="true" />
          {alerta.toLocaleString("es-CO")} {etiquetaAlerta}
        </span>
        <span className="inline-flex items-center gap-1 rounded-full bg-[var(--badge-success-bg)] px-2 py-0.5 font-medium text-[color:var(--badge-success-fg)]">
          <span className="size-1.5 rounded-full bg-[var(--kit-verde)]" aria-hidden="true" />
          {alDia.toLocaleString("es-CO")} al día
        </span>
      </div>
    </button>
  );
}

/** Vista 1: Tablero Gerencial Consolidado (semáforos por área, tarjetas-pregunta, matriz de deuda y calendario 12 meses). */
export function VistaGerencial({
  datos,
  onIrVista,
  onFiltrarMes,
}: {
  datos: Monitores;
  onIrVista: (v: VistaMonitor, filtroDoc?: string) => void;
  onFiltrarMes: (mes: string) => void;
}) {
  const total = datos.resumen.vehiculos;
  const amp = datos.resumenAmpliado;
  const soatAlDia = datos.soat.distribucion.hasta60 + datos.soat.distribucion.mas60;
  const soatAlerta = datos.soat.distribucion.hasta7 + datos.soat.distribucion.hasta30;
  const rtmAlDia = datos.rtm.distribucion.hasta60 + datos.rtm.distribucion.mas60;
  const rtmAlerta = datos.rtm.distribucion.hasta7 + datos.rtm.distribucion.hasta30;

  const impOk = datos.impuesto?.estado === "ok";
  const impCoactivo = datos.impuesto?.coactivo ?? 0;
  const impDeuda = Math.max(0, (datos.impuesto?.placasConDeuda ?? 0) - impCoactivo);
  const impAlDia = impOk
    ? (datos.impuestoDistribucion?.alDia ?? Math.max(0, total - (datos.impuesto?.placasConDeuda ?? 0)))
    : 0;

  const mulOk = datos.comparendos?.estado === "ok";
  const mulCoactivo = datos.multasDistribucion?.coactivo ?? 0;
  const mulOrdinarios = datos.multasDistribucion?.ordinarios ?? Math.max(0, (datos.comparendos?.placasConPendientes ?? 0) - mulCoactivo);
  const mulAlDia = mulOk
    ? (datos.multasDistribucion?.sinMultas ?? Math.max(0, total - (datos.comparendos?.placasConPendientes ?? 0)))
    : 0;

  const calendario = datos.calendario12m ?? [];
  const matriz = datos.matrizDeuda ?? [];

  return (
    <div className="flex flex-col gap-6">
      {/* Bloque A — 4 Semáforos Independientes por Área Responsable */}
      <section aria-label="Semáforos por área responsable" className="grid gap-3 md:grid-cols-2 xl:grid-cols-4">
        <SemaforoArea
          titulo="Seguros & SOAT"
          subtitulo="Vigencia documental obligatoria"
          alDia={soatAlDia}
          criticos={datos.soat.distribucion.vencidos}
          alerta={soatAlerta}
          total={total}
          etiquetaCriticos="vencidos"
          etiquetaAlerta="≤ 30d"
          onAbrir={() => onIrVista("soat")}
        />
        <SemaforoArea
          titulo="Revisión Técnico-Mecánica"
          subtitulo="Cumplimiento técnico (riesgo C35)"
          alDia={rtmAlDia}
          criticos={datos.rtm.distribucion.vencidos}
          alerta={rtmAlerta}
          total={total}
          etiquetaCriticos="vencidas"
          etiquetaAlerta="≤ 30d"
          onAbrir={() => onIrVista("rtm")}
        />
        <SemaforoArea
          titulo="Impuesto Vehicular"
          subtitulo={impOk ? "Cartera tributaria de la flota" : "Pilar tributario sin activar"}
          alDia={impAlDia}
          criticos={impCoactivo}
          alerta={impDeuda}
          total={total}
          etiquetaCriticos="coactivo"
          etiquetaAlerta="en mora"
          onAbrir={() => onIrVista("impuestos")}
        />
        <SemaforoArea
          titulo="Comparendos / Multas"
          subtitulo={mulOk ? "Exposición SIMIT activa" : "Pilar comparendos sin activar"}
          alDia={mulAlDia}
          criticos={mulCoactivo}
          alerta={mulOrdinarios}
          total={total}
          etiquetaCriticos="coactivo"
          etiquetaAlerta="con multas"
          onAbrir={() => onIrVista("multas")}
        />
      </section>

      {/* Bloque B — 4 Tarjetas-Pregunta Ejecutivas */}
      <section aria-label="Preguntas ejecutivas" className="grid gap-3 md:grid-cols-2 xl:grid-cols-4">
        <div className="flex flex-col justify-between gap-2 rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4">
          <p className="text-xs font-medium text-[color:var(--di-text-secondary)]">¿Cuánto debo hoy en obligaciones activas?</p>
          <p className="text-2xl font-bold tabular-nums text-[color:var(--di-heading)]">
            {pesos(amp?.deudaTotal ?? 0)}
          </p>
          <p className="text-xs text-[color:var(--di-text-tertiary)]">
            Comparendos: {pesos(amp?.deudaComparendos ?? 0)} · Impuestos: {pesos(amp?.deudaImpuestos ?? 0)}
          </p>
        </div>

        <button
          type="button"
          onClick={() => onIrVista("flota360", "vencidos")}
          className="flex flex-col justify-between gap-2 rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4 text-left transition hover:border-[color:var(--di-action)]"
        >
          <p className="text-xs font-medium text-[color:var(--di-text-secondary)]">¿Cuántos vehículos están bloqueados o en riesgo alto?</p>
          <p className="text-2xl font-bold tabular-nums text-[color:var(--kit-rojo)]">
            {(amp?.bloqueados ?? datos.resumen.soatVencidos + datos.resumen.rtmVencidos).toLocaleString("es-CO")}
          </p>
          <p className="text-xs text-[color:var(--di-text-tertiary)]">
            {porcentaje(amp?.bloqueados ?? 0, total)}% de {total.toLocaleString("es-CO")} vehículos · Clic para ver detalle
          </p>
        </button>

        <button
          type="button"
          onClick={() => {
            if (amp?.mesPico?.mes) onFiltrarMes(amp.mesPico.mes);
          }}
          className="flex flex-col justify-between gap-2 rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4 text-left transition hover:border-[color:var(--di-action)]"
        >
          <p className="text-xs font-medium text-[color:var(--di-text-secondary)]">¿En qué mes se concentran más vencimientos?</p>
          <p className="text-2xl font-bold text-[color:var(--di-heading)]">
            {amp?.mesPico ? nombreMes(amp.mesPico.mes) : "Sin pico"}
          </p>
          <p className="text-xs text-[color:var(--di-text-tertiary)]">
            {amp?.mesPico
              ? `${amp.mesPico.soat} SOAT y ${amp.mesPico.rtm} RTM (${amp.mesPico.total} renovaciones)`
              : "Carga vencimientos para proyectar 12 meses"}
          </p>
        </button>

        <Link
          href="/activos/conciliacion"
          className="flex flex-col justify-between gap-2 rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4 transition hover:border-[color:var(--di-action)]"
        >
          <p className="text-xs font-medium text-[color:var(--di-text-secondary)]">¿Cómo está el control patrimonial y recobro?</p>
          <p className="text-2xl font-bold tabular-nums text-[color:var(--di-heading)]">
            {(amp?.sinConciliar ?? 0).toLocaleString("es-CO")} sin conciliar
          </p>
          <p className="text-xs text-[color:var(--di-text-tertiary)]">
            Valor registrado: {pesos(amp?.valorActivos ?? 0)} · Ir a Conciliación
          </p>
        </Link>
      </section>

      {/* Bloque C — Matriz "¿Cuánto debo y por qué?" + Salud y Atajos */}
      <section className="grid gap-4 lg:grid-cols-3">
        <div className="rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4 lg:col-span-2">
          <div className="mb-3 flex items-center justify-between">
            <div>
              <h3 className="text-base font-semibold text-[color:var(--di-heading)]">¿Cuánto debo y por qué?</h3>
              <p className="text-xs text-[color:var(--di-text-tertiary)]">Causa raíz consolidada por frente responsable.</p>
            </div>
          </div>
          <div className="overflow-x-auto">
            <table className="w-full text-left text-sm">
              <thead>
                <tr className="border-b border-[color:var(--di-divider)] text-xs text-[color:var(--di-text-tertiary)]">
                  <th className="py-2 pr-3 font-medium">Concepto</th>
                  <th className="py-2 pr-3 font-medium">Área</th>
                  <th className="py-2 pr-3 text-right font-medium">Placas</th>
                  <th className="py-2 text-right font-medium">Exposición</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-[color:var(--di-divider)]">
                {matriz.map((fila) => (
                  <tr
                    key={fila.concepto}
                    onClick={() => {
                      if (fila.frente === "activos") return;
                      onIrVista(fila.frente as VistaMonitor);
                    }}
                    className="cursor-pointer hover:bg-[color:var(--di-accent-soft)]/40"
                  >
                    <td className="py-2.5 pr-3">
                      <p className="font-medium text-[color:var(--di-text-primary)]">{fila.concepto}</p>
                      <p className="text-xs text-[color:var(--di-text-tertiary)]">{fila.detalle}</p>
                    </td>
                    <td className="py-2.5 pr-3">
                      <StatusBadge tone={fila.severidad} label={fila.area} />
                    </td>
                    <td className="py-2.5 pr-3 text-right font-semibold tabular-nums">{fila.placas.toLocaleString("es-CO")}</td>
                    <td className="py-2.5 text-right tabular-nums">
                      {fila.valor != null ? pesos(fila.valor) : "—"}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>

        <div className="flex flex-col justify-between gap-4 rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4">
          <div>
            <h3 className="text-base font-semibold text-[color:var(--di-heading)]">Salud Operativa y Cumplimiento</h3>
            <p className="text-xs text-[color:var(--di-text-tertiary)]">Síntesis ejecutiva sobre {total.toLocaleString("es-CO")} vehículos.</p>
            <dl className="mt-4 flex flex-col gap-3 text-sm">
              <div className="flex items-center justify-between">
                <dt className="text-[color:var(--di-text-secondary)]">Con SOAT y RTM al día</dt>
                <dd className="font-semibold tabular-nums text-emerald-700">
                  {datos.resumen.alDia.toLocaleString("es-CO")} ({porcentaje(datos.resumen.alDia, total)}%)
                </dd>
              </div>
              <div className="flex items-center justify-between">
                <dt className="text-[color:var(--di-text-secondary)]">En ventana preventiva (≤ 30d)</dt>
                <dd className="font-semibold tabular-nums text-amber-700">{(amp?.preventivos ?? 0).toLocaleString("es-CO")}</dd>
              </div>
              <div className="flex items-center justify-between">
                <dt className="text-[color:var(--di-text-secondary)]">Sin ninguna fecha cargada</dt>
                <dd className="font-semibold tabular-nums">{datos.resumen.sinFechas.toLocaleString("es-CO")}</dd>
              </div>
              <div className="flex items-center justify-between">
                <dt className="text-[color:var(--di-text-secondary)]">Exposición con multas</dt>
                <dd className="font-semibold tabular-nums">
                  {mulOk ? `${porcentaje(datos.comparendos?.placasConPendientes ?? 0, total)}%` : "—"}
                </dd>
              </div>
            </dl>
          </div>

          <div className="flex flex-col gap-2 border-t border-[color:var(--di-divider)] pt-3 text-xs font-semibold">
            <Link className="text-[color:var(--di-action)] hover:underline" href="/activos">
              Ver riesgo y costo 12 meses en Activos →
            </Link>
            <Link className="text-[color:var(--di-action)] hover:underline" href="/contratos/recobro">
              Gestionar recobro a locatarios →
            </Link>
            <Link className="text-[color:var(--di-action)] hover:underline" href="/conductores">
              Revisar licencias y conductores →
            </Link>
            <Link className="text-[color:var(--di-action)] hover:underline" href="/pesv">
              Auditar avance PESV (Res. 40595) →
            </Link>
          </div>
        </div>
      </section>

      {/* Bloque D — Calendario Operacional Vehicular (12 meses) */}
      {calendario.length > 0 && (
        <section
          aria-label="Calendario operacional de vencimientos a 12 meses"
          className="rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4"
        >
          <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
            <div>
              <div className="flex items-center gap-1.5">
                <h3 className="text-base font-semibold text-[color:var(--di-heading)]">Calendario Operacional Vehicular (12 meses)</h3>
                <DescriptorAyuda clave="calendario12m" />
              </div>
              <p className="text-xs text-[color:var(--di-text-tertiary)]">
                Haz clic en cualquier mes para filtrar la matriz Flota 360° con los vehículos que renuevan ese mes.
              </p>
            </div>
          </div>
          <div className="grid grid-cols-2 gap-2 sm:grid-cols-3 md:grid-cols-4 lg:grid-cols-6">
            {calendario.map((m) => (
              <button
                key={m.mes}
                type="button"
                onClick={() => onFiltrarMes(m.mes)}
                className={`flex flex-col gap-1.5 rounded-[9px] border p-3 text-left transition hover:border-[color:var(--di-action)] ${
                  m.esPico
                    ? "border-[color:var(--badge-warning-border)] bg-[var(--badge-warning-bg)]"
                    : "border-[color:var(--di-divider)] bg-[var(--di-surface)]"
                }`}
              >
                <div className="flex items-center justify-between gap-1">
                  <span className="text-xs font-semibold capitalize text-[color:var(--di-heading)]">{nombreMes(m.mes)}</span>
                  {m.esPico && (
                    <span className="rounded-full bg-[var(--kit-naranja)] px-1.5 py-0.5 text-[10px] font-bold uppercase text-white">
                      Pico
                    </span>
                  )}
                </div>
                <p className="text-lg font-bold tabular-nums text-[color:var(--di-text-primary)]">{m.total}</p>
                <p className="text-[11px] tabular-nums text-[color:var(--di-text-tertiary)]">
                  SOAT {m.soat} · RTM {m.rtm}
                </p>
              </button>
            ))}
          </div>
        </section>
      )}
    </div>
  );
}
