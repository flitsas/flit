"use client";

// HU #14768 (Feature #14766, Épica #12553) AC5 — Frecuencia de consulta de Comparendos de la compañía. Por canal se
// define proveedor, agenda (horas fijas o cada cierto tiempo), solo días hábiles y si el canal está encendido; luego se
// activan las consultas. Sin configuración no hay consulta (no hay valor por defecto) y se puede pausar. Mismas reglas
// que la pantalla «Consultas automáticas» de Comparendos (HU #13522).
import { useCallback, useEffect, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { Interruptor } from "@flit/ui/Interruptor";
import { etiquetaKit } from "@flit/ui/StatusBadge";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { useToast } from "@/components/admin/Toast";
import { CarLoaderModal } from "@/components/atom/CarLoader";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { Modal } from "@/components/atom/Modal";
import { StatusBadge } from "@/components/atom/StatusBadge";
import { PnButton } from "@/components/admin/plataforma/persona-natural/pn-componentes";
import { changeComparendosConsultas, comparendosErrorMessage, getComparendosConsultas, saveComparendosCanal } from "@/lib/api/admin-comparendos";
import type { ComparendosCanal, ComparendosConsultasVista, ComparendosProveedor } from "@/lib/api/types";
import {
  agregarHora,
  cuerpoCanal,
  erroresCanal,
  formDeCanal,
  horaColombia,
  horarioCanal,
  nombreProveedor,
  proveedoresDelCanal,
  ultimaConsultaTexto,
  type FormCanal,
} from "@/lib/comparendos/agenda";
import { formatFechaHora } from "@/lib/format/date";
import { HINT_CLS, INPUT_CLS, LABEL_CLS } from "./estilos";

const HORAS_DIA = Array.from({ length: 24 }, (_, i) => String(i).padStart(2, "0"));
const MINUTOS = ["00", "15", "30", "45"];
const INTERVALOS = [30, 60, 120, 180, 240];
const MEDIAS_HORAS = HORAS_DIA.flatMap((h) => [`${h}:00`, `${h}:30`]);

function Horas({ horas, onCambio }: { horas: string[]; onCambio: (h: string[]) => void }) {
  const [hh, setHh] = useState("07");
  const [mm, setMm] = useState("00");
  const elegida = `${hh}:${mm}`;
  const repetida = horas.includes(elegida);
  const agregar = () => {
    const r = agregarHora(horas, elegida);
    if (r) onCambio(r);
  };
  return (
    <div className="flex flex-col gap-2">
      {horas.length > 0 && (
        <ul className="flex flex-wrap items-center gap-1.5" aria-label="Horas elegidas">
          {horas.map((h) => (
            <li key={h}>
              <span {...etiquetaKit({ c: "var(--color-flit-brand)", ct: "var(--flit-brand-ink)" })}>
                {h}
                <button type="button" aria-label={`Quitar ${h}`} onClick={() => onCambio(horas.filter((x) => x !== h))}>
                  <Icono nombre="cerrar" className="h-3 w-3" />
                </button>
              </span>
            </li>
          ))}
        </ul>
      )}
      <div className="flex flex-wrap items-end gap-2">
        <label className="flex flex-col gap-1 text-xs font-semibold text-flit-primary">
          Hora
          <select className={`${INPUT_CLS} w-24`} value={hh} onChange={(e) => setHh(e.target.value)}>
            {HORAS_DIA.map((h) => (
              <option key={h} value={h}>
                {h}
              </option>
            ))}
          </select>
        </label>
        <label className="flex flex-col gap-1 text-xs font-semibold text-flit-primary">
          Minutos
          <select className={`${INPUT_CLS} w-24`} value={mm} onChange={(e) => setMm(e.target.value)}>
            {MINUTOS.map((m) => (
              <option key={m} value={m}>
                {m}
              </option>
            ))}
          </select>
        </label>
        <PnButton onClick={agregar} disabled={repetida} aria-label={`Agregar ${elegida}`}>
          Agregar
        </PnButton>
        {repetida && <span className="pb-3 text-xs text-muted-foreground">{elegida} ya está en la lista.</span>}
      </div>
    </div>
  );
}

function SelectorHora({ etiqueta, valor, onCambio }: { etiqueta: string; valor: string; onCambio: (v: string) => void }) {
  const opciones = MEDIAS_HORAS.includes(valor) || !valor ? MEDIAS_HORAS : [...MEDIAS_HORAS, valor].sort();
  return (
    <label className={LABEL_CLS}>
      {etiqueta}
      <select className={INPUT_CLS} value={valor} onChange={(e) => onCambio(e.target.value)}>
        {opciones.map((o) => (
          <option key={o} value={o}>
            {o}
          </option>
        ))}
      </select>
    </label>
  );
}

function FormularioCanal({
  canal,
  f,
  cambiar,
  proveedores,
}: {
  canal: ComparendosCanal;
  f: FormCanal;
  cambiar: (p: Partial<FormCanal>) => void;
  proveedores: ComparendosProveedor[];
}) {
  const opciones = proveedoresDelCanal(proveedores, canal.canal);
  const idBase = `comparendos-canal-${canal.canal}`;
  return (
    <div className="flex flex-col gap-4">
      <div className="flex items-center gap-2 text-sm font-semibold text-flit-primary">
        <span id={`${idBase}-encendido`}>Consultar este canal</span>
        <Interruptor checked={f.encendido} onChange={(v) => cambiar({ encendido: v })} aria-labelledby={`${idBase}-encendido`} />
      </div>
      <div className="grid grid-cols-1 gap-3 md:grid-cols-2">
        <label className={LABEL_CLS}>
          Proveedor
          <select className={INPUT_CLS} value={f.proveedor} onChange={(e) => cambiar({ proveedor: e.target.value })}>
            <option value="">Elige el proveedor</option>
            {opciones.map((p) => (
              <option key={p.clave} value={p.clave} disabled={!p.conectado}>
                {nombreProveedor(p.nombre)}
                {p.conectado ? "" : " (no conectado)"}
              </option>
            ))}
          </select>
          {opciones
            .filter((p) => !p.conectado && (!f.proveedor || p.clave === f.proveedor))
            .map((p) => (
              <span key={p.clave} className={HINT_CLS}>
                {nombreProveedor(p.nombre)}: {p.motivo ?? "no conectado"}
              </span>
            ))}
        </label>
        <label className={LABEL_CLS}>
          Agenda
          <select className={INPUT_CLS} value={f.modo} onChange={(e) => cambiar({ modo: e.target.value as FormCanal["modo"] })}>
            <option value="HorasFijas">A horas fijas</option>
            <option value="Intervalo">Cada cierto tiempo</option>
          </select>
        </label>
      </div>
      {f.modo === "HorasFijas" ? (
        <div className={LABEL_CLS}>
          Horas de consulta (hora de Colombia)
          <Horas horas={f.horas} onCambio={(horas) => cambiar({ horas })} />
        </div>
      ) : (
        <div className="flex flex-col gap-2">
          <div className="grid grid-cols-1 gap-3 md:grid-cols-3">
            <label className={LABEL_CLS}>
              Cada
              <select className={INPUT_CLS} value={f.intervaloMinutos} onChange={(e) => cambiar({ intervaloMinutos: e.target.value })}>
                {(INTERVALOS.includes(Number(f.intervaloMinutos)) ? INTERVALOS : [...INTERVALOS, Number(f.intervaloMinutos)].sort((x, y) => x - y)).map((n) => (
                  <option key={n} value={String(n)}>
                    {n < 60 ? `${n} min` : n % 60 === 0 ? `${n / 60} ${n === 60 ? "hora" : "horas"}` : `${n} min`}
                  </option>
                ))}
              </select>
            </label>
            <SelectorHora etiqueta="Desde" valor={f.desde} onCambio={(desde) => cambiar({ desde })} />
            <SelectorHora etiqueta="Hasta" valor={f.hasta} onCambio={(hasta) => cambiar({ hasta })} />
          </div>
          {f.desde >= f.hasta && (
            <span role="alert" className="text-xs text-destructive">
              «Hasta» debe ser posterior a «Desde».
            </span>
          )}
        </div>
      )}
      <div className="flex items-center gap-2 text-sm font-semibold text-flit-primary">
        <span id={`${idBase}-habiles`}>Solo días hábiles</span>
        <Interruptor checked={f.soloDiasHabiles} onChange={(v) => cambiar({ soloDiasHabiles: v })} aria-labelledby={`${idBase}-habiles`} />
      </div>
    </div>
  );
}

function EditarCanalModal({
  tenantId,
  canal,
  vista,
  onClose,
  onGuardado,
}: {
  tenantId: string;
  canal: ComparendosCanal;
  vista: ComparendosConsultasVista;
  onClose: () => void;
  onGuardado: () => void;
}) {
  const toast = useToast();
  const base = formDeCanal(canal);
  const [f, setF] = useState<FormCanal>(base);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const proveedores = vista.proveedores ?? [];
  const errores = erroresCanal(f, proveedores, canal.canal);
  const sucio = JSON.stringify(f) !== JSON.stringify(base);

  async function guardar() {
    setBusy(true);
    setError(null);
    try {
      await saveComparendosCanal(tenantId, canal.canal, cuerpoCanal(f));
    } catch (e) {
      setError(comparendosErrorMessage(e, "No se pudo guardar el canal."));
      setBusy(false);
      return;
    }
    // Un canal encendido con las consultas sin activar: se activan en el mismo paso.
    const activar = f.encendido && vista.estado !== "Activa" && vista.productoHabilitado !== false;
    if (activar) {
      try {
        await changeComparendosConsultas(tenantId, "activar");
      } catch (e) {
        setError(`El canal se guardó, pero no se pudieron activar las consultas. ${comparendosErrorMessage(e, "Inténtalo de nuevo.")}`);
        setBusy(false);
        onGuardado();
        return;
      }
    }
    toast.show(activar ? "Canal guardado y consultas activadas." : "Canal guardado.", "success");
    setBusy(false);
    onGuardado();
    onClose();
  }

  return (
    <Modal
      open
      onClose={onClose}
      busy={busy}
      icono="consulta"
      size="lg"
      title={`${canal.configurado ? "Editar" : "Configurar"} ${canal.etiqueta}`}
      footer={
        <div className="flex justify-end gap-2">
          <PnButton onClick={onClose} disabled={busy}>
            Cancelar
          </PnButton>
          <PnButton variant="primary" disabled={!sucio || errores.length > 0 || busy} loading={busy} onClick={() => void guardar()}>
            Guardar
          </PnButton>
        </div>
      }
    >
      <div className="flex flex-col gap-4">
        <FormularioCanal canal={canal} f={f} cambiar={(p) => setF((x) => ({ ...x, ...p }))} proveedores={proveedores} />
        {sucio && errores.length > 0 && (
          <InlineAlert tone="warning" compact>
            {errores.join(" ")}
          </InlineAlert>
        )}
        {error && (
          <InlineAlert tone="error" compact>
            {error}
          </InlineAlert>
        )}
      </div>
    </Modal>
  );
}

function TarjetaCanal({ canal, proveedores, onEditar }: { canal: ComparendosCanal; proveedores: ComparendosProveedor[]; onEditar: () => void }) {
  const h = horarioCanal(canal);
  const chip = !canal.configurado
    ? { label: "Sin configurar", tone: "neutral" as const }
    : canal.encendido
      ? { label: "Encendido", tone: "success" as const }
      : { label: "Apagado", tone: "warning" as const };
  const prov = proveedores.find((p) => p.clave === canal.proveedor);
  return (
    <li className="flex flex-wrap items-center justify-between gap-3 rounded-[14px] border border-border bg-card px-4 py-3 shadow-[var(--shadow-card)]">
      <div className="flex min-w-0 flex-col gap-1">
        <div className="flex flex-wrap items-center gap-2">
          <span className="text-sm font-semibold text-flit-primary">{canal.etiqueta}</span>
          <StatusBadge label={chip.label} tone={chip.tone} />
        </div>
        {canal.configurado ? (
          <>
            <span className="text-sm text-flit-primary">
              {h.cuando} · {h.dias}
              {prov ? ` · ${nombreProveedor(prov.nombre)}` : ""}
            </span>
            <span className={HINT_CLS}>
              Última: {ultimaConsultaTexto(canal)} · Próxima: {canal.proximaConsulta ? horaColombia(canal.proximaConsulta) : "—"}
            </span>
          </>
        ) : (
          <span className={HINT_CLS}>Sin horario: no se consulta.</span>
        )}
      </div>
      <PnButton variant={canal.configurado ? undefined : "primary"} onClick={onEditar} aria-label={`${canal.configurado ? "Editar" : "Configurar"} ${canal.etiqueta}`}>
        {canal.configurado ? "Editar" : "Configurar"}
      </PnButton>
    </li>
  );
}

export function ComparendosFrecuenciaSection({ tenantId }: { tenantId: string }) {
  const toast = useToast();
  const [vista, setVista] = useState<ComparendosConsultasVista | null>(null);
  const [status, setStatus] = useState<UiStatus>("loading");
  const [errorMessage, setErrorMessage] = useState("No se pudo cargar la frecuencia de consulta.");
  const [editando, setEditando] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setStatus("loading");
      try {
        const v = await getComparendosConsultas(tenantId, signal);
        if (signal?.aborted) return;
        setVista(v);
        setStatus(v.canales.length === 0 ? "empty" : "ready");
      } catch (e) {
        if (signal?.aborted) return;
        setErrorMessage(comparendosErrorMessage(e, "No se pudo cargar la frecuencia de consulta."));
        setStatus("error");
      }
    },
    [tenantId],
  );

  useEffect(() => {
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga async: los setState ocurren tras el await
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  const encendidos = vista ? vista.canales.filter((c) => c.encendido && c.configurado) : [];
  const general = !vista
    ? null
    : vista.estado === "Activa"
      ? { etiqueta: "Consultas activas", tono: "success" as const }
      : vista.estado === "Pausada"
        ? { etiqueta: "Consultas pausadas", tono: "warning" as const }
        : { etiqueta: "Sin configurar", tono: "neutral" as const };
  const resumen = encendidos
    .map((c) => {
      const h = horarioCanal(c);
      return `${c.etiqueta} ${h.cuando.charAt(0).toLowerCase()}${h.cuando.slice(1)}, ${h.dias}`;
    })
    .join("; ");

  async function cambiarEstado(accion: "activar" | "pausar") {
    setBusy(true);
    setError(null);
    try {
      await changeComparendosConsultas(tenantId, accion);
      toast.show(accion === "activar" ? "Consultas reanudadas." : "Consultas pausadas.", "success");
      void load();
    } catch (e) {
      setError(comparendosErrorMessage(e, "No se pudo cambiar el estado."));
    } finally {
      setBusy(false);
    }
  }

  const canalEditado = vista?.canales.find((c) => c.canal === editando) ?? null;

  return (
    <section className="flex flex-col gap-4" aria-labelledby="comparendos-frecuencia-titulo">
      <h3 id="comparendos-frecuencia-titulo" className="text-base font-semibold text-flit-primary">
        Frecuencia de consulta
      </h3>

      {vista?.productoHabilitado === false && (
        <InlineAlert tone="warning" title="La compañía no tiene Comparendos habilitado">
          Mientras el producto no esté encendido en la pestaña Productos no se consulta nada y no se pueden activar las
          consultas.
        </InlineAlert>
      )}

      {status === "loading" ? (
        <CarLoaderModal label="Cargando frecuencia de consulta…" />
      ) : (
        <UiStateBoundary
          status={status}
          emptyMessage="Esta compañía todavía no tiene canales de consulta para configurar."
          errorMessage={errorMessage}
          onRetry={() => void load()}
        >
          {vista && general && (
            <div className="flex flex-col gap-4">
              <div className="flex flex-wrap items-center justify-between gap-3 rounded-[14px] border border-border bg-card px-4 py-3 shadow-[var(--shadow-card)]">
                <div className="flex min-w-0 flex-col gap-1">
                  <div className="flex flex-wrap items-center gap-2">
                    <StatusBadge label={general.etiqueta} tone={general.tono} />
                    {vista.activadaEn && vista.estado === "Activa" && (
                      <span className={HINT_CLS}>Desde el {formatFechaHora(vista.activadaEn)}</span>
                    )}
                  </div>
                  <p className="text-sm text-flit-primary">
                    {resumen || "Configura un canal y enciéndelo para empezar a consultar."}
                  </p>
                </div>
                {vista.estado === "Activa" ? (
                  <PnButton variant="primary" disabled={busy} loading={busy} onClick={() => void cambiarEstado("pausar")}>
                    Pausar
                  </PnButton>
                ) : vista.estado === "Pausada" ? (
                  <PnButton
                    variant="primary"
                    disabled={busy || vista.productoHabilitado === false || encendidos.length === 0}
                    loading={busy}
                    onClick={() => void cambiarEstado("activar")}
                  >
                    Reanudar
                  </PnButton>
                ) : null}
              </div>

              {error && (
                <InlineAlert tone="error" compact>
                  {error}
                </InlineAlert>
              )}
              {vista.estado === "Activa" && encendidos.length === 0 && (
                <InlineAlert tone="warning" compact>
                  No queda ningún canal encendido, así que no se consulta nada. Pausa las consultas si no las vas a usar.
                </InlineAlert>
              )}

              <ul className="flex flex-col gap-3" aria-label="Canales de consulta">
                {vista.canales.map((c) => (
                  <TarjetaCanal key={c.canal} canal={c} proveedores={vista.proveedores ?? []} onEditar={() => setEditando(c.canal)} />
                ))}
              </ul>
            </div>
          )}
        </UiStateBoundary>
      )}

      {vista && canalEditado && (
        <EditarCanalModal
          key={canalEditado.canal}
          tenantId={tenantId}
          canal={canalEditado}
          vista={vista}
          onClose={() => setEditando(null)}
          onGuardado={() => void load()}
        />
      )}
    </section>
  );
}
