"use client";

import { useEffect, useState } from "react";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { Interruptor } from "@flit/ui/Interruptor";
import { useToast } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import Link from "next/link";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { BarraConfiguracion } from "@/components/configuracion/BarraConfiguracion";
import { alternarFrente, cargarAlertas, cargarAvisos, correosDeTexto, ETIQUETA_FRENTE, guardarAlertas, guardarInformeMensual, marcarAvisosLeidos, type Bandeja, type ConfiguracionAlertas } from "@/lib/alertas/api";

/** Configuración del resumen diario de vencimientos. Cada empresa registra hasta 5 correos de contacto; apagado por defecto. */
export function AlertasVista({ puedeGestionar }: { puedeGestionar: boolean }) {
  const toast = useToast();
  const [config, setConfig] = useState<ConfiguracionAlertas | null>(null);
  const [error, setError] = useState(false);
  const [habilitada, setHabilitada] = useState(false);
  const [texto, setTexto] = useState("");
  const [enviando, setEnviando] = useState(false);
  const [frentes, setFrentes] = useState<string[]>([]);
  const [bandeja, setBandeja] = useState<Bandeja | null>(null);
  const [dia7Hab, setDia7Hab] = useState(false);
  const [dia7Texto, setDia7Texto] = useState("");
  const [dia7Ultimo, setDia7Ultimo] = useState<string | null>(null);
  const [guardandoDia7, setGuardandoDia7] = useState(false);

  useEffect(() => {
    const control = new AbortController();
    cargarAlertas(control.signal)
      .then((c) => {
        setConfig(c);
        setHabilitada(c.habilitada);
        setTexto(c.correos.join("\n"));
        setFrentes(c.frentes);
        setDia7Hab(c.informeDia7?.habilitada ?? c.habilitada);
        setDia7Texto((c.informeDia7?.correos ?? c.correos).join("\n"));
        setDia7Ultimo(c.informeDia7?.ultimoMesEnviado ?? null);
      })
      .catch((e: unknown) => {
        if (!control.signal.aborted) setError(true);
        void e;
      });
    cargarAvisos(control.signal).then(setBandeja).catch(() => undefined);
    return () => control.abort();
  }, []);

  const leerTodos = async () => {
    try {
      await marcarAvisosLeidos();
      setBandeja(await cargarAvisos());
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudieron marcar los avisos.", "error");
    }
  };

  const guardar = async () => {
    setEnviando(true);
    try {
      const c = await guardarAlertas(habilitada, correosDeTexto(texto), frentes);
      setConfig(c);
      setHabilitada(c.habilitada);
      setTexto(c.correos.join("\n"));
      toast.show("Alertas guardadas.");
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudieron guardar las alertas.", "error");
    } finally {
      setEnviando(false);
    }
  };

  const guardarDia7 = async () => {
    setGuardandoDia7(true);
    try {
      const r = await guardarInformeMensual(dia7Hab, correosDeTexto(dia7Texto));
      setDia7Hab(r.habilitada);
      setDia7Texto(r.correos.join("\n"));
      setDia7Ultimo(r.ultimoMesEnviado);
      toast.show("Programación del informe mensual (Día 7) guardada.");
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo guardar el informe mensual.", "error");
    } finally {
      setGuardandoDia7(false);
    }
  };

  if (error) return <p role="alert" className="text-sm text-[color:var(--di-text-secondary)]">No se pudo cargar la configuración de alertas.</p>;
  if (!config) return <p className="text-sm text-[color:var(--di-text-secondary)]">Cargando…</p>;

  return (
    <div className="flex w-full flex-col gap-5 pb-8">
      <CabeceraModulo
        titulo="Configuración · Alertas de vencimientos"
        descripcion={`Cada día enviamos un resumen de los vehículos con SOAT o revisión técnico-mecánica vencidos o que vencen en ${config.avisoDias} días o menos. Solo se envía si hay algo que avisar.`}
        acciones={<StatusBadge tone={habilitada ? "success" : "neutral"} label={habilitada ? "Activo" : "Inactivo"} />}
      />
      <BarraConfiguracion />
      <div className="grid gap-5 lg:grid-cols-2">
        <section className="flex flex-col gap-4 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
          <div className="flex items-center justify-between gap-3">
            <div>
              <h2 className="text-sm font-semibold">Enviar el resumen diario</h2>
              <p className="text-xs text-[color:var(--di-text-secondary)]">Activa o pausa el envío automático por correo para esta compañía.</p>
            </div>
            <Interruptor checked={habilitada} disabled={!puedeGestionar} onChange={setHabilitada} aria-label="Enviar el resumen diario" />
          </div>
      <fieldset className="flex flex-col gap-1 text-sm">
        <legend className="mb-1">Qué vigilar</legend>
        {config.frentesDisponibles.map((f) => (
          <label key={f} className="flex items-center gap-2">
            <input type="checkbox" checked={frentes.includes(f)} disabled={!puedeGestionar} onChange={() => setFrentes((previo) => alternarFrente(previo, f))} />
            {ETIQUETA_FRENTE[f] ?? f}
          </label>
        ))}
        <p className="text-xs text-[color:var(--di-text-tertiary)]">Comparendos e impuesto avisan solo si tu compañía tiene esos productos activos.</p>
      </fieldset>
      <label className="flex flex-col gap-1 text-sm">
        Correos que lo reciben (máximo 5, uno por línea)
        <textarea
          rows={5}
          value={texto}
          disabled={!puedeGestionar}
          onChange={(e) => setTexto(e.target.value)}
          className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] px-3 py-2 text-sm"
        />
      </label>
      {config.ultimoEnvio ? <p className="text-xs text-[color:var(--di-text-tertiary)]">Último resumen: {config.ultimoEnvio}.</p> : null}
      {puedeGestionar ? (
        <div>
          <Button onClick={() => void guardar()} cargando={enviando}>Guardar</Button>
        </div>
      ) : null}
        </section>
      <section aria-label="Bandeja de avisos" className="flex flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
        <div className="flex items-center justify-between">
          <h2 className="text-sm font-semibold">Bandeja de avisos{bandeja && bandeja.noLeidos > 0 ? ` (${bandeja.noLeidos} sin leer)` : ""}</h2>
          {bandeja && bandeja.noLeidos > 0 ? <Button size="sm" variant="ghost" onClick={() => void leerTodos()}>Marcar todo como leído</Button> : null}
        </div>
        {!bandeja || bandeja.filas.length === 0 ? <p className="text-sm text-[color:var(--di-text-secondary)]">Sin avisos por ahora.</p> : (
          <ul className="flex flex-col gap-2 text-sm">
            {bandeja.filas.map((a) => (
              <li key={a.id} className={`flex flex-wrap items-center gap-2 ${a.leido ? "opacity-60" : ""}`}>
                <StatusBadge tone={a.severidad === "alta" ? "danger" : "warning"} label={ETIQUETA_FRENTE[a.frente] ?? a.frente} />
                <Link className="underline" href={`/activos/vehiculo/${a.placa}`}>{a.titulo}</Link>
              </li>
            ))}
          </ul>
        )}
      </section>
      </div>

      {/* Programación explícita del Informe Mensual Día 7 (§2.12, §3.9) */}
      <section className="flex flex-col gap-4 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div>
            <h2 className="text-sm font-semibold">Informe Ejecutivo Mensual de Pendientes (Día 7 de cada mes)</h2>
            <p className="text-xs text-[color:var(--di-text-secondary)]">
              Envía automáticamente el día 7 (hora Colombia) la plantilla institucional con SOAT, RTM, Impuestos, Multas, costos y días en mora.
            </p>
          </div>
          <div className="flex items-center gap-3">
            <StatusBadge tone={dia7Hab ? "success" : "neutral"} label={dia7Hab ? "Programado Día 7" : "Pausado"} />
            <Interruptor checked={dia7Hab} disabled={!puedeGestionar} onChange={setDia7Hab} aria-label="Activar informe mensual día 7" />
          </div>
        </div>
        <label className="flex flex-col gap-1 text-sm">
          Destinatarios del informe mensual (máximo 5, uno por línea)
          <textarea
            rows={3}
            value={dia7Texto}
            disabled={!puedeGestionar}
            onChange={(e) => setDia7Texto(e.target.value)}
            placeholder="gerencia@empresa.com&#10;flota@empresa.com"
            className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface)] px-3 py-2 text-sm"
          />
        </label>
        {dia7Ultimo && <p className="text-xs text-[color:var(--di-text-tertiary)]">Último corte mensual enviado: {dia7Ultimo}.</p>}
        {puedeGestionar && (
          <div className="flex justify-end">
            <Button variant="secondary" onClick={() => void guardarDia7()} cargando={guardandoDia7}>
              Guardar informe mensual Día 7
            </Button>
          </div>
        )}
      </section>
    </div>
  );
}
