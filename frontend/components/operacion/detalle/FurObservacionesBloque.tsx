"use client";

import { useState } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { tramitesClient } from "@/lib/api/tramites-client";
import { DETALLE_NAVY } from "./detalle-visual";

/** Clave de `fieldValues` donde el backend deja la observación vigente del FUR (HU #14949). */
export const FUR_OBSERVATIONS_KEY = "fur_observations";
export const FUR_OBSERVACION_MAX = 2000;

const AYUDA = "Se imprime en el recuadro de observaciones del FUR. Puede quedar vacía.";
const AVISO_REGENERA =
  "Al guardar, el FUR se genera de nuevo con esta observación y el consolidado se vuelve a armar. El trámite sigue en Entregado.";
const MSG_NO_REGENERO =
  "La observación se guardó, pero el FUR no se pudo regenerar. Intente de nuevo.";

function mensajeError(err: unknown): string {
  const status = (err as { status?: number } | null)?.status;
  if (status === 409)
    return "El trámite ya no está en Entregado; la observación no se puede cambiar.";
  if (status === 422)
    return `La observación supera los ${FUR_OBSERVACION_MAX.toLocaleString("es-CO")} caracteres.`;
  return "No se pudo guardar la observación. Intente de nuevo.";
}

/**
 * HU #14950 (Feature #14942) — «Observaciones del FUR». Editable solo con el trámite en `entregado` y sin
 * modo solo lectura; en cualquier otro caso muestra el valor (si lo hay) sin editarlo.
 */
export function FurObservacionesBloque({
  instanceId,
  tenantId,
  estado,
  valor,
  soloLectura = false,
  onGuardado,
}: {
  instanceId: string;
  tenantId?: string;
  estado: string | undefined;
  /** Observación vigente (`fieldValues.fur_observations`). */
  valor: string | null | undefined;
  soloLectura?: boolean;
  /** Se invoca tras un guardado exitoso para refrescar el detalle. */
  onGuardado?: () => void;
}) {
  const actual = valor ?? "";
  const [borrador, setBorrador] = useState(actual);
  const [guardando, setGuardando] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [aviso, setAviso] = useState<{ tone: "success" | "warning"; texto: string } | null>(null);

  // Al reabrir o refrescar el detalle, el campo vuelve a mostrar lo guardado (ajuste de estado en render).
  const [ref, setRef] = useState({ actual, instanceId });
  if (ref.actual !== actual || ref.instanceId !== instanceId) {
    setRef({ actual, instanceId });
    setBorrador(actual);
  }

  const editable = estado === "entregado" && !soloLectura;

  if (!editable) {
    if (!actual.trim()) return null;
    return (
      <section
        className="mt-3 rounded-xl border border-[#DFE5ED] p-3 text-[11px] dark:border-white/5"
        aria-label="Observaciones del FUR (lectura)"
        data-testid="fur-observaciones-lectura"
      >
        <p className="text-sm font-semibold" style={{ color: DETALLE_NAVY }}>
          Observaciones del FUR
        </p>
        <p className="mt-1 whitespace-pre-wrap break-words">{actual}</p>
      </section>
    );
  }

  const sinCambios = borrador === actual;

  const guardar = async () => {
    setGuardando(true);
    setError(null);
    setAviso(null);
    try {
      const res = await tramitesClient.putFurObservaciones(
        instanceId,
        borrador.trim() || null,
        tenantId,
      );
      setAviso(
        res.furRegenerado === false
          ? { tone: "warning", texto: MSG_NO_REGENERO }
          : { tone: "success", texto: "Observación guardada." },
      );
      onGuardado?.();
    } catch (e) {
      // El texto escrito se conserva en `borrador`.
      setError(mensajeError(e));
    } finally {
      setGuardando(false);
    }
  };

  return (
    <section
      className="mt-3 rounded-xl border border-[#DFE5ED] p-3 dark:border-white/5"
      aria-label="Edición de observaciones del FUR"
      data-testid="fur-observaciones"
    >
      <label
        htmlFor={`fur-obs-${instanceId}`}
        className="text-sm font-semibold"
        style={{ color: DETALLE_NAVY }}
      >
        Observaciones del FUR
      </label>
      <textarea
        id={`fur-obs-${instanceId}`}
        value={borrador}
        onChange={(e) => {
          setBorrador(e.target.value);
          setAviso(null);
        }}
        rows={3}
        maxLength={FUR_OBSERVACION_MAX}
        disabled={guardando}
        aria-describedby={`fur-obs-ayuda-${instanceId}`}
        className="mt-1.5 w-full rounded-xl border border-border bg-card px-3 py-2 text-xs outline-none transition focus:border-flit-brand focus-visible:ring-2 focus-visible:ring-flit-brand disabled:opacity-50"
      />
      <div className="mt-1 flex items-start justify-between gap-3 text-[11px] text-muted-foreground">
        <p id={`fur-obs-ayuda-${instanceId}`}>{AYUDA}</p>
        <p aria-live="off" data-testid="fur-observaciones-contador" className="shrink-0">
          {borrador.length.toLocaleString("es-CO")} / {FUR_OBSERVACION_MAX.toLocaleString("es-CO")}
        </p>
      </div>
      <InlineAlert tone="info" compact className="mt-2" vivo={false}>
        {AVISO_REGENERA}
      </InlineAlert>
      {error ? (
        <InlineAlert tone="error" compact className="mt-2">
          {error}
        </InlineAlert>
      ) : null}
      {aviso ? (
        <InlineAlert tone={aviso.tone} compact className="mt-2">
          {aviso.texto}
        </InlineAlert>
      ) : null}
      <div className="mt-3 flex justify-end gap-2">
        <Button
          variant="ghost"
          size="sm"
          disabled={guardando || sinCambios}
          onClick={() => {
            setBorrador(actual);
            setError(null);
            setAviso(null);
          }}
        >
          Cancelar
        </Button>
        <Button size="sm" cargando={guardando} disabled={sinCambios} onClick={() => void guardar()}>
          {error ? "Reintentar" : "Guardar observación"}
        </Button>
      </div>
    </section>
  );
}
