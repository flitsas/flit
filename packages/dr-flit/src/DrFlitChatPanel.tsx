"use client";

import { Icono } from "@flit/ui/Icono";
import { useEffect, useRef, type KeyboardEvent, type RefObject } from "react";
import {
  hasActiveConversation,
  isComposerEnabled,
  remainingChatMessages,
  shouldWarnChatUsage,
  type DrFlitChatState,
} from "./conversation";
import { DrFlitUsageNotice } from "./DrFlitUsageNotice";
import { DrFlitSupportCaseForm } from "./DrFlitSupportCaseForm";
import { DrFlitConsentPrompt } from "./DrFlitConsentPrompt";
import { DrFlitSupportCaseConfirm } from "./DrFlitSupportCaseConfirm";
import { DrFlitSupportCaseCreated } from "./DrFlitSupportCaseCreated";
import { DrFlitSupportCaseError } from "./DrFlitSupportCaseError";
import type { DrFlitSupportCaseDraft } from "./chat-types";
import { DR_FLIT_CHAT_ENABLED, DR_FLIT_COMPOSER_EXAMPLE, type DrFlitHelpOptionId } from "./copy";
import { DR_FLIT_ASSETS } from "./dr-flit-assets";
import { DrFlitBackToSearch } from "./DrFlitBackToSearch";
import { DrFlitBranchChoices } from "./DrFlitBranchChoices";
import { DrFlitComposer } from "./DrFlitComposer";
import { DrFlitEndChatButton } from "./DrFlitEndChatButton";
import { DrFlitHelpResults } from "./DrFlitHelpResults";
import { DrFlitMessageBubble } from "./DrFlitMessageBubble";
import { DrFlitSessionMenu } from "./DrFlitSessionMenu";
import { DrFlitSupportPanel } from "./DrFlitSupportPanel";
import type { DrFlitGestionCapability } from "./ports";

