"use client";

import { useEffect, useState } from "react";
import { Button } from "@flit/ui/Button";
import { useToast } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import Link from "next/link";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { BarraConfiguracion } from "@/components/configuracion/BarraConfiguracion";
import { alternarFrente, cargarAlertas, cargarAvisos, correosDeTexto, ETIQUETA_FRENTE, guardarAlertas, marcarAvisosLeidos, type Bandeja, type ConfiguracionAlertas } from "@/lib/alertas/api";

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

  useEffect(() => {
    const control = new AbortController();
    cargarAlertas(control.signal)
      .then((c) => {
        setConfig(c);
        setHabilitada(c.habilitada);
        setTexto(c.correos.join("\n"));
        setFrentes(c.frentes);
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

  if (error) return <p role="alert" className="text-sm text-[color:var(--di-text-secondary)]">No se pudo cargar la configuración de alertas.</p>;
  if (!config) return <p className="text-sm text-[color:var(--di-text-secondary)]">Cargando…</p>;

  return (
    <section className="flex max-w-2xl flex-col gap-4 pb-8">
      <BarraConfiguracion />
      <header className="flex flex-wrap items-start justify-between gap-2">
        <div>
          <h1 className="text-xl font-semibold">Alertas de vencimientos</h1>
          <p className="mt-1 text-sm text-[color:var(--di-text-secondary)]">
            Cada día enviamos un resumen de los vehículos con SOAT o revisión técnico-mecánica vencidos o que vencen en {config.avisoDias} días o menos.
            Solo se envía si hay algo que avisar.
          </p>
        </div>
        <StatusBadge tone={habilitada ? "success" : "neutral"} label={habilitada ? "Activo" : "Inactivo"} />
      </header>
      <label className="flex items-center gap-2 text-sm">
        <input type="checkbox" checked={habilitada} disabled={!puedeGestionar} onChange={(e) => setHabilitada(e.target.checked)} />
        Enviar el resumen diario
      </label>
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
      <section aria-label="Bandeja de avisos" className="flex flex-col gap-2">
        <div className="flex items-center justify-between">
          <h2 className="font-semibold">Bandeja de avisos{bandeja && bandeja.noLeidos > 0 ? ` (${bandeja.noLeidos} sin leer)` : ""}</h2>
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
    </section>
  );
}
