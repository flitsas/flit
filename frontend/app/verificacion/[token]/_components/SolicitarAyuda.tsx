"use client";

import { useCallback, useEffect, useId, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { useBloqueoScroll } from "@flit/ui/useBloqueoScroll";
import { CONTACT_EMAIL } from "@/lib/captura-manual/consent";
import {
  ManualCaptureError,
  type HelpPaso,
  type HelpResult,
  type ManualCaptureClient,
} from "@/lib/captura-manual/types";

/** Máximo de caracteres de la novedad (contrato `POST .../help`). */
export const HELP_MAX = 1000;

const PASO_LABEL: Record<HelpPaso, string> = {
  datos: "Datos",
  rostro: "Rostro",
  anverso: "Anverso",
  reverso: "Reverso",
  firma: "Firma",
  enviando: "Enviando",
  terminal: "Enlace no disponible",
};

type Estado =
  | { kind: "idle" }
  | { kind: "sending" }
  | { kind: "ok"; result: HelpResult }
  | { kind: "limite" }
  | { kind: "invalida"; message: string }
  | { kind: "error" };

const FOCUSABLE = "button:not([disabled]), textarea:not([disabled]), a[href], [tabindex]:not([tabindex='-1'])";

/** Correo de soporte como texto seleccionable (salida cuando el envío falla o el enlace no existe). */
export function CorreoSoporte() {
  return <strong className="select-all break-all font-semibold text-flit-primary">{CONTACT_EMAIL}</strong>;
}

/**
 * «Solicitar ayuda» de la página pública: botón secundario + modal normal (centrado, no lateral) con foco atrapado y
 * Escape. Envía solo la novedad y el paso actual: no se manda ningún dato personal.
 */
export function SolicitarAyuda({
  token,
  client,
  paso,
  className = "",
}: {
  token: string;
  client: ManualCaptureClient;
  paso: HelpPaso | null;
  className?: string;
}) {
  const [open, setOpen] = useState(false);
  const [novedad, setNovedad] = useState("");
  const [estado, setEstado] = useState<Estado>({ kind: "idle" });
  const triggerRef = useRef<HTMLButtonElement>(null);
  const panelRef = useRef<HTMLDivElement>(null);
  const areaRef = useRef<HTMLTextAreaElement>(null);
  const cerrarRef = useRef<HTMLButtonElement>(null);
  const portalRef = useRef<HTMLDivElement>(null);
  const titleId = useId();
  const areaId = useId();
  const hintId = useId();
  const ayudaId = useId();
  const errId = useId();

  // El modal se monta dentro del contenedor `.kyv` (hereda tokens y fuente); sin él (pruebas), en body.
  const [root, setRoot] = useState<HTMLElement | null>(null);

  const close = useCallback(() => {
    setOpen(false);
    triggerRef.current?.focus();
  }, []);

  function openDialog() {
    // Tras un éxito, una nueva solicitud empieza limpia; si no, se conserva lo escrito.
    if (estado.kind === "ok") setNovedad("");
    setEstado({ kind: "idle" });
    setRoot(triggerRef.current?.closest<HTMLElement>(".kyv") ?? document.body);
    setOpen(true);
  }

  useEffect(() => {
    if (open) areaRef.current?.focus();
  }, [open]);

  // Mientras el modal está abierto: sin scroll de fondo y el resto de la página inerte (ni foco ni lectores).
  useBloqueoScroll(open);
  useEffect(() => {
    if (!open || !root) return;
    const afectados: HTMLElement[] = [];
    for (const el of Array.from(root?.children ?? [])) {
      if (el instanceof HTMLElement && el !== portalRef.current && !el.hasAttribute("inert")) {
        el.setAttribute("inert", "");
        afectados.push(el);
      }
    }
    return () => afectados.forEach((el) => el.removeAttribute("inert"));
  }, [open, root]);

  // Escape y Tab a nivel de documento: funcionan aunque el foco haya caído en body (p. ej. al desmontarse el textarea).
  useEffect(() => {
    if (!open) return;
    function onKeyDown(e: globalThis.KeyboardEvent) {
      if (e.key === "Escape") {
        e.stopPropagation();
        close();
        return;
      }
      if (e.key !== "Tab") return;
      const panel = panelRef.current;
      if (!panel) return;
      const items = Array.from(panel.querySelectorAll<HTMLElement>(FOCUSABLE));
      const active = document.activeElement;
      const dentro = panel.contains(active) && active !== panel;
      if (items.length === 0) {
        e.preventDefault();
        panel.focus();
        return;
      }
      const first = items[0];
      const last = items[items.length - 1];
      if (e.shiftKey && (active === first || !dentro)) {
        e.preventDefault();
        last.focus();
      } else if (!e.shiftKey && (active === last || !dentro)) {
        e.preventDefault();
        first.focus();
      }
    }
    document.addEventListener("keydown", onKeyDown);
    return () => document.removeEventListener("keydown", onKeyDown);
  }, [open, close]);

  // Al pasar a éxito el textarea se desmonta: el foco va al botón «Cerrar».
  useEffect(() => {
    if (open && estado.kind === "ok") cerrarRef.current?.focus();
  }, [open, estado.kind]);

  async function enviar() {
    const texto = novedad.trim();
    if (!texto || estado.kind === "sending") return;
    setEstado({ kind: "sending" });
    try {
      const result = await client.postHelp(token, { novedad: texto, paso });
      setEstado({ kind: "ok", result });
    } catch (e) {
      if (e instanceof ManualCaptureError && e.status === 429) setEstado({ kind: "limite" });
      else if (e instanceof ManualCaptureError && e.status === 400)
        setEstado({ kind: "invalida", message: "Cuéntanos tu problema en pocas palabras (máximo 1000 caracteres)." });
      else setEstado({ kind: "error" });
    }
  }

  const sending = estado.kind === "sending";
  const hayError = estado.kind === "limite" || estado.kind === "invalida" || estado.kind === "error";

  return (
    <>
      <button
        ref={triggerRef}
        type="button"
        onClick={openDialog}
        aria-haspopup="dialog"
        className={`kyv-ghost inline-flex items-center justify-center px-6 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-flit-brand ${className}`}
      >
        Solicitar ayuda
      </button>
      {open && root
        ? createPortal(
        <div ref={portalRef} className="kyv fixed inset-0 z-50 flex items-center justify-center bg-[rgba(22,39,68,0.5)] p-4">
          <div
            ref={panelRef}
            role="dialog"
            aria-modal="true"
            aria-labelledby={titleId}
            tabIndex={-1}
            className="kyv-card flex max-h-[90dvh] outline-none w-full max-w-[440px] flex-col gap-4 overflow-y-auto p-5"
          >
            <h2 id={titleId} className="text-lg font-bold text-flit-primary">
              Solicitar ayuda
            </h2>

            {/* Región viva montada desde el inicio: el lector anuncia el texto al inyectarse. */}
            <div role="status" aria-live="polite" data-testid="ayuda-ok" className="flex flex-col gap-2">
              {estado.kind === "ok" ? (
                <>
                  <p className="text-base font-semibold text-[color:var(--ok)]">
                    {estado.result.reenvio
                      ? "Agregamos tu mensaje a tu solicitud anterior."
                      : "Recibimos tu solicitud. Soporte te contactará."}
                  </p>
                  {estado.result.ticketId ? (
                    <p className="text-base text-flit-primary">Caso #{estado.result.ticketId}</p>
                  ) : null}
                </>
              ) : null}
            </div>

            {estado.kind !== "ok" ? (
              <>
                <div className="flex flex-col gap-2">
                  <label htmlFor={areaId} className="text-base font-semibold text-flit-primary">
                    ¿Qué problema tienes?
                  </label>
                  <p id={ayudaId} className="text-xs text-muted-foreground">
                    No escribas tu número de documento ni datos bancarios.
                  </p>
                  <textarea
                    id={areaId}
                    ref={areaRef}
                    value={novedad}
                    onChange={(e) => setNovedad(e.target.value.slice(0, HELP_MAX))}
                    maxLength={HELP_MAX}
                    rows={5}
                    disabled={sending}
                    aria-describedby={[ayudaId, hintId, hayError ? errId : null].filter(Boolean).join(" ")}
                    aria-invalid={estado.kind === "invalida" ? true : undefined}
                    className="kyv-field w-full resize-y p-3"
                  />
                  <p id={hintId} className="flex justify-between gap-2 text-xs text-muted-foreground">
                    <span>
                      {paso
                        ? `Se enviará con: paso ${PASO_LABEL[paso]} de esta verificación.`
                        : "Se enviará con: el enlace de esta verificación."}
                    </span>
                    <span data-testid="ayuda-contador">
                      {novedad.length}/{HELP_MAX}
                    </span>
                  </p>
                  <p className="text-xs text-muted-foreground">Usaremos lo que escribas solo para atender tu solicitud.</p>
                </div>

                {estado.kind === "limite" ? (
                  <p id={errId} role="alert" className="rounded-xl bg-[var(--badge-danger-bg)] p-3 text-sm text-[var(--badge-danger-fg)]">
                    Ya enviaste varias solicitudes. Espera un momento antes de intentar de nuevo.
                  </p>
                ) : null}
                {estado.kind === "invalida" ? (
                  <p id={errId} role="alert" className="rounded-xl bg-[var(--badge-danger-bg)] p-3 text-sm text-[var(--badge-danger-fg)]">
                    {estado.message}
                  </p>
                ) : null}
                {estado.kind === "error" ? (
                  <div id={errId} role="alert" className="rounded-xl bg-[var(--badge-danger-bg)] p-3 text-sm text-[var(--badge-danger-fg)]">
                    <p>No pudimos enviar tu solicitud. Inténtalo de nuevo o escríbenos a:</p>
                    <p className="mt-1">
                      <CorreoSoporte />
                    </p>
                  </div>
                ) : null}
              </>
            ) : null}

            <div className="flex flex-col gap-2 sm:flex-row-reverse">
              {estado.kind === "ok" ? (
                <button
                  ref={cerrarRef}
                  type="button"
                  onClick={close}
                  className="kyv-btn flex-1 px-6 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-flit-brand"
                >
                  Cerrar
                </button>
              ) : (
                <>
                  <button
                    type="button"
                    onClick={() => void enviar()}
                    disabled={novedad.trim().length === 0 || sending}
                    className="kyv-btn flex-1 px-6 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-flit-brand disabled:cursor-not-allowed"
                  >
                    {sending ? "Enviando…" : estado.kind === "error" ? "Reintentar" : "Enviar"}
                  </button>
                  <button
                    type="button"
                    onClick={close}
                    className="kyv-ghost flex-1 px-6 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-flit-brand"
                  >
                    Cancelar
                  </button>
                </>
              )}
            </div>
          </div>
        </div>,
        root,
      )
        : null}
    </>
  );
}
