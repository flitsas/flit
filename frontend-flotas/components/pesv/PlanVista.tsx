"use client";

import { useState } from "react";
import { useSearchParams } from "next/navigation";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { CAMPO, Campo, fecha, hoyISO } from "@/components/activos/utiles";
import {
  cerrarHallazgo, crearActividad, crearHallazgo, crearMeta, ejecutarActividad, enlaceReportePesvPdf, marcarMeta, quitarPesv,
  type ActividadPesv, type HallazgoPesv, type MetaPesv,
} from "@/lib/pesv/api";
import {
  ORIGENES_HALLAZGO, ORIGEN_HALLAZGO_TEXTO, TIPOS_ACTIVIDAD, TIPO_ACTIVIDAD_TEXTO, type OrigenHallazgo, type TipoActividad,
} from "@/lib/flota/pesv";
import { FormModal, SeccionesPesv, SelectorAnio, useAccion, useTablero } from "./utiles";

type TabPlan = "plan" | "metas" | "hallazgos";
type Formulario = "meta" | "actividad" | "hallazgo" | null;

function MetaModal({ anio, onClose, onHecho }: { anio: number; onClose: () => void; onHecho: () => void }) {
  const [descripcion, setDescripcion] = useState("");
  const [indicador, setIndicador] = useState("");
  return (
    <FormModal titulo="Nueva meta" descripcion="Un objetivo medible del año, por ejemplo «Reducir 10 % los siniestros»." ok="Meta creada." onClose={onClose} onHecho={onHecho}
      guardar={() => crearMeta({ anio, descripcion, indicador: indicador ? Number(indicador) : null })}>
      <Campo etiqueta="Meta"><textarea className={CAMPO} rows={2} maxLength={300} value={descripcion} onChange={(e) => setDescripcion(e.target.value)} /></Campo>
      <Campo etiqueta="Indicador relacionado (1 a 13)" ayuda="Opcional."><input className={CAMPO} inputMode="numeric" value={indicador} onChange={(e) => setIndicador(e.target.value)} /></Campo>
    </FormModal>
  );
}

function ActividadModal({ anio, onClose, onHecho }: { anio: number; onClose: () => void; onHecho: () => void }) {
  const [tipo, setTipo] = useState<TipoActividad>("general");
  const [descripcion, setDescripcion] = useState("");
  const [responsable, setResponsable] = useState("");
  const [paso, setPaso] = useState("");
  const [programada, setProgramada] = useState(`${anio}-01-15`);
  return (
    <FormModal titulo="Nueva actividad del plan anual" descripcion="Las de formación alimentan el indicador 11 y las de mantenimiento, el 10." ok="Actividad creada." onClose={onClose} onHecho={onHecho}
      guardar={() => crearActividad({ anio, paso: paso ? Number(paso) : null, tipo, descripcion, responsable, programada })}>
      <Campo etiqueta="Tipo"><select className={CAMPO} value={tipo} onChange={(e) => setTipo(e.target.value as TipoActividad)}>{TIPOS_ACTIVIDAD.map((v) => <option key={v} value={v}>{TIPO_ACTIVIDAD_TEXTO[v]}</option>)}</select></Campo>
      <Campo etiqueta="Actividad"><textarea className={CAMPO} rows={2} maxLength={300} value={descripcion} onChange={(e) => setDescripcion(e.target.value)} /></Campo>
      <Campo etiqueta="Fecha programada"><input type="date" className={CAMPO} value={programada} min={`${anio}-01-01`} max={`${anio}-12-31`} onChange={(e) => setProgramada(e.target.value)} /></Campo>
      <Campo etiqueta="Responsable (cargo)" ayuda="Un cargo, no un nombre."><input className={CAMPO} maxLength={120} value={responsable} onChange={(e) => setResponsable(e.target.value)} /></Campo>
      <Campo etiqueta="Paso del PESV (1 a 24)" ayuda="Opcional."><input className={CAMPO} inputMode="numeric" value={paso} onChange={(e) => setPaso(e.target.value)} /></Campo>
    </FormModal>
  );
}

