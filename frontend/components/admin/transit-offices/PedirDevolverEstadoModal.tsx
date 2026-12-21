"use client";

/**
 * HU #15124 — Modal para que el organismo de tránsito (ot_admin) solicite
 * devolver el estado de un trámite Aprobado o Asignado.
 *
 * El backend comprueba el RUNT en el momento del envío:
 *  - Trámite ya confirmado → no se puede cambiar (bloqueante, no reintentar).
 *  - Fallo técnico RUNT → se puede reintentar.
 *  - Otro rechazo del servidor → se muestra su motivo.
 */
import { useEffect, useId, useState } from "react";
import { Modal } from "@/components/atom/Modal";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { pedirDevolucionEstado } from "@/lib/api/admin-ot";
import type { OtApiScope } from "@/lib/api/admin-ot";
import type { OtClientProcedure } from "@/lib/api/types-ot";
import { ApiError } from "@/lib/api/types";

const FIELD_LABEL_CLS = "block text-xs font-semibold text-foreground";
const FIELD_CLS =
  "w-full rounded-xl border px-3 py-2 text-sm text-foreground focus:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-flit-brand dark:bg-transparent";
const FIELD_BORDER = { borderColor: "var(--border)" };
const TEXTAREA_CLS = `${FIELD_CLS} resize-none`;

export interface PedirDevolverEstadoModalProps {
  open: boolean;
  onClose: () => void;
  procedure: OtClientProcedure;
  scope?: OtApiScope;
  /**
   * Se llama tras una solicitud exitosa con el nombre del gestor asignado.
   * El caller debe refrescar la fila para que `devolucionEstadoStatus` sea 'pendiente'.
   */
  onSuccess: (gestorNombre: string | null) => void;
}

/**
 * Error de RUNT ya registrado (409 RUNT_ALREADY_REGISTERED): el estado no se puede cambiar.
 * El backend puede usar varios códigos de error; solo este bloquea definitivamente.
 */
function esRuntYaRegistrado(err: unknown): boolean {
  if (!(err instanceof ApiError) || err.status !== 409) return false;
  const body = (err.body ?? null) as { title?: unknown } | null;
  const title = typeof body?.title === "string" ? body.title : "";
  // El API responde 409 con title runt_ya_confirmado_en_envio. Un 409 de solicitud
  // ya existente no debe caer aquí.
  return title === "runt_ya_confirmado_en_envio" || err.message.includes("ya está confirmado en el RUNT");
}

const MENSAJE_RUNT_FALLIDO = "No pudimos consultar el RUNT. Inténtalo de nuevo.";
const MENSAJE_ENVIO_FALLIDO = "No pudimos enviar la solicitud. Inténtalo de nuevo.";

/**
 * Mensaje de un error reintentable. El del RUNT es solo para cuando la consulta RUNT falló
 * (503 `consulta_runt_fallida_en_envio`); un error de negocio (409/422) muestra el `detail` del
 * servidor y el resto, un texto genérico.
 */
function mensajeDeError(err: unknown): string {
  if (!(err instanceof ApiError)) return MENSAJE_ENVIO_FALLIDO;
  const body = (err.body ?? null) as { title?: unknown; detail?: unknown } | null;
  if (err.status === 503 && body?.title === "consulta_runt_fallida_en_envio") {
    return MENSAJE_RUNT_FALLIDO;
  }
  const detail = typeof body?.detail === "string" ? body.detail.trim() : "";
  return (err.status === 409 || err.status === 422) && detail ? detail : MENSAJE_ENVIO_FALLIDO;
}

export function PedirDevolverEstadoModal({
  open,
  onClose,
  procedure,
  scope,
  onSuccess,
}: PedirDevolverEstadoModalProps) {
  const [observaciones, setObservaciones] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  /** true = el RUNT ya confirmó; el botón ya no sirve de nada. */
  const [runtBloqueante, setRuntBloqueante] = useState(false);

  const textareaId = useId();
  const avisoPrevioId = useId();

  // Reinicia el formulario cada vez que el modal se abre.
  useEffect(() => {
    if (!open) return;
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setObservaciones("");
    setError(null);
    setRuntBloqueante(false);
  }, [open]);

  const enviar = async () => {
    if (!observaciones.trim()) {
      setError("Las observaciones son obligatorias. Sin ellas no se envía la solicitud.");
      return;
    }
    setBusy(true);
    setError(null);
    try {
      const res = await pedirDevolucionEstado(
        procedure.id,
        observaciones.trim(),
        scope,
      );
      onSuccess(res.gestorNombre ?? null);
      onClose();
    } catch (err) {
      if (esRuntYaRegistrado(err)) {
        setRuntBloqueante(true);
        setError("Este trámite ya está confirmado en el RUNT. El estado no se puede cambiar.");
      } else {
        setError(mensajeDeError(err));
      }
    } finally {
      setBusy(false);
    }
  };

  return (
    <Modal
      open={open}
      onClose={onClose}
      title="Pedir devolver estado"
      titleClassName="text-base font-bold text-flit-brand"
      icono="devolucion"
      description={`Trámite ${procedure.referenceNumber} · Estado actual: ${procedure.status}`}
      size="sm"
      busy={busy}
    >
      <div className="space-y-3" onClick={(e) => e.stopPropagation()}>
        {/* Aviso previo — siempre visible (no depende del RUNT) */}
        <div
          id={avisoPrevioId}
          role="note"
          className="rounded-xl border px-3 py-2.5 text-xs leading-relaxed"
          style={{
            borderColor: "var(--badge-warning-border)",
            background: "var(--badge-warning-bg)",
            color: "var(--badge-warning-fg)",
          }}
        >
          Solo puedes pedirlo si el trámite todavía no está registrado en el RUNT. Lo
          comprobamos al enviar.
        </div>

        <label className={FIELD_LABEL_CLS} htmlFor={textareaId}>
          Observaciones
        </label>
        <textarea
          id={textareaId}
          value={observaciones}
          onChange={(e) => setObservaciones(e.target.value)}
          disabled={busy || runtBloqueante}
          rows={4}
          placeholder="Describe el motivo por el que necesitas devolver el estado del trámite…"
          aria-required="true"
          aria-describedby={avisoPrevioId}
          className={TEXTAREA_CLS}
          style={FIELD_BORDER}
        />

        {error ? (
          <InlineAlert tone={runtBloqueante ? "error" : "warning"}>{error}</InlineAlert>
        ) : null}

        <div className="flex gap-3 pt-1">
          <button
            type="button"
            onClick={onClose}
            disabled={busy}
            className="flex-1 rounded-xl border py-2.5 text-sm font-medium text-foreground transition hover:bg-secondary disabled:cursor-not-allowed disabled:opacity-60"
            style={FIELD_BORDER}
          >
            Cancelar
          </button>
          {!runtBloqueante ? (
            <button
              type="button"
              onClick={() => void enviar()}
              disabled={busy}
              className="flex-1 rounded-xl py-2.5 text-sm font-semibold text-white transition disabled:cursor-not-allowed disabled:opacity-60"
              style={{ background: "var(--color-flit-brand)" }}
            >
              {busy ? "Enviando…" : "Enviar solicitud"}
            </button>
          ) : null}
        </div>
      </div>
    </Modal>
  );
}
