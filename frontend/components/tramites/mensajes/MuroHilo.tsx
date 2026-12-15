"use client";

import Link from "next/link";
import { useEffect, useRef, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { formatFechaHora } from "@/lib/format/date";
import {
  ProcedureMessagesApiError,
  type ProcedureMessageItem,
  type ProcedureMessageThreadResult,
} from "@/lib/api/procedure-messages";

/**
 * Ola muro-gestor (HU 15076 · 15077 · 15081 · 15082) — un hilo del muro = un panel.
 *
 * Pinta los siete estados de spec-ui §3 (vacío, cargando, error, lleno, no disponible, solo lectura y
 * publicado sin destinatario) con los literales cerrados de spec-ui §2 y los tokens del kit (sin HEX,
 * claro/oscuro desde `--di-*` / `--badge-*`). El cuerpo y el nombre se pintan como texto (SP-23).
 * El estado del compositor y de la edición vive aquí y se conserva al cambiar de pestaña, porque el
 * panel sigue montado (oculto) dentro de `Pestanas`.
 */

/** Decide las pestañas y los literales; no la superficie de montaje (spec-ui §0). */
export type MuroViewer = "gestor" | "gestor-cabeza" | "ot" | "superadmin";

/** Contraparte de quien mira: el rótulo de la pestaña la nombra siempre a ella (spec-ui §1). */
export type MuroContraparte = "organismo" | "plataforma" | "empresa" | "empresa-organismo";

export const ROTULO_PESTANA: Record<MuroContraparte, string> = {
  organismo: "Organismo",
  plataforma: "Plataforma",
  empresa: "Empresa",
  "empresa-organismo": "Empresa y organismo",
};

export interface MuroHiloEstado {
  status: "loading" | "error" | "ready";
  data: ProcedureMessageThreadResult | null;
}

const COMPOSITOR_PARA: Record<Exclude<MuroContraparte, "empresa-organismo">, string> = {
  organismo: "el organismo de tránsito",
  plataforma: "la plataforma",
  empresa: "la empresa gestora",
};

const VACIO_CON_COMPOSITOR: Record<Exclude<MuroContraparte, "empresa-organismo">, string> = {
  organismo: "Aún no hay mensajes con el organismo de tránsito. Escribe el primero en el cuadro de abajo.",
  plataforma: "Aún no hay mensajes con la plataforma. Escribe el primero en el cuadro de abajo.",
  empresa: "Aún no hay mensajes con la empresa gestora. Escribe el primero en el cuadro de abajo.",
};

const SIN_DESTINATARIO: Record<Exclude<MuroContraparte, "empresa-organismo">, string> = {
  organismo:
    "Mensaje publicado. El organismo de tránsito no tiene correos de aviso configurados; verá el mensaje al abrir el trámite.",
  empresa:
    "Mensaje publicado. La empresa gestora no tiene un correo de aviso configurado; verá el mensaje al abrir el trámite.",
  plataforma:
    "Mensaje publicado. La plataforma no tiene correos de aviso configurados; verá el mensaje al abrir el trámite.",
};

const LIT = {
  cargando: "Cargando mensajes…",
  errorTitulo: "No se pudieron cargar los mensajes",
  errorCuerpo: "Revisa tu conexión e inténtalo de nuevo.",
  reintentar: "Reintentar",
  errorPublicar: "No se pudo publicar el mensaje. Tu texto sigue en el cuadro; inténtalo de nuevo.",
  rateLimit: "Estás enviando mensajes muy rápido; espera un momento.",
  errorEditar: "No se pudo guardar la edición. Inténtalo de nuevo.",
  limiteEdiciones: "Este mensaje alcanzó el límite de ediciones; publica uno nuevo.",
  avisoDatos: "No incluyas datos personales que no sean necesarios para el trámite.",
  editarVacio: "El mensaje editado no puede estar vacío.",
  editarSinCambios: "Realiza algún cambio antes de guardar.",
  publicado: "Mensaje publicado.",
  editado: "Edición guardada.",
  placeholder: "Escribe tu mensaje…",
  atajo: "Ctrl + Enter publica.",
  vacioLectura: "Aún no hay mensajes en este canal.",
  vacioEmpresaOrganismo: "Aún no hay mensajes entre la empresa gestora y el organismo de tránsito.",
  noDisponibleSinOrganismo:
    "Los mensajes se habilitan cuando el trámite tenga un organismo de tránsito asignado.",
  noDisponibleSinRecibir: "Los mensajes se habilitan cuando el organismo de tránsito reciba el trámite.",
  noDisponibleFallback: "Este canal aún no está disponible para este trámite.",
  soloLecturaSa: "Solo lectura: la plataforma supervisa este canal, pero no publica ni recibe avisos en él.",
  soloLecturaOt: "Solo lectura: no tienes permiso para publicar en este trámite.",
  soloLecturaDetalle: "Solo lectura: abre el trámite para publicar mensajes.",
  plataforma: "Plataforma",
} as const;

const nombreOrganismo = (d: ProcedureMessageThreadResult) =>
  d.transitOfficeName?.trim() || "el organismo de tránsito";
const nombreEmpresa = (d: ProcedureMessageThreadResult) => d.companyName?.trim() || "la empresa gestora";

/** Ayuda bajo la barra (spec-ui §2.3). D-7: no se avisa que la plataforma consulta. */
export function ayudaDelHilo(
  viewer: MuroViewer,
  contraparte: MuroContraparte,
  d: ProcedureMessageThreadResult,
): string {
  if (viewer === "gestor-cabeza") return `Consulta de los mensajes del trámite de ${nombreEmpresa(d)}.`;
  if (viewer === "gestor") {
    return contraparte === "organismo"
      ? `Canal escrito con ${nombreOrganismo(d)}, el organismo de tránsito que recibió el trámite.`
      : "Canal escrito con el equipo de la plataforma. El organismo de tránsito no lo ve.";
  }
  if (viewer === "ot") {
    return contraparte === "plataforma"
      ? "Canal privado con la plataforma. La empresa gestora no lo ve."
      : `Canal escrito con ${nombreEmpresa(d)}, la empresa gestora del trámite.`;
  }
  if (contraparte === "organismo") {
    return `Canal privado con ${nombreOrganismo(d)}. La empresa gestora no lo ve.`;
  }
  if (contraparte === "empresa") {
    return `Canal escrito con ${nombreEmpresa(d)}. El organismo de tránsito no lo ve.`;
  }
  return `Conversación entre ${nombreEmpresa(d)} y ${nombreOrganismo(d)}.`;
}

/**
 * Motivo de «no disponible» por código (spec-ui §2.7), nunca texto libre del servidor. El contrato
 * usa un solo código (`organismo_no_asignado`) para los dos motivos: sin organismo en el trámite ⇒
 * `transitOfficeName` nulo; con organismo pero sin recibir ⇒ nombre presente.
 */
function motivoNoDisponible(d: ProcedureMessageThreadResult): string {
  if (d.cannotPublishCode === "organismo_no_asignado") {
    return d.transitOfficeName?.trim() ? LIT.noDisponibleSinRecibir : LIT.noDisponibleSinOrganismo;
  }
  return LIT.noDisponibleFallback;
}

/**
 * Aviso de solo lectura (spec-ui §2.8). El gestor y el SuperAdmin con `readOnly` de la superficie (detalle
 * abierto en solo lectura, p. ej. Historial por placa) llevan su propio literal (decisión de producto
 * 2026-12-14). «Empresa y organismo» del SA sigue con el de supervisión: es de solo lectura por servidor.
 */
function avisoSoloLectura(
  viewer: MuroViewer,
  contraparte: MuroContraparte,
  d: ProcedureMessageThreadResult,
  modo: ModoPanel,
) {
  if ((viewer === "gestor" || viewer === "superadmin") && modo === "lectura-ot") return LIT.soloLecturaDetalle;
  if (viewer === "gestor-cabeza") {
    return `Solo lectura: tu empresa consulta este trámite de ${nombreEmpresa(d)} y no puede publicar mensajes.`;
  }
  if (viewer === "superadmin" && contraparte === "empresa-organismo") return LIT.soloLecturaSa;
  return LIT.soloLecturaOt;
}

/** «{Nombre} · {Entidad}» (spec-ui §2.4, D-6): entidad en texto, sin pastilla de color por lado. */
function firmaAutor(m: ProcedureMessageItem, d: ProcedureMessageThreadResult): string {
  const entidad =
    m.authorSide === "SUPER_ADMIN"
      ? LIT.plataforma
      : m.authorEntityName?.trim() ||
        (m.authorSide === "OT" ? d.transitOfficeName?.trim() : d.companyName?.trim()) ||
        "";
  const nombre = m.authorDisplayName?.trim() || (entidad ? `Usuario de ${entidad}` : "");
  return entidad ? `${nombre} · ${entidad}` : nombre;
}

/** Modo del pie del panel, en orden de precedencia. */
type ModoPanel = "lectura" | "no-disponible" | "lectura-ot" | "compositor";

function modoDelPanel(
  viewer: MuroViewer,
  contraparte: MuroContraparte,
  d: ProcedureMessageThreadResult,
  readOnlyProp: boolean,
): ModoPanel {
  const soloLecturaServidor =
    d.readOnly ||
    d.cannotPublishCode === "hilo_solo_lectura" ||
    viewer === "gestor-cabeza" ||
    (viewer === "superadmin" && contraparte === "empresa-organismo");
  if (soloLecturaServidor) return "lectura";
  if (!d.canPublish) return "no-disponible";
  if (readOnlyProp) return "lectura-ot";
  return "compositor";
}

const FOCO =
  "focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--di-action)]";
const FOCO_SOBRE_ACCION =
  "focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--di-on-action-tinta)]";

export interface MuroHiloProps {
  viewer: MuroViewer;
  contraparte: MuroContraparte;
  estado: MuroHiloEstado;
  /** Solo lectura de la superficie (OT sin permiso). El del servidor llega en `estado.data`. */
  readOnly: boolean;
  /** Enlace a Configuración de mensajes y conteo de destinatarios (G7/G8). */
  esSuperAdmin: boolean;
  /** Prefijo estable para los ids de los controles. */
  idBase: string;
  /** A-14 (D-5): gestor antes de que el organismo reciba el trámite: solo el aviso del motivo. */
  compacta?: boolean;
  /** Tras «Reintentar»: enfocar el panel al terminar de cargar (A-17). */
  enfocarAlCargar: boolean;
  onEnfocado: () => void;
  onReintentar: () => void;
  onPublicar: (body: string) => Promise<ProcedureMessageItem>;
  onEditar: (messageId: string, body: string) => Promise<ProcedureMessageItem>;
  onAnunciar: (texto: string) => void;
}

export function MuroHilo({
  viewer,
  contraparte,
  estado,
  readOnly,
  esSuperAdmin,
  idBase,
  compacta = false,
  enfocarAlCargar,
  onEnfocado,
  onReintentar,
  onPublicar,
  onEditar,
  onAnunciar,
}: MuroHiloProps) {
  const [draft, setDraft] = useState("");
  const [publishing, setPublishing] = useState(false);
  const [composerError, setComposerError] = useState<string | null>(null);
  const [sinDestinatario, setSinDestinatario] = useState<string | null>(null);

  const [editingId, setEditingId] = useState<string | null>(null);
  const [editDraft, setEditDraft] = useState("");
  const [savingEdit, setSavingEdit] = useState(false);
  const [editError, setEditError] = useState<string | null>(null);
  const [focoEditar, setFocoEditar] = useState<string | null>(null);
  const [expandedOriginals, setExpandedOriginals] = useState<Record<string, boolean>>({});

  const cuerpoRef = useRef<HTMLDivElement | null>(null);
  const composerRef = useRef<HTMLTextAreaElement | null>(null);
  const editarRefs = useRef<Record<string, HTMLButtonElement | null>>({});

  useEffect(() => {
    if (enfocarAlCargar && estado.status === "ready") {
      cuerpoRef.current?.focus();
      onEnfocado();
    }
  }, [enfocarAlCargar, estado.status, onEnfocado]);

  useEffect(() => {
    if (!editingId) return;
    document.getElementById(`${idBase}-edit-${editingId}`)?.focus();
  }, [editingId, idBase]);

  useEffect(() => {
    if (!focoEditar) return;
    editarRefs.current[focoEditar]?.focus();
  }, [focoEditar]);

  const data = estado.status === "ready" ? estado.data : null;
  const maxCharacters = data?.maxCharacters ?? 1000;
  const trimmedDraft = draft.trim();
  const draftExceeded = trimmedDraft.length > maxCharacters;
  const modo = data ? modoDelPanel(viewer, contraparte, data, readOnly) : null;
  const conCompositor = modo === "compositor";
  const contraparteEscribible = contraparte === "empresa-organismo" ? null : contraparte;
  const canSend = conCompositor && trimmedDraft.length > 0 && !draftExceeded && !publishing;

  const handlePublish = async () => {
    if (!canSend) return;
    setPublishing(true);
    setComposerError(null);
    setSinDestinatario(null);
    try {
      const created = await onPublicar(trimmedDraft);
      setDraft("");
      const omitido = created.dispatchStatus === "omitido" && contraparteEscribible;
      const aviso = omitido ? SIN_DESTINATARIO[contraparteEscribible] : null;
      setSinDestinatario(aviso);
      onAnunciar(aviso ?? LIT.publicado);
      composerRef.current?.focus();
    } catch (e) {
      setComposerError(
        e instanceof ProcedureMessagesApiError && e.status === 429 ? LIT.rateLimit : LIT.errorPublicar,
      );
    } finally {
      setPublishing(false);
    }
  };

  const startEdit = (msg: ProcedureMessageItem) => {
    setFocoEditar(null);
    setEditingId(msg.id);
    setEditDraft(msg.body);
    setEditError(null);
  };

  const cancelEdit = (devolverFocoA?: string) => {
    setEditingId(null);
    setEditDraft("");
    setEditError(null);
    if (devolverFocoA) setFocoEditar(devolverFocoA);
  };

  const handleSaveEdit = async (msg: ProcedureMessageItem) => {
    const trimmed = editDraft.trim();
    if (!trimmed) {
      setEditError(LIT.editarVacio);
      return;
    }
    if (trimmed.length > maxCharacters) {
      setEditError(`Supera el límite de ${maxCharacters} caracteres.`);
      return;
    }
    if (trimmed === msg.body) {
      setEditError(LIT.editarSinCambios);
      return;
    }
    setSavingEdit(true);
    setEditError(null);
    try {
      await onEditar(msg.id, trimmed);
      setEditingId(null);
      setEditDraft("");
      setFocoEditar(msg.id);
      onAnunciar(LIT.editado);
    } catch (e) {
      // SP-19: el tope de ediciones tiene literal propio; nunca el texto del servidor. El editor sigue abierto.
      setEditError(
        e instanceof ProcedureMessagesApiError && e.status === 422 && e.code === "limite_revisiones_excedido"
          ? LIT.limiteEdiciones
          : LIT.errorEditar,
      );
    } finally {
      setSavingEdit(false);
    }
  };

  const contador = (n: number, excedido: boolean) =>
    `${n} / ${maxCharacters} caracteres${excedido ? " · supera el límite" : ""}`;

  return (
    <div
      ref={cuerpoRef}
      tabIndex={-1}
      data-testid="muro-hilo-cuerpo"
      className={`space-y-3 rounded-xl ${FOCO}`}
    >
      {estado.status === "loading" ? (
        <div className="space-y-2.5" role="status" data-testid="muro-mensajes-loading">
          <div className="h-12 w-3/4 animate-pulse rounded-xl bg-[var(--di-surface-sunken)]" />
          <div className="ml-auto h-12 w-2/3 animate-pulse rounded-xl bg-[var(--di-surface-sunken)]" />
          <span className="sr-only">{LIT.cargando}</span>
        </div>
      ) : null}

      {estado.status === "error" ? (
        <div
          role="alert"
          data-testid="muro-mensajes-error"
          className="rounded-xl border border-[var(--badge-danger-border)] bg-[var(--badge-danger-bg)] p-3.5 text-xs text-[var(--badge-danger-fg)]"
        >
          <p className="m-0 font-semibold">{LIT.errorTitulo}</p>
          <p className="mt-1">{LIT.errorCuerpo}</p>
          <button
            type="button"
            onClick={onReintentar}
            className={`mt-2.5 rounded-lg bg-[var(--di-accent)] px-3 py-1.5 text-[11px] font-semibold text-[var(--di-on-accent)] transition hover:bg-[var(--di-accent-hover)] ${FOCO}`}
          >
            {LIT.reintentar}
          </button>
        </div>
      ) : null}

      {data && modo ? (
        <>
          {!compacta ? (
            <p className="m-0 text-xs text-[var(--di-text-secondary)]">{ayudaDelHilo(viewer, contraparte, data)}</p>
          ) : null}

          {conCompositor ? (
            <div
              data-testid="muro-mensajes-franja"
              className="flex flex-wrap items-center justify-between gap-2 rounded-xl border border-[var(--badge-info-border)] bg-[var(--badge-info-bg)] px-3 py-2 text-[11px] text-[var(--badge-info-fg)]"
            >
              <span>
                {data.counterpartHasRecipients
                  ? `Límite: ${maxCharacters} caracteres · Aviso por correo activo${
                      esSuperAdmin && data.counterpartRecipientsCount != null
                        ? ` (${data.counterpartRecipientsCount} destinatario${
                            data.counterpartRecipientsCount === 1 ? "" : "s"
                          })`
                        : ""
                    }`
                  : `Límite: ${maxCharacters} caracteres · Sin correo de aviso: el mensaje queda registrado en el trámite.`}
              </span>
              {esSuperAdmin ? (
                <Link
                  href="/admin/plataforma/configuracion-mensajes"
                  className={`font-semibold underline underline-offset-2 ${FOCO}`}
                >
                  Configuración de mensajes
                </Link>
              ) : null}
            </div>
          ) : null}

          {modo !== "no-disponible" || data.messages.length > 0 ? (
            <div
              role="log"
              tabIndex={0}
              aria-label={`Historial de mensajes: ${ROTULO_PESTANA[contraparte]}`}
              className={`max-h-[60vh] space-y-3 overflow-y-auto rounded-xl border border-[var(--di-border)] bg-[var(--di-surface-sunken)] p-3 sm:max-h-96 ${FOCO}`}
            >
              {data.messages.length === 0 ? (
                <div
                  data-testid="muro-mensajes-empty"
                  className="flex flex-col items-center gap-2 py-6 text-center text-xs text-[var(--di-text-secondary)]"
                >
                  <Icono nombre="correo" size={28} className="text-[var(--di-text-tertiary)]" />
                  <span>
                    {contraparte === "empresa-organismo"
                      ? LIT.vacioEmpresaOrganismo
                      : conCompositor && contraparteEscribible
                        ? VACIO_CON_COMPOSITOR[contraparteEscribible]
                        : LIT.vacioLectura}
                  </span>
                </div>
              ) : (
                data.messages.map((msg) => {
                  const isOwn = msg.isOwnMessage;
                  const puedeEditar = isOwn && conCompositor;
                  const isEditingThis = editingId === msg.id;
                  const originalsOpen = Boolean(expandedOriginals[msg.id]);
                  return (
                    <article
                      key={msg.id}
                      data-testid={`muro-mensaje-${msg.id}`}
                      className={`flex flex-col ${isOwn ? "items-end" : "items-start"}`}
                    >
                      <div
                        className={`max-w-full rounded-2xl px-3.5 py-2.5 text-xs sm:max-w-[88%] ${
                          isOwn
                            ? "rounded-br-sm bg-[var(--di-action)] text-[var(--di-on-action-tinta)]"
                            : "rounded-bl-sm border border-[var(--di-border)] bg-[var(--di-surface-elevated)] text-[var(--di-text-primary)]"
                        }`}
                      >
                        <p className="m-0 mb-1 flex flex-wrap items-center gap-x-1.5 gap-y-0.5 text-[11px]">
                          <span className="font-semibold">{firmaAutor(msg, data)}</span>
                          <span aria-hidden="true">·</span>
                          <time dateTime={msg.createdAt}>{formatFechaHora(msg.createdAt)}</time>
                          {msg.isEdited ? <span className="font-semibold italic">(editado)</span> : null}
                        </p>

                        {isEditingThis ? (
                          <div className="mt-1.5 space-y-2">
                            <label htmlFor={`${idBase}-edit-${msg.id}`} className="sr-only">
                              Editar mensaje
                            </label>
                            <textarea
                              id={`${idBase}-edit-${msg.id}`}
                              rows={3}
                              value={editDraft}
                              onChange={(e) => setEditDraft(e.target.value)}
                              onKeyDown={(e) => {
                                if (e.key === "Escape") {
                                  e.preventDefault();
                                  e.stopPropagation();
                                  cancelEdit(msg.id);
                                }
                              }}
                              aria-invalid={editDraft.trim().length > maxCharacters}
                              className={`w-full rounded-xl border border-[var(--di-border)] bg-[var(--di-surface-elevated)] p-2 text-xs text-[var(--di-text-primary)] ${FOCO}`}
                            />
                            <div className="flex flex-wrap items-center justify-between gap-2 text-[11px]">
                              <span>
                                {contador(
                                  editDraft.trim().length,
                                  editDraft.trim().length > maxCharacters,
                                )}
                              </span>
                              <div className="flex items-center gap-1.5">
                                <button
                                  type="button"
                                  onClick={() => cancelEdit(msg.id)}
                                  disabled={savingEdit}
                                  className={`rounded-lg border border-current px-2.5 py-1 text-[11px] font-semibold ${
                                    isOwn ? FOCO_SOBRE_ACCION : FOCO
                                  }`}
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
                                  className={`rounded-lg bg-[var(--di-surface-elevated)] px-2.5 py-1 text-[11px] font-semibold text-[var(--di-action)] disabled:opacity-60 ${
                                    isOwn ? FOCO_SOBRE_ACCION : FOCO
                                  }`}
                                >
                                  {savingEdit ? "Guardando…" : "Guardar edición"}
                                </button>
                              </div>
                            </div>
                            {editError ? (
                              <p
                                role="alert"
                                className="m-0 rounded-lg border border-[var(--badge-danger-border)] bg-[var(--badge-danger-bg)] px-2 py-1 text-[11px] font-semibold text-[var(--badge-danger-fg)]"
                              >
                                {editError}
                              </p>
                            ) : null}
                          </div>
                        ) : (
                          <p className="m-0 whitespace-pre-wrap break-words leading-relaxed">{msg.body}</p>
                        )}

                        {!isEditingThis && (puedeEditar || msg.revisions.length > 0) ? (
                          <div className="mt-1.5 flex flex-wrap items-center gap-3 text-[11px]">
                            {puedeEditar ? (
                              <button
                                type="button"
                                ref={(el) => {
                                  editarRefs.current[msg.id] = el;
                                }}
                                onClick={() => startEdit(msg)}
                                className={`rounded font-semibold underline underline-offset-2 ${
                                  isOwn ? FOCO_SOBRE_ACCION : FOCO
                                }`}
                              >
                                Editar
                              </button>
                            ) : null}
                            {msg.revisions.length > 0 ? (
                              <button
                                type="button"
                                aria-expanded={originalsOpen}
                                onClick={() =>
                                  setExpandedOriginals((prev) => ({ ...prev, [msg.id]: !prev[msg.id] }))
                                }
                                className={`rounded font-semibold underline underline-offset-2 ${
                                  isOwn ? FOCO_SOBRE_ACCION : `text-[var(--di-action)] ${FOCO}`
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

                        {originalsOpen && msg.revisions.length > 0 ? (
                          <div
                            data-testid={`muro-revisiones-${msg.id}`}
                            className="mt-2 space-y-1.5 rounded-xl border border-[var(--di-border)] bg-[var(--di-surface-elevated)] p-2 text-[11px] text-[var(--di-text-primary)]"
                          >
                            <p className="m-0 text-[10px] font-bold uppercase tracking-wide text-[var(--di-text-secondary)]">
                              Historial de versiones anteriores
                            </p>
                            {msg.revisions.map((rev) => (
                              <div key={rev.id} className="rounded-lg border border-[var(--di-border)] p-1.5">
                                <div className="text-[10px] text-[var(--di-text-tertiary)]">
                                  Versión #{rev.revisionNumber} · {formatFechaHora(rev.previousRecordedAt)}
                                </div>
                                <p className="mt-0.5 whitespace-pre-wrap break-words">{rev.previousBody}</p>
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
          ) : null}

          {modo === "no-disponible" ? (
            <div
              role="status"
              data-testid="muro-mensajes-no-disponible"
              className="rounded-xl border border-[var(--badge-warning-border)] bg-[var(--badge-warning-bg)] px-3.5 py-2.5 text-xs text-[var(--badge-warning-fg)]"
            >
              {motivoNoDisponible(data)}
            </div>
          ) : null}

          {modo === "lectura" || modo === "lectura-ot" ? (
            <div
              data-testid="muro-mensajes-solo-lectura"
              className="flex items-start gap-2 rounded-xl border border-[var(--badge-neutral-border)] bg-[var(--badge-neutral-bg)] px-3.5 py-2.5 text-xs text-[var(--badge-neutral-fg)]"
            >
              <Icono nombre="candado" className="mt-0.5 h-3.5 w-3.5 shrink-0" />
              <span>{avisoSoloLectura(viewer, contraparte, data, modo)}</span>
            </div>
          ) : null}

          {conCompositor && contraparteEscribible ? (
            <div className="space-y-2">
              <label htmlFor={`${idBase}-composer`} className="sr-only">
                {`Mensaje para ${COMPOSITOR_PARA[contraparteEscribible]}`}
              </label>
              <span id={`${idBase}-atajo`} className="sr-only">
                {LIT.atajo}
              </span>
              <textarea
                id={`${idBase}-composer`}
                ref={composerRef}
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
                placeholder={LIT.placeholder}
                aria-invalid={draftExceeded}
                aria-describedby={`${idBase}-atajo ${idBase}-contador ${idBase}-aviso-datos`}
                className={`w-full rounded-xl border bg-[var(--di-surface-elevated)] p-3 text-xs text-[var(--di-text-primary)] placeholder:text-[var(--di-text-tertiary)] ${FOCO} ${
                  draftExceeded ? "border-[var(--badge-danger-border)]" : "border-[var(--di-border-control)]"
                }`}
              />
              <div className="flex flex-wrap items-center justify-between gap-2">
                <span
                  id={`${idBase}-contador`}
                  data-testid="muro-mensajes-counter"
                  className={`text-[11px] font-semibold ${
                    draftExceeded ? "text-[var(--badge-danger-fg)]" : "text-[var(--di-text-secondary)]"
                  }`}
                >
                  {contador(trimmedDraft.length, draftExceeded)}
                </span>
                <button
                  type="button"
                  onClick={() => void handlePublish()}
                  disabled={!canSend}
                  className={`inline-flex w-full items-center justify-center gap-1.5 rounded-xl bg-[var(--di-action)] px-4 py-1.5 text-xs font-semibold text-[var(--di-on-action-tinta)] transition disabled:cursor-not-allowed disabled:opacity-60 sm:w-auto ${FOCO}`}
                >
                  {publishing ? "Publicando…" : "Publicar"}
                </button>
              </div>
              <p
                id={`${idBase}-aviso-datos`}
                data-testid="muro-mensajes-aviso-datos"
                className="m-0 text-xs text-[var(--di-text-secondary)]"
              >
                {LIT.avisoDatos}
              </p>
              {composerError ? (
                <p
                  role="alert"
                  className="m-0 rounded-lg border border-[var(--badge-danger-border)] bg-[var(--badge-danger-bg)] px-3 py-2 text-xs font-medium text-[var(--badge-danger-fg)]"
                >
                  {composerError}
                </p>
              ) : null}
              {sinDestinatario ? (
                <p
                  data-testid="muro-mensajes-sin-destinatario"
                  className="m-0 rounded-lg border border-[var(--badge-info-border)] bg-[var(--badge-info-bg)] px-3 py-2 text-xs text-[var(--badge-info-fg)]"
                >
                  {sinDestinatario}
                </p>
              ) : null}
            </div>
          ) : null}
        </>
      ) : null}
    </div>
  );
}
