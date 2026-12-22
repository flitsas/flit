"use client";

import { useState } from "react";
import { useRouter } from "next/navigation";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import { CAMPO, Campo, aNumero, fecha, hoyISO } from "@/components/activos/utiles";
import { enlaceReportePesvPdf, guardarConfig, guardarPaso, type PasoPesv, type TableroPesv } from "@/lib/pesv/api";
import {
  APORTE_DEL_SISTEMA, ESTADOS_PASO, ESTADO_PASO_TEXTO, FASE_TEXTO, MISIONALIDAD_TEXTO, NIVEL_PESV_TEXTO, type EstadoPaso,
} from "@/lib/flota/pesv";
import { FormModal, SeccionesPesv, SelectorAnio, useTablero } from "./utiles";

const TONO: Record<EstadoPaso, StatusTone> = { pendiente: "neutral", en_curso: "warning", cumplido: "success", no_aplica: "neutral" };
const FASES_PHVA = ["planear", "hacer", "verificar", "actuar"];

function ConfigModal({ t, onClose, onHecho }: { t: TableroPesv; onClose: () => void; onHecho: () => void }) {
  const [mision, setMision] = useState<1 | 2>(t.misionalidad);
  const [conductores, setConductores] = useState(String(t.conductores));
  const [colaboradores, setColaboradores] = useState(String(t.colaboradores));
  const [contratistas, setContratistas] = useState(String(t.contratistas));
  const [vehiculos, setVehiculos] = useState(t.vehiculosPropios === null ? "" : String(t.vehiculosPropios));
  const [cargo, setCargo] = useState(t.cargoLider ?? "");
  return (
    <FormModal titulo="Tamaño de la organización" descripcion="Con estos datos se define el nivel del PESV (básico, estándar o avanzado) según la Resolución 40595 de 2022." ok="Configuración guardada." onClose={onClose} onHecho={onHecho}
      guardar={() => guardarConfig({ misionalidad: mision, conductores: aNumero(conductores) ?? 0, colaboradores: aNumero(colaboradores) ?? 0, contratistas: aNumero(contratistas) ?? 0, vehiculos: aNumero(vehiculos), cargoLider: cargo })}>
      <Campo etiqueta="Misionalidad">
        <select className={CAMPO} value={mision} onChange={(e) => setMision(Number(e.target.value) as 1 | 2)}>
          {([1, 2] as const).map((m) => <option key={m} value={m}>{MISIONALIDAD_TEXTO[m]}</option>)}
        </select>
      </Campo>
      <Campo etiqueta="Conductores" ayuda="Si lo dejas en 0 se cuentan los códigos de conductor cargados."><input className={CAMPO} inputMode="numeric" value={conductores} onChange={(e) => setConductores(e.target.value)} /></Campo>
      <Campo etiqueta="Vehículos" ayuda={`Vacío: se cuentan los de la flota en el inventario (${t.vehiculosFlota}).`}><input className={CAMPO} inputMode="numeric" value={vehiculos} onChange={(e) => setVehiculos(e.target.value)} /></Campo>
      <Campo etiqueta="Colaboradores"><input className={CAMPO} inputMode="numeric" value={colaboradores} onChange={(e) => setColaboradores(e.target.value)} /></Campo>
      <Campo etiqueta="Contratistas"><input className={CAMPO} inputMode="numeric" value={contratistas} onChange={(e) => setContratistas(e.target.value)} /></Campo>
      <Campo etiqueta="Cargo del líder del PESV" ayuda="Va el cargo, nunca el nombre de una persona."><input className={CAMPO} maxLength={120} value={cargo} onChange={(e) => setCargo(e.target.value)} /></Campo>
    </FormModal>
  );
}

function PasoModal({ anio, paso, onClose, onHecho }: { anio: number; paso: PasoPesv; onClose: () => void; onHecho: () => void }) {
  const [estado, setEstado] = useState<EstadoPaso>(paso.estado);
  const [evidencia, setEvidencia] = useState(paso.evidencia ?? "");
  const [responsable, setResponsable] = useState(paso.responsable ?? "");
  const [revisado, setRevisado] = useState(paso.revisado ?? "");
  return (
    <FormModal titulo={`Paso ${paso.n}: ${paso.nombre}`} descripcion={APORTE_DEL_SISTEMA[paso.n]} ok="Paso actualizado." onClose={onClose} onHecho={onHecho}
      guardar={() => guardarPaso({ anio, paso: paso.n, estado, evidencia, responsable, revisado: revisado || null })}>
      <Campo etiqueta="Estado">
        <select className={CAMPO} value={estado} onChange={(e) => setEstado(e.target.value as EstadoPaso)}>
          {ESTADOS_PASO.map((v) => <option key={v} value={v}>{ESTADO_PASO_TEXTO[v]}</option>)}
        </select>
      </Campo>
      <Campo etiqueta="Evidencia" ayuda="Qué documento o registro lo respalda. Máximo 600 caracteres."><textarea className={CAMPO} rows={3} maxLength={600} value={evidencia} onChange={(e) => setEvidencia(e.target.value)} /></Campo>
      <Campo etiqueta="Responsable (cargo)" ayuda="Un cargo, no un nombre."><input className={CAMPO} maxLength={120} value={responsable} onChange={(e) => setResponsable(e.target.value)} /></Campo>
      <Campo etiqueta="Última revisión"><input type="date" className={CAMPO} value={revisado} max={hoyISO()} onChange={(e) => setRevisado(e.target.value)} /></Campo>
    </FormModal>
  );
}