export function DrFlitChatPanel({
  open,
  panelId,
  state,
  onClose,
  onEndChat,
  capabilities,
  registry,
  normativa,
  hasManual = true,
  composerExample,
  onSelectCapability,
  onSelectHelpOption,
  onSelectBranch,
  onBackToSearch,
  onSend,
  onNavigate,
  onOpenSupportCase,
  onUpdateSupportDraft,
  onContinueSupportCase,
  onCancelSupportCase,
  onAttachSupportFile,
  onSubmitSupportCase,
  onEditSupportCase,
  onAcceptConsent,
  onDeclineConsent,
  consentBusy,
  panelRef,
  closeButtonRef,
  inputRef,
}: {
  open: boolean;
  panelId: string;
  state: DrFlitChatState;
  onClose: () => void;
  onEndChat: () => void;
  /** Capacidades vigentes (Gestión). Sin ninguna, el menú no ofrece Gestión. */
  capabilities: readonly DrFlitGestionCapability[];
  /** Todas, con las de las ramas, para pintar el resultado guardado. */
  registry: ReadonlyMap<string, DrFlitGestionCapability>;
  /** Opción «Normativa» del menú de Ayuda; `null` si la app no la ofrece. */
  normativa: { label: string; description: string } | null;
  /** Sin manual, «Necesito ayuda» se describe como preguntar o registrar un caso. */
  hasManual?: boolean;
  /** Ejemplo del compositor cuando se puede preguntar libremente. */
  composerExample?: string;
  onSelectCapability: (id: string) => void;
  onSelectHelpOption: (id: DrFlitHelpOptionId) => void;
  onSelectBranch: (branchId: string) => void;
  onBackToSearch: () => void;
  onSend: (text: string) => void;
  onNavigate: (href: string) => void;
  /** Feature #12917 — formulario del caso de soporte en el chat. */
  onOpenSupportCase: () => void;
  onUpdateSupportDraft: (draft: DrFlitSupportCaseDraft) => void;
  onContinueSupportCase: () => void;
  onCancelSupportCase: () => void;
  onAttachSupportFile: (file: File) => Promise<string | null>;
  onSubmitSupportCase: () => void;
  onEditSupportCase: () => void;
  /** HU #12931 — autorización del tratamiento de datos antes de usar IA o soporte. */
  onAcceptConsent: () => void;
  onDeclineConsent: () => void;
  consentBusy: boolean;
  panelRef: RefObject<HTMLDivElement | null>;
  closeButtonRef: RefObject<HTMLButtonElement | null>;
  inputRef: RefObject<HTMLInputElement | null>;
}) {
  const threadRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) return;
    const el = threadRef.current;
    if (!el) return;
    el.scrollTop = el.scrollHeight;
  }, [
    open,
    state.messages,
    state.session,
    state.showSessionMenu,
    state.showSupportInfo,
    state.showBranches,
    state.capabilityResult,
    state.helpResults,
    state.manualHomeHref,
    state.showBackToSearch,
    state.isTyping,
    state.phase,
  ]);

  if (!open) return null;

  const composerEnabled = isComposerEnabled(state);
  const canEndChat = hasActiveConversation(state);
  const resultCapability = state.capabilityResult ? registry.get(state.capabilityResult.capabilityId) : undefined;
  const branchOwner = state.pendingCapability ? registry.get(state.pendingCapability) : undefined;

  // Escape cierra el panel (conserva la conversación) y el foco vuelve al botón de DR. FLIT.
  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.key !== "Escape" || event.defaultPrevented) return;
    event.stopPropagation();
    onClose();
  };

  return (
    <div
      ref={panelRef}
      id={panelId}
      role="dialog"
      aria-modal="false"
      aria-labelledby={`${panelId}-title`}
      onKeyDown={onKeyDown}
      // overflow-clip y no overflow-hidden: recorta igual, pero un focus() de un campo del formulario del
      // caso no puede desplazar el panel fijo (con hidden lo desplazaba y el panel quedaba en blanco).
      className="dr-flit dr-flit-panel-enter fixed inset-y-0 right-0 z-50 flex h-dvh max-h-dvh w-full max-w-md flex-col overflow-clip"
      style={{
        background: "var(--dr-flit-panel-bg)",
        borderTopLeftRadius: "var(--dr-flit-radius-widget)",
        borderBottomLeftRadius: "var(--dr-flit-radius-widget)",
        boxShadow: "var(--dr-flit-shadow-panel)",
        fontFamily: "var(--dr-flit-font)",
      }}
    >
        <header
          className="relative flex shrink-0 items-center gap-2 overflow-clip px-4 py-3.5"
          style={{ background: "var(--dr-flit-gradient-header)" }}
        >
          {/* Círculo turquesa decorativo de la franja del Modal, detrás de la X. */}
          <span
            aria-hidden="true"
            className="pointer-events-none absolute -right-[30px] -top-[60px] h-[120px] w-[120px] rounded-full bg-[color:var(--di-highlight-decor)]"
          />
          {/* eslint-disable-next-line @next/next/no-img-element */}
          <img
            src={DR_FLIT_ASSETS.header}
            alt=""
            aria-hidden="true"
            className="relative z-[1] h-10 w-10 shrink-0 rounded-full object-cover ring-2 ring-[color-mix(in_srgb,var(--di-on-accent)_40%,transparent)]"
            draggable={false}
          />
          <div className="relative z-[1] min-w-0 flex-1">
            <h2
              id={`${panelId}-title`}
              className="text-base font-bold text-[color:var(--di-on-accent)] leading-tight"
            >
              DR. FLIT
            </h2>
            <p className="text-xs text-[color:var(--di-on-accent)] opacity-85 leading-snug">
              Tu asistente inteligente de FLIT
            </p>
          </div>
          <button
            ref={closeButtonRef}
            type="button"
            onClick={onClose}
            aria-label="Cerrar DR. FLIT"
            title="Ocultar panel (conserva la conversación)"
            className="relative z-[1] grid h-10 w-10 shrink-0 place-items-center rounded-full bg-[color-mix(in_srgb,var(--di-on-accent)_18%,transparent)] text-[color:var(--di-on-accent)] transition hover:bg-[color-mix(in_srgb,var(--di-on-accent)_30%,transparent)] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--di-on-accent)]"
          >
            <Icono nombre="cerrar" className="h-5 w-5" />
          </button>
        </header>

        <div
          ref={threadRef}
          className="flex-1 min-h-0 overflow-y-auto overflow-x-hidden break-words px-4 py-4 space-y-3"
          style={{ background: "var(--dr-flit-panel-bg)" }}
          aria-live="polite"
        >
          {state.messages.map((m) => (
            <DrFlitMessageBubble key={m.id} message={m} />
          ))}

          {state.isTyping && (
            <p
              className="text-xs"
              style={{ color: "var(--dr-flit-text-secondary)" }}
            >
              DR. FLIT está escribiendo…
            </p>
          )}

          {state.showBranches && !state.isTyping && branchOwner?.branches && (
            <DrFlitBranchChoices options={branchOwner.branches.options} onSelect={onSelectBranch} />
          )}

          {state.capabilityResult && resultCapability && !state.isTyping && (
            <>{resultCapability.render(state.capabilityResult.result, { navigate: onNavigate })}</>
          )}

          {state.helpResults && state.helpResults.length > 0 && !state.isTyping && (
            <DrFlitHelpResults results={state.helpResults} onOpen={onNavigate} />
          )}

          {state.manualHomeHref && !state.isTyping && (
            <button
              type="button"
              onClick={() => state.manualHomeHref && onNavigate(state.manualHomeHref)}
              className="flex w-full items-center gap-3 rounded-[var(--dr-flit-radius-card)] border p-3 text-left transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--dr-flit-focus)] focus-visible:ring-offset-2"
              style={{
                borderColor: "var(--dr-flit-border)",
                background: "var(--dr-flit-card-bg)",
                boxShadow: "var(--dr-flit-shadow-card)",
              }}
            >
              <span
                className="grid h-10 w-10 shrink-0 place-items-center rounded-full"
                style={{ background: "var(--dr-flit-icon-tint)" }}
                aria-hidden="true"
              >
                <Icono nombre="ayuda" className="h-5 w-5" style={{ color: "var(--dr-flit-brand-blue)" }} />
              </span>
              <span className="min-w-0 flex-1">
                <span
                  className="block text-sm font-semibold"
                  style={{ color: "var(--dr-flit-brand-title)" }}
                >
                  Abrir Centro de Ayuda
                </span>
                <span
                  className="mt-0.5 block text-xs"
                  style={{ color: "var(--dr-flit-text-secondary)" }}
                >
                  Explora el manual completo
                </span>
              </span>
            </button>
          )}

          {shouldWarnChatUsage(state) && state.chatUsage && !state.isTyping && (
            <DrFlitUsageNotice
              remaining={remainingChatMessages(state) ?? 0}
              used={state.chatUsage.messagesUsedToday}
              limit={state.chatUsage.dailyLimit}
            />
          )}

          {state.showSupportInfo && !state.isTyping && (
            <DrFlitSupportPanel onOpenCaseForm={onOpenSupportCase} />
          )}

          {state.phase === "collecting_support_case" && state.supportDraft && (
            <DrFlitSupportCaseForm
              draft={state.supportDraft}
              onChange={onUpdateSupportDraft}
              onContinue={onContinueSupportCase}
              onCancel={onCancelSupportCase}
              onAttach={onAttachSupportFile}
            />
          )}

          {(state.phase === "confirming_support_case" || state.phase === "submitting_support_case") &&
            state.supportDraft && (
              <DrFlitSupportCaseConfirm
                draft={state.supportDraft}
                submitting={state.phase === "submitting_support_case"}
                onConfirm={onSubmitSupportCase}
                onEdit={onEditSupportCase}
              />
            )}

          {state.phase === "support_case_created" && state.supportResult && (
            <DrFlitSupportCaseCreated result={state.supportResult} onOpen={onNavigate} />
          )}

          {state.phase === "support_case_error" && (
            <DrFlitSupportCaseError
              message={state.supportError ?? "No pudimos radicar tu caso en este momento."}
              onRetry={onSubmitSupportCase}
              onEdit={onEditSupportCase}
            />
          )}

          {state.phase === "awaiting_consent" && (
            <DrFlitConsentPrompt
              accepting={consentBusy}
              error={state.consentError ?? null}
              onAccept={onAcceptConsent}
              onDecline={onDeclineConsent}
            />
          )}

          {state.showSessionMenu && !state.isTyping && (
            <DrFlitSessionMenu
              capabilities={capabilities}
              normativa={normativa}
              hasManual={hasManual}
              onSelectCapability={onSelectCapability}
              onSelectHelpOption={onSelectHelpOption}
            />
          )}

          {state.showBackToSearch && !state.isTyping && (
            <div className="pt-1">
              <DrFlitBackToSearch onBack={onBackToSearch} />
            </div>
          )}

          {canEndChat && !state.isTyping && (
            <div className="pt-2">
              <DrFlitEndChatButton onEnd={onEndChat} />
              <p
                className="mt-1.5 text-center text-[11px] leading-snug"
                style={{ color: "var(--dr-flit-text-muted)" }}
              >
                Borra esta conversación. La X solo oculta el panel.
              </p>
            </div>
          )}
        </div>

      <DrFlitComposer
        onSend={onSend}
        inputRef={inputRef}
        disabled={state.isTyping || !composerEnabled}
        placeholder={
          DR_FLIT_CHAT_ENABLED && state.phase !== "awaiting_value"
            ? (composerExample ?? DR_FLIT_COMPOSER_EXAMPLE)
            : undefined
        }
      />
    </div>
  );
}
