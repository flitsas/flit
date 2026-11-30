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
  ESTADO_CONSULTAS,
  formDeCanal,
  horaColombia,
  INTERVALO_MINIMO,
  proveedoresDelCanal,
  RESULTADO_CICLO,
  type FormCanal,
} from "@/lib/comparendos/agenda";
import { formatFechaHora } from "@/lib/format/date";
import { HINT_CLS, INPUT_CLS, LABEL_CLS } from "./estilos";

function Horas({ horas, onCambio }: { horas: string[]; onCambio: (h: string[]) => void }) {
  const [nueva, setNueva] = useState("");
  const [error, setError] = useState<string | null>(null);
  const agregar = () => {
    const r = agregarHora(horas, nueva);
    if (!r) {
      setError("Escribe la hora como HH:mm (por ejemplo 07:00).");
      return;
    }
    onCambio(r);
    setNueva("");
    setError(null);
  };
  return (
    <div className="flex flex-col gap-1">
      <div className="flex flex-wrap items-center gap-1.5">
        {horas.map((h) => (
          <span key={h} {...etiquetaKit({ c: "var(--color-flit-brand)", ct: "var(--flit-brand-ink)" })}>
            {h}
            <button type="button" aria-label={`Quitar ${h}`} onClick={() => onCambio(horas.filter((x) => x !== h))}>
              <Icono nombre="cerrar" className="h-3 w-3" />
            </button>
          </span>
        ))}
        <input
          className={`${INPUT_CLS} w-24`}
          value={nueva}
          placeholder="07:00"
          aria-label="Nueva hora"
          onChange={(e) => setNueva(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === "Enter") {
              e.preventDefault();
              agregar();
            }
          }}
        />
        <PnButton onClick={agregar}>Agregar hora</PnButton>
      </div>
      {error && (
        <span role="alert" className="text-xs text-destructive">
          {error}
        </span>
      )}
    </div>
  );
}

function Canal({
  tenantId,
  canal,
  proveedores,
  onGuardado,
}: {
  tenantId: string;
  canal: ComparendosCanal;
  proveedores: ComparendosProveedor[];
  onGuardado: () => void;
}) {
  const toast = useToast();
  const base = formDeCanal(canal);
  const clave = JSON.stringify(base);
  const [form, setForm] = useState<{ base: string; valores: FormCanal } | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const f = form && form.base === clave ? form.valores : base;
  const cambiar = (parcial: Partial<FormCanal>) => setForm({ base: clave, valores: { ...f, ...parcial } });
  const opciones = proveedoresDelCanal(proveedores, canal.canal);
  const errores = erroresCanal(f, proveedores, canal.canal);
  const sucio = JSON.stringify(f) !== clave;
  const idBase = `comparendos-canal-${canal.canal}`;

  async function guardar() {
    setBusy(true);
    setError(null);
    try {
      await saveComparendosCanal(tenantId, canal.canal, cuerpoCanal(f));
      setForm(null);
      toast.show(`${canal.etiqueta}: guardado.`, "success");
      onGuardado();
    } catch (e) {
      setError(comparendosErrorMessage(e, "No se pudo guardar el canal."));
    } finally {
      setBusy(false);
    }
  }

  return (
    <fieldset className="flex flex-col gap-3 border-t border-border pt-4 first:border-t-0 first:pt-0">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="flex flex-col gap-0.5">
          <legend className="text-sm font-semibold text-flit-primary">{canal.etiqueta}</legend>
          <span className={HINT_CLS}>
            Última: {canal.ultimaConsulta ? formatFechaHora(canal.ultimaConsulta) : "nunca"}
            {canal.ultimoResultado && ` (${RESULTADO_CICLO[canal.ultimoResultado] ?? canal.ultimoResultado})`} · Próxima:{" "}
            {canal.proximaConsulta ? horaColombia(canal.proximaConsulta) : "—"}
          </span>
        </div>
        <div className="flex items-center gap-2 text-xs font-semibold text-flit-primary">
          <span id={`${idBase}-encendido`}>Consultar este canal</span>
          <Interruptor
            checked={f.encendido}
            onChange={(v) => cambiar({ encendido: v })}
            aria-labelledby={`${idBase}-encendido`}
          />
        </div>
      </div>

      <div className="grid grid-cols-1 gap-3 md:grid-cols-3">
        <label className={LABEL_CLS}>
          Proveedor
          <select className={INPUT_CLS} value={f.proveedor} onChange={(e) => cambiar({ proveedor: e.target.value })}>
            <option value="">Elige el proveedor</option>
            {opciones.map((p) => (
              <option key={p.clave} value={p.clave} disabled={!p.conectado}>
                {p.nombre}
                {p.conectado ? "" : " (no conectado)"}
              </option>
            ))}
          </select>
          {opciones
            .filter((p) => !p.conectado && (!f.proveedor || p.clave === f.proveedor))
            .map((p) => (
              <span key={p.clave} className={HINT_CLS}>
                {p.nombre}: {p.motivo ?? "no conectado"}
              </span>
            ))}
        </label>
        <label className={LABEL_CLS}>
          Agenda
          <select
            className={INPUT_CLS}
            value={f.modo}
            onChange={(e) => cambiar({ modo: e.target.value as FormCanal["modo"] })}
          >
            <option value="HorasFijas">A horas fijas</option>
            <option value="Intervalo">Cada cierto tiempo</option>
          </select>
        </label>
        <div className="flex items-center gap-2 self-end pb-2 text-xs font-semibold text-flit-primary">
          <span id={`${idBase}-habiles`}>Solo días hábiles</span>
          <Interruptor
            checked={f.soloDiasHabiles}
            onChange={(v) => cambiar({ soloDiasHabiles: v })}
            aria-labelledby={`${idBase}-habiles`}
          />
        </div>
      </div>

      {f.modo === "HorasFijas" ? (
        <div className={LABEL_CLS}>
          Horas de consulta (hora de Colombia)
          <Horas horas={f.horas} onCambio={(horas) => cambiar({ horas })} />
        </div>
      ) : (
        <div className="grid grid-cols-1 gap-3 md:grid-cols-3">
          <label className={LABEL_CLS}>
            Cada (minutos, mínimo {INTERVALO_MINIMO})
            <input
              className={INPUT_CLS}
              inputMode="numeric"
              value={f.intervaloMinutos}
              onChange={(e) => cambiar({ intervaloMinutos: e.target.value })}
            />
          </label>
          <label className={LABEL_CLS}>
            Desde
            <input className={INPUT_CLS} type="time" value={f.desde} onChange={(e) => cambiar({ desde: e.target.value })} />
          </label>
          <label className={LABEL_CLS}>
            Hasta
            <input className={INPUT_CLS} type="time" value={f.hasta} onChange={(e) => cambiar({ hasta: e.target.value })} />
          </label>
        </div>
      )}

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
      <div className="flex justify-end gap-2">
        <PnButton disabled={!sucio || busy} onClick={() => setForm(null)}>
          Descartar
        </PnButton>
        <PnButton variant="primary" disabled={!sucio || errores.length > 0} loading={busy} onClick={() => void guardar()}>
          Guardar canal
        </PnButton>
      </div>
    </fieldset>
  );
}

