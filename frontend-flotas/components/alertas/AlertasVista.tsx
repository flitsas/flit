"use client";

import { useEffect, useState } from "react";
import { Button } from "@flit/ui/Button";
import { useToast } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import { cargarAlertas, correosDeTexto, guardarAlertas, type ConfiguracionAlertas } from "@/lib/alertas/api";

/** Configuración del resumen diario de vencimientos. Cada empresa registra hasta 5 correos de contacto; apagado por defecto. */
export function AlertasVista({ puedeGestionar }: { puedeGestionar: boolean }) {
  const toast = useToast();
  const [config, setConfig] = useState<ConfiguracionAlertas | null>(null);
  const [error, setError] = useState(false);
  const [habilitada, setHabilitada] = useState(false);
  const [texto, setTexto] = useState("");
  const [enviando, setEnviando] = useState(false);

  useEffect(() => {
    const control = new AbortController();
    cargarAlertas(control.signal)
      .then((c) => {
        setConfig(c);
        setHabilitada(c.habilitada);
        setTexto(c.correos.join("\n"));
      })
      .catch((e: unknown) => {
        if (!control.signal.aborted) setError(true);
        void e;
      });
    return () => control.abort();
  }, []);

  const guardar = async () => {
    setEnviando(true);
    try {
      const c = await guardarAlertas(habilitada, correosDeTexto(texto));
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
    <section className="flex max-w-xl flex-col gap-4">
      <header>
        <h1 className="text-xl font-semibold">Alertas de vencimientos</h1>
        <p className="mt-1 text-sm text-[color:var(--di-text-secondary)]">
          Cada día enviamos un resumen de los vehículos con SOAT o revisión técnico-mecánica vencidos o que vencen en {config.avisoDias} días o menos.
          Solo se envía si hay algo que avisar.
        </p>
      </header>
      <label className="flex items-center gap-2 text-sm">
        <input type="checkbox" checked={habilitada} disabled={!puedeGestionar} onChange={(e) => setHabilitada(e.target.checked)} />
        Enviar el resumen diario
      </label>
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
  );
}