function HallazgoModal({ anio, onClose, onHecho }: { anio: number; onClose: () => void; onHecho: () => void }) {
  const [origen, setOrigen] = useState<OrigenHallazgo>("auditoria");
  const [descripcion, setDescripcion] = useState("");
  const [accion, setAccion] = useState("");
  const [responsable, setResponsable] = useState("");
  const [vence, setVence] = useState("");
  return (
    <FormModal titulo="Nuevo hallazgo" descripcion="Los de auditoría alimentan el indicador 13 (no conformidades cerradas)." ok="Hallazgo creado." onClose={onClose} onHecho={onHecho}
      guardar={() => crearHallazgo({ anio, origen, descripcion, accion, responsable, vence: vence || null })}>
      <Campo etiqueta="Origen"><select className={CAMPO} value={origen} onChange={(e) => setOrigen(e.target.value as OrigenHallazgo)}>{ORIGENES_HALLAZGO.map((v) => <option key={v} value={v}>{ORIGEN_HALLAZGO_TEXTO[v]}</option>)}</select></Campo>
      <Campo etiqueta="Hallazgo"><textarea className={CAMPO} rows={2} maxLength={400} value={descripcion} onChange={(e) => setDescripcion(e.target.value)} /></Campo>
      <Campo etiqueta="Acción correctiva"><textarea className={CAMPO} rows={2} maxLength={400} value={accion} onChange={(e) => setAccion(e.target.value)} /></Campo>
      <Campo etiqueta="Responsable (cargo)"><input className={CAMPO} maxLength={120} value={responsable} onChange={(e) => setResponsable(e.target.value)} /></Campo>
      <Campo etiqueta="Fecha límite"><input type="date" className={CAMPO} value={vence} onChange={(e) => setVence(e.target.value)} /></Campo>
    </FormModal>
  );
}