export function ComparendosFrecuenciaSection({ tenantId }: { tenantId: string }) {
  const toast = useToast();
  const [vista, setVista] = useState<ComparendosConsultasVista | null>(null);
  const [status, setStatus] = useState<UiStatus>("loading");
  const [errorMessage, setErrorMessage] = useState("No se pudo cargar la frecuencia de consulta.");
  const [confirmar, setConfirmar] = useState<"activar" | "pausar" | null>(null);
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

  const encendidos = vista ? vista.canales.filter((c) => c.encendido && c.configurado).length : 0;
  const estado = vista ? (ESTADO_CONSULTAS[vista.estado] ?? ESTADO_CONSULTAS.Borrador) : null;

  async function ejecutar() {
    if (!confirmar) return;
    setBusy(true);
    setError(null);
    try {
      await changeComparendosConsultas(tenantId, confirmar);
      toast.show(confirmar === "activar" ? "Consultas activadas." : "Consultas pausadas.", "success");
      setConfirmar(null);
      void load();
    } catch (e) {
      setError(comparendosErrorMessage(e, "No se pudo cambiar el estado."));
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="flex flex-col gap-4" aria-labelledby="comparendos-frecuencia-titulo">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="flex max-w-3xl flex-col gap-1">
          <div className="flex flex-wrap items-center gap-2">
            <h3 id="comparendos-frecuencia-titulo" className="text-sm font-semibold text-flit-primary">
              Frecuencia de consulta
            </h3>
            {estado && <StatusBadge label={estado.etiqueta} tone={estado.tono} />}
            {vista?.activadaEn && <span className={HINT_CLS}>Activada el {formatFechaHora(vista.activadaEn)}</span>}
          </div>
          <p className="text-xs text-muted-foreground">
            Cada cuánto se consultan los comparendos de esta compañía. Sin configuración no se consulta nada: guarda cada
            canal y activa las consultas.
          </p>
        </div>
        {vista &&
          (vista.estado === "Activa" ? (
            <PnButton onClick={() => setConfirmar("pausar")}>
              Pausar consultas
            </PnButton>
          ) : (
            <PnButton
              variant="primary"
              disabled={vista.productoHabilitado === false || encendidos === 0}
              onClick={() => setConfirmar("activar")}
            >
              Activar consultas
            </PnButton>
          ))}
      </div>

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
          {vista && (
            <div className="flex flex-col gap-4">
              {vista.canales.map((c) => (
                <Canal
                  key={`${c.canal}:${JSON.stringify(c)}`}
                  tenantId={tenantId}
                  canal={c}
                  proveedores={vista.proveedores ?? []}
                  onGuardado={() => void load()}
                />
              ))}
            </div>
          )}
        </UiStateBoundary>
      )}

      {confirmar && (
        <Modal
          open
          onClose={() => setConfirmar(null)}
          busy={busy}
          icono="consulta"
          size="md"
          title={confirmar === "activar" ? "¿Activar las consultas?" : "¿Pausar las consultas?"}
          description={
            confirmar === "activar"
              ? `Desde ahora se consultan los ${encendidos} canal${encendidos === 1 ? "" : "es"} encendido${encendidos === 1 ? "" : "s"} en su agenda. Queda en el historial.`
              : "No se consulta nada hasta volver a activar. Los datos de la compañía no se tocan. Queda en el historial."
          }
          footer={
            <div className="flex justify-end gap-2">
              <PnButton onClick={() => setConfirmar(null)} disabled={busy}>
                Cancelar
              </PnButton>
              <PnButton variant="primary" loading={busy} onClick={() => void ejecutar()}>
                {confirmar === "activar" ? "Sí, activar" : "Sí, pausar"}
              </PnButton>
            </div>
          }
        >
          {error ? (
            <InlineAlert tone="error" compact>
              {error}
            </InlineAlert>
          ) : (
            <span className="sr-only">Confirmación</span>
          )}
        </Modal>
      )}
    </section>
  );
}