/** PESV 2.0 — Los 24 pasos agrupados por ciclo PHVA, banner normativo Res. 40595, 4 KPIs clicables y Reporte anual PDF. */
export function TableroVista({ puedeGestionar }: { puedeGestionar: boolean }) {
  const router = useRouter();
  const { anio, setAnio, recargar, cargando, error, datos: t } = useTablero();
  const [config, setConfig] = useState(false);
  const [editando, setEditando] = useState<PasoPesv | null>(null);
  const [filtroEstado, setFiltroEstado] = useState<"" | EstadoPaso>("");

  const pasos = t?.pasos ?? [];
  const filtrados = filtroEstado ? pasos.filter((p) => p.estado === filtroEstado) : pasos;

  const cuentaEstado = (e: EstadoPaso) => pasos.filter((p) => p.estado === e).length;

  return (
    <div className="flex flex-col gap-5 pb-8">
      <CabeceraModulo
        titulo="Plan Estratégico de Seguridad Vial (PESV)"
        descripcion="Avance de los 24 pasos de la Resolución 40595 de 2022 del Ministerio de Transporte agrupados por ciclo PHVA."
        acciones={
          <div className="flex flex-wrap items-center gap-2">
            <SelectorAnio anio={anio} onChange={setAnio} />
            <a
              className="inline-flex items-center rounded-md border border-[color:var(--di-border)] px-3 py-2 text-xs font-medium hover:bg-[color:var(--di-accent-soft)]"
              href={enlaceReportePesvPdf(anio)}
              target="_blank"
              rel="noreferrer"
            >
              Reporte anual PDF
            </a>
            {puedeGestionar && <Button size="sm" onClick={() => setConfig(true)}>Tamaño y nivel</Button>}
          </div>
        }
      />
      <SeccionesPesv actual="pasos" />
      {error && <p role="alert">No se pudo cargar el plan. <Button size="sm" variant="ghost" onClick={recargar}>Reintentar</Button></p>}

      {/* Banner pedagógico "Antes de empezar" (Res. 40595 de 2022, cap. I) */}
      {t && !t.configurado && (
        <div className="flex flex-wrap items-center justify-between gap-4 rounded-[9px] border border-[color:var(--badge-warning-border)] bg-[var(--badge-warning-bg)] p-4">
          <div className="max-w-3xl">
            <h2 className="text-sm font-semibold text-[color:var(--di-text-primary)]">Antes de empezar (Resolución 40595 de 2022, cap. I)</h2>
            <p className="mt-1 text-xs text-[color:var(--badge-warning-fg)]">
              El nivel del PESV (Básico, Estándar o Avanzado) depende de los vehículos y conductores al servicio de tu organización.
              Recuerda que la flota entregada en leasing o renting suele pertenecer al PESV del locatario, mientras que la flota propia
              en operación cuenta para tu nivel. Configura el tamaño para ajustar los pasos aplicables.
            </p>
          </div>
          {puedeGestionar && (
            <Button size="sm" onClick={() => setConfig(true)}>
              Completar datos del PESV
            </Button>
          )}
        </div>
      )}

      {/* 4 KPIs superiores clicables */}
      <div className={METRICAS_GRID_CLS}>
        <TarjetaMetrica
          etiqueta="Nivel del PESV"
          cifra={t ? (t.nivel ? NIVEL_PESV_TEXTO[t.nivel] : "Sin obligación") : "—"}
          pie={t ? `${t.vehiculos} vehículos · ${t.conductores} conductores${t.cargoLider ? ` · ${t.cargoLider}` : ""}` : undefined}
          onAlternar={puedeGestionar ? () => setConfig(true) : undefined}
          pendiente={!t}
        />
        <TarjetaMetrica
          etiqueta="Pasos cumplidos"
          cifra={t ? `${t.avance.cumplidos} de ${t.avance.aplicables}` : "—"}
          pie={t ? `${t.avance.enCurso} en curso · Clic para ver pendientes` : undefined}
          activa={filtroEstado === "pendiente"}
          onAlternar={(a) => setFiltroEstado(a ? "pendiente" : "")}
          pendiente={!t}
        />
        <TarjetaMetrica
          etiqueta="Actividades atrasadas"
          cifra={t?.atrasadas ?? "—"}
          colorCifra={t && t.atrasadas > 0 ? "var(--kit-rojo)" : undefined}
          pie="Programadas y sin ejecutar · Ir a Plan anual"
          onAlternar={() => router.push("/pesv/plan?tab=plan&solo=atrasadas")}
          pendiente={!t}
        />
        <TarjetaMetrica
          etiqueta="Hallazgos abiertos"
          cifra={t?.hallazgosAbiertos ?? "—"}
          colorCifra={t && t.hallazgosVencidos > 0 ? "var(--kit-rojo)" : undefined}
          pie={t ? `${t.hallazgosVencidos} vencidos · Ir a Hallazgos` : undefined}
          onAlternar={() => router.push("/pesv/plan?tab=hallazgos&solo=abiertos")}
          pendiente={!t}
        />
      </div>

      {/* Sub-pills de filtro por estado */}
      <div className="flex flex-wrap gap-2">
        <button
          type="button"
          onClick={() => setFiltroEstado("")}
          className={`rounded-full border px-3 py-1 text-xs font-medium ${
            filtroEstado === "" ? "border-[color:var(--di-action)] bg-[var(--kit-hover)] font-semibold text-[color:var(--di-action)]" : "border-[color:var(--di-border)] bg-[var(--di-surface-elevated)]"
          }`}
        >
          Todos ({pasos.length})
        </button>
        {ESTADOS_PASO.map((e) => (
          <button
            key={e}
            type="button"
            onClick={() => setFiltroEstado(filtroEstado === e ? "" : e)}
            className={`rounded-full border px-3 py-1 text-xs font-medium ${
              filtroEstado === e ? "border-[color:var(--di-action)] bg-[var(--kit-hover)] font-semibold text-[color:var(--di-action)]" : "border-[color:var(--di-border)] bg-[var(--di-surface-elevated)]"
            }`}
          >
            {ESTADO_PASO_TEXTO[e]} ({cuentaEstado(e)})
          </button>
        ))}
      </div>

      {/* Los 24 pasos agrupados en los 4 bloques del ciclo PHVA */}
      {cargando ? (
        <p className="text-sm text-[color:var(--di-text-secondary)]">Cargando los 24 pasos del PESV…</p>
      ) : (
        <div className="flex flex-col gap-5">
          {FASES_PHVA.map((fase) => {
            const deFase = filtrados.filter((p) => p.fase.toLowerCase() === fase);
            if (deFase.length === 0) return null;
            const cumplidosFase = deFase.filter((p) => p.estado === "cumplido").length;
            return (
              <section key={fase} className="rounded-2xl border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4">
                <div className="mb-3 flex items-center justify-between border-b border-[color:var(--di-divider)] pb-2">
                  <h2 className="text-base font-semibold text-[color:var(--di-heading)]">
                    Ciclo PHVA · {FASE_TEXTO[fase] ?? fase}
                  </h2>
                  <span className="text-xs font-medium text-[color:var(--di-text-secondary)]">
                    {cumplidosFase} de {deFase.length} cumplidos
                  </span>
                </div>
                <ul className="divide-y divide-[color:var(--di-divider)]">
                  {deFase.map((p) => (
                    <li key={p.n} className="flex flex-col gap-2 py-3 sm:flex-row sm:items-start sm:justify-between">
                      <div className="flex flex-col gap-1">
                        <div className="flex flex-wrap items-center gap-2">
                          <span className="inline-flex size-6 items-center justify-center rounded-full bg-[color:var(--di-accent-soft)] text-xs font-bold">
                            {p.n}
                          </span>
                          <span className={`text-sm font-semibold ${p.aplica ? "" : "text-[color:var(--di-text-tertiary)]"}`}>{p.nombre}</span>
                          <StatusBadge tone={TONO[p.estado]} label={p.aplica ? ESTADO_PASO_TEXTO[p.estado] : "No aplica a tu nivel"} />
                        </div>
                        {APORTE_DEL_SISTEMA[p.n] && (
                          <p className="rounded-[9px] border border-[color:var(--badge-info-border)] bg-[var(--badge-info-bg)] px-2.5 py-1 text-xs text-[color:var(--badge-info-fg)]">
                            <strong>La plataforma aporta:</strong> {APORTE_DEL_SISTEMA[p.n]}
                          </p>
                        )}
                        <div className="flex flex-wrap gap-3 text-xs text-[color:var(--di-text-secondary)]">
                          <span><strong>Evidencia:</strong> {p.evidencia ? p.evidencia : "Sin evidencia registrada"}</span>
                          {p.responsable && <span><strong>Responsable:</strong> {p.responsable}</span>}
                          {p.revisado && <span><strong>Revisado:</strong> {fecha(p.revisado)}</span>}
                        </div>
                      </div>
                      {puedeGestionar && (
                        <Button size="sm" variant="ghost" onClick={() => setEditando(p)}>
                          Actualizar
                        </Button>
                      )}
                    </li>
                  ))}
                </ul>
              </section>
            );
          })}
        </div>
      )}

      {config && t && <ConfigModal t={t} onClose={() => setConfig(false)} onHecho={recargar} />}
      {editando && <PasoModal anio={anio} paso={editando} onClose={() => setEditando(null)} onHecho={recargar} />}
    </div>
  );
}