export function PlanVista({ puedeGestionar }: { puedeGestionar: boolean }) {
  const searchParams = useSearchParams();
  const rawTab = searchParams?.get("tab");
  const tab: TabPlan = rawTab === "metas" || rawTab === "hallazgos" ? rawTab : "plan";
  const soloParam = searchParams?.get("solo");

  const { anio, setAnio, recargar, cargando, error, datos: t } = useTablero();
  const [formulario, setFormulario] = useState<Formulario>(null);
  const [soloAtrasadas, setSoloAtrasadas] = useState(soloParam === "atrasadas");
  const [soloAbiertos, setSoloAbiertos] = useState(soloParam === "abiertos");
  const [soloParamVisto, setSoloParamVisto] = useState(soloParam);
  const hacer = useAccion(recargar);
  const hoy = hoyISO();

  // Ajuste al cambiar `?solo=` sin setState en effect (react-hooks/set-state-in-effect).
  if (soloParam !== soloParamVisto) {
    setSoloParamVisto(soloParam);
    setSoloAtrasadas(soloParam === "atrasadas");
    setSoloAbiertos(soloParam === "abiertos");
  }

  const metas: DataTableColumn<MetaPesv>[] = [
    { key: "d", header: "Meta", render: (m) => m.descripcion },
    { key: "i", header: "Indicador", render: (m) => m.indicador ?? "—" },
    { key: "r", header: "Resultado", render: (m) => <StatusBadge tone={m.alcanzada === null ? "neutral" : m.alcanzada ? "success" : "danger"} label={m.alcanzada === null ? "Sin evaluar" : m.alcanzada ? "Alcanzada" : "No alcanzada"} /> },
  ];
  if (puedeGestionar) {
    metas.push({
      key: "a",
      header: "",
      align: "right",
      render: (m) => (
        <span className="flex justify-end gap-1">
          <Button size="sm" variant="ghost" onClick={() => void hacer(() => marcarMeta(m.id, true))}>Alcanzada</Button>
          <Button size="sm" variant="ghost" onClick={() => void hacer(() => marcarMeta(m.id, false))}>No alcanzada</Button>
          <Button size="sm" variant="ghost" onClick={() => void hacer(() => marcarMeta(m.id, null))}>Sin evaluar</Button>
          <Button size="sm" variant="ghost" onClick={() => { if (window.confirm("¿Quitar esta meta?")) void hacer(() => quitarPesv("meta", m.id)); }}>Quitar</Button>
        </span>
      ),
    });
  }

  const actividades: DataTableColumn<ActividadPesv>[] = [
    { key: "f", header: "Programada", render: (a) => fecha(a.programada) },
    { key: "t", header: "Tipo", render: (a) => TIPO_ACTIVIDAD_TEXTO[a.tipo] ?? a.tipo },
    { key: "d", header: "Actividad", render: (a) => a.descripcion },
    { key: "r", header: "Responsable", render: (a) => a.responsable ?? "—" },
    { key: "e", header: "Estado", render: (a) => <StatusBadge tone={a.ejecutada ? "success" : a.programada < hoy ? "danger" : "neutral"} label={a.ejecutada ? `Ejecutada ${fecha(a.ejecutada)}` : a.programada < hoy ? "Atrasada" : "Programada"} /> },
  ];
  if (puedeGestionar) {
    actividades.push({
      key: "a",
      header: "",
      align: "right",
      render: (a) => (
        <span className="flex justify-end gap-1">
          <Button size="sm" variant="ghost" onClick={() => void hacer(() => ejecutarActividad(a.id, a.ejecutada ? null : hoy))}>{a.ejecutada ? "Deshacer" : "Ejecutada hoy"}</Button>
          <Button size="sm" variant="ghost" onClick={() => { if (window.confirm("¿Quitar esta actividad?")) void hacer(() => quitarPesv("actividad", a.id)); }}>Quitar</Button>
        </span>
      ),
    });
  }

  const hallazgos: DataTableColumn<HallazgoPesv>[] = [
    { key: "o", header: "Origen", render: (h) => ORIGEN_HALLAZGO_TEXTO[h.origen] ?? h.origen },
    { key: "d", header: "Hallazgo", render: (h) => <span>{h.descripcion}{h.accion && <span className="block text-xs text-[color:var(--di-text-tertiary)]">Acción: {h.accion}</span>}</span> },
    { key: "r", header: "Responsable", render: (h) => h.responsable ?? "—" },
    { key: "v", header: "Fecha límite", render: (h) => fecha(h.vence) },
    { key: "e", header: "Estado", render: (h) => <StatusBadge tone={h.cerrado ? "success" : h.vence && h.vence < hoy ? "danger" : "warning"} label={h.cerrado ? `Cerrado ${fecha(h.cerrado)}` : h.vence && h.vence < hoy ? "Vencido" : "Abierto"} /> },
  ];
  if (puedeGestionar) {
    hallazgos.push({
      key: "a",
      header: "",
      align: "right",
      render: (h) => (
        <span className="flex justify-end gap-1">
          <Button size="sm" variant="ghost" onClick={() => void hacer(() => cerrarHallazgo(h.id, h.cerrado ? null : hoy))}>{h.cerrado ? "Reabrir" : "Cerrar hoy"}</Button>
          <Button size="sm" variant="ghost" onClick={() => { if (window.confirm("¿Quitar este hallazgo?")) void hacer(() => quitarPesv("hallazgo", h.id)); }}>Quitar</Button>
        </span>
      ),
    });
  }

  const filasActividades = (t?.actividades ?? []).filter((a) => !soloAtrasadas || (!a.ejecutada && a.programada < hoy));
  const filasHallazgos = (t?.hallazgos ?? []).filter((h) => !soloAbiertos || !h.cerrado);
  const estado = cargando ? "loading" : error ? "error" : "ready";

  const titulo = tab === "metas" ? "Metas del PESV" : tab === "hallazgos" ? "Hallazgos y mejora continua" : "Plan anual de trabajo";
  const descripcion =
    tab === "metas"
      ? "Objetivos medibles del año vinculados a los 13 indicadores del PESV."
      : tab === "hallazgos"
        ? "No conformidades de auditorías, inspecciones o siniestros con su acción correctiva y fecha límite."
        : "Cronograma anual de actividades de formación, mantenimiento preventivo y gestión vial.";

  return (
    <div className="flex flex-col gap-4 pb-8">
      <CabeceraModulo
        titulo={titulo}
        descripcion={descripcion}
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
            {puedeGestionar && tab === "plan" && <Button size="sm" onClick={() => setFormulario("actividad")}>+ Nueva actividad</Button>}
            {puedeGestionar && tab === "metas" && <Button size="sm" onClick={() => setFormulario("meta")}>+ Nueva meta</Button>}
            {puedeGestionar && tab === "hallazgos" && <Button size="sm" onClick={() => setFormulario("hallazgo")}>+ Nuevo hallazgo</Button>}
          </div>
        }
      />
      <SeccionesPesv actual={tab} />

      {tab === "plan" && (
        <>
          <div className="flex flex-wrap gap-2">
            <button
              type="button"
              onClick={() => setSoloAtrasadas(false)}
              className={`rounded-full border px-3 py-1 text-xs font-medium ${!soloAtrasadas ? "border-[color:var(--di-action)] bg-[var(--kit-hover)] font-semibold text-[color:var(--di-action)]" : "border-[color:var(--di-border)]"}`}
            >
              Todas ({t?.actividades.length ?? 0})
            </button>
            <button
              type="button"
              onClick={() => setSoloAtrasadas(true)}
              className={`rounded-full border px-3 py-1 text-xs font-medium ${soloAtrasadas ? "border-[color:var(--badge-danger-border)] bg-[var(--badge-danger-bg)] font-semibold text-[color:var(--badge-danger-fg)]" : "border-[color:var(--di-border)]"}`}
            >
              Solo atrasadas ({t?.atrasadas ?? 0})
            </button>
          </div>
          <DataTable
            ariaLabel="Actividades del plan anual"
            columns={actividades}
            rows={filasActividades}
            getRowKey={(a) => a.id}
            status={estado === "ready" && filasActividades.length === 0 ? "empty" : estado}
            emptyMessage={soloAtrasadas ? "No hay actividades atrasadas." : "Aún no hay actividades programadas."}
            errorMessage="No se pudo cargar el plan anual."
            onRetry={recargar}
          />
        </>
      )}

      {tab === "metas" && (
        <DataTable
          ariaLabel="Metas del año"
          columns={metas}
          rows={t?.metas ?? []}
          getRowKey={(m) => m.id}
          status={estado === "ready" && !t?.metas.length ? "empty" : estado}
          emptyMessage="Aún no hay metas registradas para este año."
          errorMessage="No se pudieron cargar las metas."
          onRetry={recargar}
        />
      )}

      {tab === "hallazgos" && (
        <>
          <div className="flex flex-wrap gap-2">
            <button
              type="button"
              onClick={() => setSoloAbiertos(false)}
              className={`rounded-full border px-3 py-1 text-xs font-medium ${!soloAbiertos ? "border-[color:var(--di-action)] bg-[var(--kit-hover)] font-semibold text-[color:var(--di-action)]" : "border-[color:var(--di-border)]"}`}
            >
              Todos ({t?.hallazgos.length ?? 0})
            </button>
            <button
              type="button"
              onClick={() => setSoloAbiertos(true)}
              className={`rounded-full border px-3 py-1 text-xs font-medium ${soloAbiertos ? "border-[color:var(--badge-warning-border)] bg-[var(--badge-warning-bg)] font-semibold text-[color:var(--badge-warning-fg)]" : "border-[color:var(--di-border)]"}`}
            >
              Solo abiertos ({t?.hallazgosAbiertos ?? 0})
            </button>
          </div>
          <DataTable
            ariaLabel="Hallazgos y acciones"
            columns={hallazgos}
            rows={filasHallazgos}
            getRowKey={(h) => h.id}
            status={estado === "ready" && filasHallazgos.length === 0 ? "empty" : estado}
            emptyMessage={soloAbiertos ? "No hay hallazgos abiertos." : "Aún no hay hallazgos registrados."}
            errorMessage="No se pudieron cargar los hallazgos."
            onRetry={recargar}
          />
        </>
      )}

      {formulario === "meta" && <MetaModal anio={anio} onClose={() => setFormulario(null)} onHecho={recargar} />}
      {formulario === "actividad" && <ActividadModal anio={anio} onClose={() => setFormulario(null)} onHecho={recargar} />}
      {formulario === "hallazgo" && <HallazgoModal anio={anio} onClose={() => setFormulario(null)} onHecho={recargar} />}
    </div>
  );
}
