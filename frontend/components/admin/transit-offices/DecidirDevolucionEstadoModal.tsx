"use client";

/**
 * HU #15125 — Modal para que el super admin decida la solicitud de devolución de estado
 * de un trámite Aprobado o Asignado.
 *
 * Carga el detalle de la solicitud (observaciones del organismo, quién la pidió),
 * muestra una advertencia contextual según el estado del trámite y permite
 * aprobar o rechazar con observaciones obligatorias.
 *
 * Al aprobar, el backend vuelve a consultar el RUNT:
 *  - Ya confirmado (409) → no se puede aprobar; solo queda rechazar.
 *  - Fallo de la consulta (503) → se puede reintentar.
 */
import { useEffect, useId, useState } from "react";
import { Modal } from "@/components/atom/Modal";
import { InlineAlert } from "@/components/atom/InlineAlert";
import {
  decidirDevolucionEstado,
  fetchDevolucionEstadoDetalle,
  type OtApiScope,
} from "@/lib/api/admin-ot";
import type { DevolucionEstadoDetalle } from "@/lib/api/types-ot";
import type { OtClientProcedure } from "@/lib/api/types-ot";
import { ApiError } from "@/lib/api/types";
import { formatFechaHora } from "@/lib/format/date";

const FIELD_LABEL_CLS = "block text-xs font-semibold text-foreground";
const FIELD_CLS =
  "w-full rounded-xl border px-3 py-2 text-sm text-foreground focus:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-flit-brand dark:bg-transparent";
const FIELD_BORDER = { borderColor: "var(--border)" };
const TEXTAREA_CLS = `${FIELD_CLS} resize-none`;

export interface DecidirDevolucionEstadoModalProps {
  open: boolean;
  onClose: () => void;
  procedure: OtClientProcedure;
  scope?: OtApiScope;
  /** Se llama con 'aprobada' o 'rechazada' tras una decisión exitosa. */
  onSuccess: (decision: "aprobar" | "rechazar", nuevoEstado: string | null) => void;
}

const MENSAJE_DECISION_FALLIDA = "No se pudo registrar la decisión. Inténtalo de nuevo.";

/**
 * Clasifica el error de la decisión. Los errores de negocio (404/409/422) y el fallo de la consulta
 * RUNT (503) muestran el `detail` del servidor; el resto, un texto genérico.
 */
function leerErrorDecision(err: unknown): {
  mensaje: string;
  runtConfirmado: boolean;
  reintentable: boolean;
} {
  const api = err instanceof ApiError ? err : null;
  const body = (api?.body ?? null) as { title?: unknown; detail?: unknown } | null;
  const runtConfirmado = api?.status === 409 && body?.title === "runt_ya_confirmado_en_decision";
  const reintentable = api?.status === 503 && body?.title === "consulta_runt_fallida_en_decision";
  const conDetalle = reintentable || [404, 409, 422].includes(api?.status ?? 0);
  const detail = typeof body?.detail === "string" ? body.detail.trim() : "";
  return {
    mensaje: conDetalle && detail ? detail : MENSAJE_DECISION_FALLIDA,
    runtConfirmado,
    reintentable,
  };
}

