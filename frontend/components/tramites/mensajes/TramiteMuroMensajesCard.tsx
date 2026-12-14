"use client";

import Link from "next/link";
import { useCallback, useEffect, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { formatFechaHora } from "@/lib/format/date";
import {
  procedureMessagesApi,
  ProcedureMessagesApiError,
  type ProcedureMessageItem,
  type ProcedureMessageSurface,
  type ProcedureMessageThreadResult,
} from "@/lib/api/procedure-messages";

export interface TramiteMuroMensajesCardProps {
  /** ID de `tramites.procedure_instances`. */
  procedureInstanceId: string;
  /** Superficie de consumo: `"ot"` usa `/api/v1/admin/ot/...`, `"superadmin"` usa `/api/v1/superadmin/...`. */
  surface: ProcedureMessageSurface;
  /** Organismo explícito cuando SuperAdmin consulta desde el hub OT. */
  transitOfficeId?: string | null;
  /** Solo el SuperAdmin ve el enlace directo a Administración → Configuración de mensajes. */
  isSuperAdmin?: boolean;
  /** Si es `true`, el muro se muestra en modo solo lectura (sin publicar ni editar). */
  readOnly?: boolean;
}

function sideLabel(side: ProcedureMessageItem["authorSide"]): string {
  return side === "SUPER_ADMIN" ? "Super Administrador" : "Organismo de Tránsito";
}

/**
 * Épica #14775 (HU 2.3 & HU 2.4) — Tarjeta compartida del Muro de mensajes por trámite
 * (Organismo de Tránsito ↔ Super Administrador), alineada al prototipo `muro-mensajes-demo.html`
 * y a los tokens visuales FLIT (`#162744`, `#557EFF`, `#8CC63F`, `#DFE5ED`, `#EEF5FF`).
 *
 * Incluye los 4 estados de UI (cargando, error, vacío, lleno), edición inline solo del autor,
 * historial inmutable colapsable «ver original», contador vivo de caracteres y WCAG 2.1 AA.
 */
export function TramiteMuroMensajesCard({
  procedureInstanceId,
  surface,
  transitOfficeId,
  isSuperAdmin = false,
  readOnly = false,
}: TramiteMuroMensajesCardProps) {
  const [thread, setThread] = useState<ProcedureMessageThreadResult | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  // Compositor nuevo mensaje
  const [draft, setDraft] = useState("");
  const [publishing, setPublishing] = useState(false);
  const [composerError, setComposerError] = useState<string | null>(null);

  // Edición inline
  const [editingId, setEditingId] = useState<string | null>(null);
  const [editDraft, setEditDraft] = useState("");
  const [savingEdit, setSavingEdit] = useState(false);
  const [editError, setEditError] = useState<string | null>(null);

  // Desplegables "ver original" por mensaje
  const [expandedOriginals, setExpandedOriginals] = useState<Record<string, boolean>>({});
  const [reloadKey, setReloadKey] = useState(0);

  const loadThread = useCallback(() => {
    setLoading(true);
    setError(null);
    setReloadKey((k) => k + 1);
  }, []);

  useEffect(() => {
    let cancelled = false;
    const run = async () => {
      try {
        const data = await procedureMessagesApi.listMessages(
          surface,
          procedureInstanceId,
          transitOfficeId,
        );
        if (!cancelled) {
          setThread(data);
          setError(null);
          setDraft("");
          setComposerError(null);
          setEditingId(null);
          setEditDraft("");
          setEditError(null);
          setExpandedOriginals({});
        }
      } catch (e) {
        if (!cancelled) {
          setError(
            e instanceof Error
              ? e.message
              : "No se pudo cargar el muro de mensajes del trámite.",
          );
        }
      } finally {
        if (!cancelled) setLoading(false);
      }
    };
    void run();
    return () => {
      cancelled = true;
    };
  }, [surface, procedureInstanceId, transitOfficeId, reloadKey]);

  const maxCharacters = thread?.maxCharacters ?? 1000;
  const trimmedDraft = draft.trim();
  const draftExceeded = trimmedDraft.length > maxCharacters;
  const canSend =
    Boolean(thread?.canPublish) &&
    !readOnly &&
    trimmedDraft.length > 0 &&
    !draftExceeded &&
    !publishing;

  const handlePublish = async () => {
    if (!canSend) return;
    setPublishing(true);
    setComposerError(null);
    try {
      const created = await procedureMessagesApi.publishMessage(
        surface,
        procedureInstanceId,
        trimmedDraft,
        transitOfficeId,
      );
      setThread((prev) =>
        prev
          ? { ...prev, messages: [...prev.messages, created] }
          : prev,
      );
      setDraft("");
    } catch (e) {
      setComposerError(
        e instanceof ProcedureMessagesApiError
          ? e.message
          : "No se pudo publicar el mensaje. Intenta nuevamente.",
      );
    } finally {
      setPublishing(false);
    }
  };

  const startEdit = (msg: ProcedureMessageItem) => {
    setEditingId(msg.id);
    setEditDraft(msg.body);
    setEditError(null);
  };

  const cancelEdit = () => {
    setEditingId(null);
    setEditDraft("");
    setEditError(null);
  };

  const handleSaveEdit = async (msg: ProcedureMessageItem) => {
    const trimmed = editDraft.trim();
    if (!trimmed) {
      setEditError("El mensaje editado no puede estar vacío.");
      return;
    }
    if (trimmed.length > maxCharacters) {
      setEditError(`Supera el límite de ${maxCharacters} caracteres.`);
      return;
    }
    if (trimmed === msg.body) {
      setEditError("Realiza algún cambio antes de guardar.");
      return;
    }

    setSavingEdit(true);
    setEditError(null);
    try {
      const updated = await procedureMessagesApi.editMessage(
        surface,
        procedureInstanceId,
        msg.id,
        trimmed,
        transitOfficeId,
      );
      setThread((prev) =>
        prev
          ? {
              ...prev,
              messages: prev.messages.map((m) => (m.id === updated.id ? updated : m)),
            }
          : prev,
      );
      setEditingId(null);
      setEditDraft("");
    } catch (e) {
      setEditError(
        e instanceof ProcedureMessagesApiError
          ? e.message
          : "No se pudo guardar la edición.",
      );
    } finally {
      setSavingEdit(false);
    }
  };

  const toggleOriginal = (messageId: string) => {
    setExpandedOriginals((prev) => ({
      ...prev,
      [messageId]: !prev[messageId],
    }));
  };

  return (
    <section
      aria-label="Muro de mensajes del trámite"
      data-testid="tramite-muro-mensajes-card"
      className="rounded-2xl border border-[#DFE5ED] bg-white p-4 shadow-xs"
    >
      {/* Cabecera */}
      <div className="flex flex-wrap items-start justify-between gap-2 border-b border-[#DFE5ED] pb-3">
        <div className="min-w-0">
          <div className="flex flex-wrap items-center gap-2">
            <h3 className="m-0 flex items-center gap-1.5 text-sm font-bold text-[#162744]">
              <Icono nombre="correo" className="h-4 w-4 text-[#557EFF]" />
              Muro de mensajes
            </h3>
            {thread?.referenceNumber ? (
              <span className="inline-flex items-center rounded-full border border-[#C7DAFF] bg-[#EEF5FF] px-2.5 py-0.5 text-[11px] font-semibold text-[#162744]">
                Anclado al radicado {thread.referenceNumber}
              </span>
            ) : null}
          </div>
          <p className="mt-1 text-[11px] text-[#5A6678]">
            Canal directo entre el Organismo de Tránsito y el Super Administrador FLIT. No visible
            para el gestor de compañía.
          </p>
        </div>

        <button
          type="button"
          onClick={() => void loadThread()}
          disabled={loading}
          className="inline-flex items-center gap-1 rounded-lg border border-[#DFE5ED] bg-white px-2.5 py-1 text-[11px] font-semibold text-[#162744] transition hover:bg-[#F7FAFF] disabled:opacity-50 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#557EFF]"
        >
          Actualizar
        </button>
      </div>

      {/* Estado 1: Cargando */}
      {loading ? (
        <div
          className="mt-3 space-y-2.5"
          role="status"
          aria-live="polite"
          data-testid="muro-mensajes-loading"
        >
          <div className="h-12 w-3/4 animate-pulse rounded-xl bg-[#F2F5FA]" />
          <div className="ml-auto h-12 w-2/3 animate-pulse rounded-xl bg-[#EEF5FF]" />
          <span className="sr-only">Cargando mensajes del trámite…</span>
        </div>
      ) : null}

      {/* Estado 2: Error */}
      {!loading && error ? (
        <div
          className="mt-3 rounded-xl border border-red-200 bg-red-50/70 p-3.5 text-xs text-red-900"
          role="alert"
          data-testid="muro-mensajes-error"
        >
          <p className="m-0 font-semibold">No se pudo cargar el muro de mensajes</p>
          <p className="mt-1 opacity-90">{error}</p>
          <button
            type="button"
            onClick={() => void loadThread()}
            className="mt-2.5 rounded-lg bg-[#162744] px-3 py-1.5 text-[11px] font-semibold text-white transition hover:bg-[#1f365c] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#557EFF]"
          >
            Reintentar
          </button>
        </div>
      ) : null}

      {/* Contenido cargado */}
      {!loading && !error && thread ? (
        <div className="mt-3 space-y-3">
          {/* Banner de configuración general */}
          <div className="flex flex-wrap items-center justify-between gap-2 rounded-xl border border-[#DFE5ED] bg-[#EEF5FF] px-3 py-2 text-[11px] text-[#162744]">
            <span>
              Límite general: <strong>{thread.maxCharacters} caracteres</strong> ·{" "}
              {thread.counterpartHasRecipients ? (
                <span className="font-semibold text-[#2E5B12]">
                  Aviso por correo activo ({thread.counterpartRecipientsCount} destinatario
                  {thread.counterpartRecipientsCount === 1 ? "" : "s"})
                </span>
              ) : (
                <span className="text-[#5A6678]">
                  La contraparte no tiene correos configurados; el mensaje queda registrado en el
                  muro sin envío de correo.
                </span>
              )}
            </span>
            {isSuperAdmin ? (
              <Link
                href="/admin/plataforma/configuracion-mensajes"
                className="font-semibold text-[#557EFF] underline underline-offset-2 hover:text-[#355de0] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#557EFF]"
              >
                Configuración de mensajes
              </Link>
            ) : null}
          </div>

          {/* Hilo cronológico (Estado 3: Vacío / Estado 4: Lleno) */}
          <div
            role="log"
            aria-live="polite"
            aria-label="Historial de mensajes del trámite"
            className="max-h-96 space-y-3 overflow-y-auto rounded-xl border border-[#DFE5ED] bg-[#F8FAFD] p-3"
          >
            {thread.messages.length === 0 ? (
              <div
                className="py-6 text-center text-xs text-[#5A6678]"
                data-testid="muro-mensajes-empty"
              >
                Aún no hay mensajes en este trámite.{" "}
                {thread.canPublish && !readOnly
                  ? "Publica el primero usando el cuadro inferior."
                  : ""}
              </div>
            ) : (
              thread.messages.map((msg) => {
                const isOwn = msg.isOwnMessage;
                const isEditingThis = editingId === msg.id;
                const originalsOpen = Boolean(expandedOriginals[msg.id]);

                return (
                  <article
                    key={msg.id}
                    data-testid={`muro-mensaje-${msg.id}`}
                    className={`flex flex-col ${isOwn ? "items-end" : "items-start"}`}
                  >
                    <div
                      className={`max-w-[88%] rounded-2xl px-3.5 py-2.5 text-xs shadow-2xs ${
                        isOwn
                          ? "rounded-br-sm bg-[#557EFF] text-white"
                          : "rounded-bl-sm border border-[#DFE5ED] bg-white text-[#162744]"
                      }`}
                    >
                      {/* Metadatos del mensaje */}
                      <div
                        className={`mb-1 flex flex-wrap items-center gap-x-2 gap-y-0.5 text-[10px] ${
                          isOwn ? "text-white/85" : "text-[#5A6678]"
                        }`}
                      >
                        <span
                          className={`rounded-full px-1.5 py-0.2 font-semibold ${
                            isOwn
                              ? "bg-white/20 text-white"
                              : msg.authorSide === "SUPER_ADMIN"
                                ? "bg-[#EEF5FF] text-[#162744]"
                                : "bg-[#EBF7DC] text-[#2E5B12]"
                          }`}
                        >
                          {sideLabel(msg.authorSide)}
                        </span>
                        <span className="font-semibold">{msg.authorDisplayName}</span>
                        <span>·</span>
                        <time dateTime={msg.createdAt}>{formatFechaHora(msg.createdAt)}</time>
                        {msg.isEdited ? (
                          <span
                            className={`font-semibold italic ${
                              isOwn ? "text-white/90" : "text-[#475467]"
                            }`}
                          >
                            (editado)
                          </span>
                        ) : null}
                      </div>

                      {/* Cuerpo o formulario de edición inline */}
                      {isEditingThis ? (
                        <div className="mt-1.5 space-y-2">
                          <label htmlFor={`edit-msg-${msg.id}`} className="sr-only">
                            Editar mensaje
                          </label>
                          <textarea
                            id={`edit-msg-${msg.id}`}
                            rows={3}
                            value={editDraft}
                            onChange={(e) => setEditDraft(e.target.value)}
                            className="w-full rounded-xl border border-[#DFE5ED] bg-white p-2 text-xs text-[#162744] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#162744]"
                          />
                          <div className="flex flex-wrap items-center justify-between gap-2 text-[11px]">
                            <span
                              className={
                                editDraft.trim().length > maxCharacters
                                  ? "font-semibold text-yellow-200"
                                  : isOwn
                                    ? "text-white/85"
                                    : "text-[#5A6678]"
                              }
                            >
                              {editDraft.trim().length} / {maxCharacters}
                            </span>
                            <div className="flex items-center gap-1.5">
                              <button
                                type="button"
                                onClick={cancelEdit}
                                disabled={savingEdit}
                                className="rounded-lg bg-white/20 px-2.5 py-1 text-[11px] font-semibold text-white transition hover:bg-white/30"
                              >
                                Cancelar
                              </button>
                              <button
                                type="button"
                                onClick={() => void handleSaveEdit(msg)}
                                disabled={
                                  savingEdit ||
                                  editDraft.trim().length === 0 ||
                                  editDraft.trim().length > maxCharacters
                                }
                                className="rounded-lg bg-[#162744] px-2.5 py-1 text-[11px] font-semibold text-white transition hover:bg-[#1e355c] disabled:opacity-50"
                              >
                                {savingEdit ? "Guardando…" : "Guardar edición"}
                              </button>
                            </div>
                          </div>
                          {editError ? (
                            <p role="alert" className="m-0 text-[11px] font-semibold text-yellow-200">
                              {editError}
                            </p>
                          ) : null}
                        </div>
                      ) : (
                        <p className="m-0 whitespace-pre-wrap break-words leading-relaxed">
                          {msg.body}
                        </p>
                      )}

                      {/* Acciones: Editar (solo autor) y ver original (si fue editado) */}
                      {!isEditingThis ? (
                        <div className="mt-1.5 flex flex-wrap items-center gap-3 text-[11px]">
                          {isOwn && !readOnly && thread.canPublish ? (
                            <button
                              type="button"
                              onClick={() => startEdit(msg)}
                              className="font-semibold underline underline-offset-2 opacity-90 hover:opacity-100 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-white"
                            >
                              Editar
                            </button>
                          ) : null}

                          {msg.revisions.length > 0 ? (
                            <button
                              type="button"
                              aria-expanded={originalsOpen}
                              onClick={() => toggleOriginal(msg.id)}
                              className={`font-semibold underline underline-offset-2 opacity-90 hover:opacity-100 focus-visible:outline-none focus-visible:ring-2 ${
                                isOwn ? "focus-visible:ring-white" : "text-[#557EFF] focus-visible:ring-[#557EFF]"
                              }`}
                            >
                              {originalsOpen
                                ? "ocultar original"
                                : msg.revisions.length === 1
                                  ? "ver original"
                                  : `ver original (${msg.revisions.length})`}
                            </button>
                          ) : null}
                        </div>
                      ) : null}

                      {/* Historial inmutable de revisiones */}
                      {originalsOpen && msg.revisions.length > 0 ? (
                        <div
                          data-testid={`muro-revisiones-${msg.id}`}
                          className={`mt-2 space-y-1.5 rounded-xl p-2 text-[11px] ${
                            isOwn
                              ? "bg-white/15 text-white/95"
                              : "border border-[#DFE5ED] bg-[#F8FAFD] text-[#2E3A4D]"
                          }`}
                        >
                          <p className="m-0 text-[10px] font-bold uppercase tracking-wide opacity-80">
                            Historial de versiones anteriores
                          </p>
                          {msg.revisions.map((rev) => (
                            <div
                              key={rev.id}
                              className={`rounded-lg p-1.5 ${
                                isOwn ? "bg-black/15" : "bg-white border border-[#DFE5ED]/70"
                              }`}
                            >
                              <div className="text-[10px] opacity-80">
                                Versión #{rev.revisionNumber} ·{" "}
                                {formatFechaHora(rev.previousRecordedAt)}
                              </div>
                              <p className="mt-0.5 whitespace-pre-wrap break-words">
                                {rev.previousBody}
                              </p>
                            </div>
                          ))}
                        </div>
                      ) : null}
                    </div>
                  </article>
                );
              })
            )}
          </div>

          {/* Compositor o aviso cuando no tiene OT asignado */}
          {!thread.canPublish ? (
            <div
              className="rounded-xl border border-amber-200 bg-amber-50/70 px-3.5 py-2.5 text-xs text-amber-950"
              role="status"
              data-testid="muro-mensajes-no-ot"
            >
              {thread.cannotPublishReason ??
                "El muro de mensajes se habilita cuando el trámite tiene un organismo de tránsito asignado."}
            </div>
          ) : !readOnly ? (
            <div className="space-y-2">
              <label htmlFor={`muro-composer-${procedureInstanceId}`} className="sr-only">
                Escribir un mensaje para este trámite
              </label>
              <textarea
                id={`muro-composer-${procedureInstanceId}`}
                rows={3}
                value={draft}
                onChange={(e) => {
                  setDraft(e.target.value);
                  if (composerError) setComposerError(null);
                }}
                onKeyDown={(e) => {
                  if ((e.ctrlKey || e.metaKey) && e.key === "Enter" && canSend) {
                    e.preventDefault();
                    void handlePublish();
                  }
                }}
                placeholder="Escribe un mensaje anclado a este radicado…"
                aria-invalid={draftExceeded}
                className={`w-full rounded-xl border bg-white p-3 text-xs text-[#162744] placeholder:text-[#8A97AA] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#557EFF] ${
                  draftExceeded ? "border-red-400" : "border-[#DFE5ED]"
                }`}
              />

              <div className="flex flex-wrap items-center justify-between gap-2">
                <span
                  data-testid="muro-mensajes-counter"
                  className={`text-[11px] font-semibold ${
                    draftExceeded ? "text-red-700" : "text-[#5A6678]"
                  }`}
                >
                  {trimmedDraft.length} / {maxCharacters} caracteres
                  {draftExceeded ? " (límite excedido)" : ""}
                </span>

                <button
                  type="button"
                  onClick={() => void handlePublish()}
                  disabled={!canSend}
                  className="inline-flex items-center gap-1.5 rounded-xl bg-[#557EFF] px-4 py-1.5 text-xs font-semibold text-white transition hover:bg-[#3f68eb] disabled:cursor-not-allowed disabled:opacity-45 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#162744]"
                >
                  {publishing ? "Publicando…" : "Publicar"}
                </button>
              </div>

              {composerError ? (
                <p role="alert" className="m-0 text-xs font-medium text-red-700">
                  {composerError}
                </p>
              ) : null}
            </div>
          ) : null}
        </div>
      ) : null}
    </section>
  );
}