export function DecidirDevolucionEstadoModal({
  open,
  onClose,
  procedure,
  scope,
  onSuccess,
}: DecidirDevolucionEstadoModalProps) {
  const [detalle, setDetalle] = useState<DevolucionEstadoDetalle | null>(null);
  const [loadingDetalle, setLoadingDetalle] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);

  const [observaciones, setObservaciones] = useState("");
  const [busy, setBusy] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [errorReintentable, setErrorReintentable] = useState(false);
  /** true = el RUNT ya confirmó el trámite: aprobar no tiene reintento. */
  const [runtConfirmado, setRuntConfirmado] = useState(false);
  const [reloadKey, setReloadKey] = useState(0);

  const textareaId = useId();
  const advertenciaId = useId();
  const solicitanteId = useId();

  const esAprobado = procedure.status === "aprobado";

  // Carga el detalle de la solicitud cada vez que el modal se abre.
  useEffect(() => {
    if (!open) return;
    let cancelled = false;
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setLoadingDetalle(true);
    setLoadError(null);
    setDetalle(null);
    setObservaciones("");
    setSubmitError(null);
    setErrorReintentable(false);
    setRuntConfirmado(false);

    fetchDevolucionEstadoDetalle(procedure.id, scope, procedure.clientTenantId)
      .then((d) => {
        if (!cancelled) setDetalle(d);
      })
      .catch(() => {
        if (!cancelled)
          setLoadError(
            "No se pudo cargar el detalle de la solicitud. Cierra y vuelve a intentarlo.",
          );
      })
      .finally(() => {
        if (!cancelled) setLoadingDetalle(false);
      });

    return () => {
      cancelled = true;
    };
  }, [open, procedure.id, procedure.clientTenantId, scope, reloadKey]);

  const decidir = async (decision: "aprobar" | "rechazar") => {
    if (!observaciones.trim()) {
      setSubmitError("Las observaciones son obligatorias. Sin ellas no se registra la decisión.");
      return;
    }
    setBusy(true);
    setSubmitError(null);
    setErrorReintentable(false);
    try {
      const res = await decidirDevolucionEstado(
        procedure.id,
        decision,
        observaciones.trim(),
        scope,
        procedure.clientTenantId,
      );
      onSuccess(decision, res.nuevoEstado ?? null);
      onClose();
    } catch (err) {
      const { mensaje, runtConfirmado: confirmado, reintentable } = leerErrorDecision(err);
      setSubmitError(mensaje);
      setErrorReintentable(reintentable);
      if (confirmado) setRuntConfirmado(true);
    } finally {
      setBusy(false);
    }
  };

  return (
    <Modal
      open={open}
      onClose={onClose}
      title="Decidir devolución de estado"
      titleClassName="text-base font-bold text-flit-brand"
      icono="mazo"
      description={`Trámite ${procedure.referenceNumber} · Estado actual: ${procedure.status}`}
      size="sm"
      busy={busy || loadingDetalle}
    >
      <div className="space-y-3" onClick={(e) => e.stopPropagation()}>
        {/* Estado de carga del detalle */}
        {loadingDetalle ? (
          <p className="animate-pulse text-sm text-muted-foreground">
            Cargando el trámite…
          </p>
        ) : null}

        {!loadingDetalle && loadError ? (
          <div className="space-y-2">
            <InlineAlert tone="error">{loadError}</InlineAlert>
            <button
              type="button"
              onClick={() => setReloadKey((k) => k + 1)}
              className="text-xs font-medium text-flit-brand underline-offset-2 hover:underline"
            >
              Reintentar el trámite
            </button>
          </div>
        ) : null}

        {!loadingDetalle && !loadError && detalle ? (
          <>
            {/* Solicitud del organismo */}
            <section
              id={solicitanteId}
              className="rounded-xl border p-3 text-xs"
              style={FIELD_BORDER}
              aria-label="Solicitud del organismo"
            >
              <p className="mb-1 font-semibold text-foreground">Solicitud del organismo</p>
              {detalle.solicitadoPorNombre ? (
                <p className="text-muted-foreground">
                  Solicitado por <strong>{detalle.solicitadoPorNombre}</strong>
                  {detalle.solicitadoEn
                    ? ` el ${formatFechaHora(new Date(detalle.solicitadoEn))}`
                    : ""}
                </p>
              ) : null}
              <p className="mt-2 font-semibold text-foreground">Observaciones del organismo</p>
              {detalle.observaciones?.trim() ? (
                <p className="mt-1 whitespace-pre-wrap break-words text-foreground">
                  {detalle.observaciones}
                </p>
              ) : (
                <p className="mt-1 italic text-muted-foreground">Sin observaciones registradas.</p>
              )}
            </section>

            {/* Advertencia contextual según el estado del trámite */}
            <div
              id={advertenciaId}
              role="note"
              className="rounded-xl border px-3 py-2.5 text-xs leading-relaxed"
              style={{
                borderColor: "var(--badge-warning-border)",
                background: "var(--badge-warning-bg)",
                color: "var(--badge-warning-fg)",
              }}
            >
              {esAprobado ? (
                <>
                  Esta devolución no libera la placa. El trámite volverá a Entregado y el
                  Formulario Único de esta aprobación dejará de ser el documento vigente.
                </>
              ) : (
                <>
                  Al aprobar esta solicitud, el trámite volverá a Preasignación y la placa
                  quedará disponible.
                </>
              )}
            </div>

            {/* Observaciones del super admin (obligatorias) */}
            <label className={FIELD_LABEL_CLS} htmlFor={textareaId}>
              Observaciones
            </label>
            <textarea
              id={textareaId}
              value={observaciones}
              onChange={(e) => setObservaciones(e.target.value)}
              disabled={busy}
              rows={4}
              placeholder="Describe el motivo de tu decisión…"
              aria-required="true"
              aria-describedby={`${advertenciaId} ${solicitanteId}`}
              className={TEXTAREA_CLS}
              style={FIELD_BORDER}
            />

            {submitError ? (
              <InlineAlert tone={errorReintentable ? "warning" : "error"}>{submitError}</InlineAlert>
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
              <button
                type="button"
                onClick={() => void decidir("rechazar")}
                disabled={busy}
                className="flex-1 rounded-xl py-2.5 text-sm font-semibold text-white transition disabled:cursor-not-allowed disabled:opacity-60"
                style={{ background: "var(--destructive)" }}
              >
                {busy ? "Registrando…" : "Rechazar devolución"}
              </button>
              {!runtConfirmado ? (
                <button
                  type="button"
                  onClick={() => void decidir("aprobar")}
                  disabled={busy}
                  className="flex-1 rounded-xl py-2.5 text-sm font-semibold text-white transition disabled:cursor-not-allowed disabled:opacity-60"
                  style={{ background: "var(--color-flit-brand)" }}
                >
                  {busy ? "Registrando…" : "Aprobar devolución"}
                </button>
              ) : null}
            </div>
          </>
        ) : null}

        {/* Estado vacío: sin solicitud pendiente */}
        {!loadingDetalle && !loadError && !detalle ? (
          <p className="text-sm text-muted-foreground">
            No hay una solicitud pendiente en este trámite.
          </p>
        ) : null}
      </div>
    </Modal>
  );
}
