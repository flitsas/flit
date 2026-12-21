/**
 * Máquina de estados de DR. FLIT (funciones puras). Épica #14791 (ADR-0103): «Gestión» ya no conoce el
 * dominio de ningún producto; son las capacidades que la app registra (valor → rama opcional → ejecutar →
 * pintar). El manual llega por puerto (`DrFlitManualRuntime`), ya filtrado por el perfil del usuario.
 */
import {
  buildBackToMenu,
  buildCancelSupportCase,
  buildContextHelpPrompt,
  buildFreeTextHint,
  buildGreeting,
  buildHelpIntro,
  buildQuickManualIntro,
  buildQuickSinManualIntro,
  buildSinManualIntro,
  buildSearchError,
  buildSupportIntro,
  buildValuePrompt,
  DR_FLIT_DEFAULT_HELP_PROMPT,
  DR_FLIT_HELP_PROMPT_SIN_MANUAL,
  getHelpOptionById,
  type DrFlitHelpOptionId,
  type DrFlitSession,
} from "./copy";
import type { DrFlitHelpResult } from "./help-types";
import type {
  DrFlitChatResponse,
  DrFlitChatTurn,
  DrFlitChatUsage,
  DrFlitCitation,
  DrFlitConsentStatus,
  DrFlitSupportCaseCreated,
  DrFlitSupportCaseDraft,
} from "./chat-types";
import type { DrFlitCapabilityBranch, DrFlitGestionCapability, DrFlitManualRuntime } from "./ports";
import { validateSupportDraft } from "./support-case";

export type DrFlitMessageRole = "bot" | "user";

export interface DrFlitMessage {
  id: string;
  role: DrFlitMessageRole;
  text: string;
}

export type DrFlitPhase =
  | "idle"
  /** Esperando el valor de la capacidad elegida. */
  | "awaiting_value"
  /** La capacidad pide elegir una rama (p. ej. «cliente» → trámites o validaciones). */
  | "awaiting_branch"
  | "awaiting_help_query"
  /** La capacidad se está ejecutando. */
  | "loading"
  /** Resultado de la capacidad. */
  | "showing_result"
  | "showing_help"
  | "showing_support"
  | "error"
  // ── Épica #12718 (ADR-0060 §11) — chat con LLM ──
  | "chat_loading"
  | "showing_chat_reply"
  // ── Feature #12917 — caso de soporte ──
  | "collecting_support_case"
  | "confirming_support_case"
  | "submitting_support_case"
  | "support_case_created"
  | "support_case_error"
  // ── HU #12931 ──
  | "awaiting_consent";

/** Resultado de una capacidad tal como se guarda (y se persiste): datos, no React. */
export interface DrFlitCapabilityResultState {
  capabilityId: string;
  values: Record<string, string>;
  result: unknown;
}

export interface DrFlitChatState {
  messages: DrFlitMessage[];
  session: DrFlitSession;
  phase: DrFlitPhase;
  /** Capacidad (de primer nivel) que está pidiendo valores o eligiendo rama. */
  pendingCapability: string | null;
  /** Valores ya capturados, por id de entrada. */
  pendingValues: Record<string, string>;
  /** Capacidad que corre en `loading` (la misma o la de la rama elegida). */
  runCapability: string | null;
  /** Último texto del usuario (valor o pregunta al chat). */
  queryValue: string | null;
  showSessionMenu: boolean;
  showSupportInfo: boolean;
  showBackToSearch: boolean;
  showBranches: boolean;
  capabilityResult: DrFlitCapabilityResultState | null;
  helpResults: DrFlitHelpResult[] | null;
  manualHomeHref: string | null;
  isTyping: boolean;
  /** HU #12926/#12928 — uso del tope diario que devolvió la última respuesta del chat. */
  chatUsage?: DrFlitChatUsage | null;
  /** Feature #12917 — formulario del caso en curso (solo ids de adjuntos, nunca binarios). */
  supportDraft?: DrFlitSupportCaseDraft | null;
  supportResult?: DrFlitSupportCaseCreated | null;
  supportError?: string | null;
  /** HU #12931 — consentimiento según el backend; ausente = no consultado (no aceptado). */
  consent?: DrFlitConsentStatus | null;
  pendingConsent?: DrFlitPendingConsent | null;
  consentError?: string | null;
}

/** HU #12931 — lo que el usuario pidió antes de que se le solicitara el consentimiento. */
export type DrFlitPendingConsent = { kind: "chat"; text: string } | { kind: "support" } | { kind: "submit" };

/** Lo que varía según la app: si hay Gestión y el manual cargado. */
export interface DrFlitConversationOptions {
  hasGestion?: boolean;
  manual?: DrFlitManualRuntime | null;
  /**
   * La app no da manual: «Necesito ayuda» no promete documentación ni enlaza al Centro de Ayuda; lleva a
   * preguntar o a registrar un caso (Épica #14791, AC4 de #14926). Por defecto `true`.
   */
  hasManual?: boolean;
}

let messageSeq = 0;

export function createMessageId(): string {
  messageSeq += 1;
  return `dr-flit-msg-${messageSeq}`;
}

export function resetMessageIdSeq(): void {
  messageSeq = 0;
}

/** Evita colisiones de id al hidratar conversación desde sessionStorage. */
export function syncMessageIdSeqFromState(state: Pick<DrFlitChatState, "messages">): void {
  let max = 0;
  for (const m of state.messages) {
    const n = Number(String(m.id).replace(/^dr-flit-msg-/, ""));
    if (Number.isFinite(n)) max = Math.max(max, n);
  }
  if (max > messageSeq) messageSeq = max;
}

function botMessage(text: string): DrFlitMessage {
  return { id: createMessageId(), role: "bot", text };
}

function userMessage(text: string): DrFlitMessage {
  return { id: createMessageId(), role: "user", text };
}

function idleMenuFlags(): Pick<DrFlitChatState, "showSessionMenu" | "showSupportInfo"> {
  return { showSessionMenu: true, showSupportInfo: false };
}

function clearActionState(): Pick<
  DrFlitChatState,
  | "pendingCapability"
  | "pendingValues"
  | "runCapability"
  | "queryValue"
  | "showBranches"
  | "capabilityResult"
  | "helpResults"
  | "manualHomeHref"
  | "isTyping"
> {
  return {
    pendingCapability: null,
    pendingValues: {},
    runCapability: null,
    queryValue: null,
    showBranches: false,
    capabilityResult: null,
    helpResults: null,
    manualHomeHref: null,
    isTyping: false,
  };
}

export function createInitialState(
  displayName?: string | null,
  options: { hasGestion?: boolean; chatEnabled?: boolean } = {},
): DrFlitChatState {
  return {
    messages: [botMessage(buildGreeting(displayName, options.chatEnabled, options.hasGestion ?? true))],
    session: options.hasGestion === false ? "ayuda" : "gestion",
    phase: "idle",
    showSessionMenu: true,
    showSupportInfo: false,
    showBackToSearch: false,
    ...clearActionState(),
  };
}

/** Fases de Gestión de la versión anterior a la épica (conversación guardada antes del despliegue). */
const LEGACY_GESTION_PHASES = new Set(["awaiting_value", "awaiting_client_branch", "loading", "showing_tramites", "showing_validaciones", "error"]);

/**
 * Valida y migra una conversación guardada. La de esta versión se restaura tal cual (también a mitad de una
 * búsqueda: al montar se relanza, como siempre). La de la versión anterior conserva mensajes, chat, ayuda y
 * soporte, pero lo que estaba a mitad de Gestión vuelve al menú: sus búsquedas ya no existen con esa forma.
 * Una radicación interrumpida vuelve al resumen (HU #12930: radicar exige siempre un clic).
 */
export function restoreChatState(raw: unknown): DrFlitChatState | null {
  const s = raw as (Partial<DrFlitChatState> & { phase?: string }) | null;
  if (!s || !Array.isArray(s.messages)) return null;
  syncMessageIdSeqFromState({ messages: s.messages });
  let state = s as DrFlitChatState;
  if (!("capabilityResult" in s) || !("pendingValues" in s)) {
    const midGestion = LEGACY_GESTION_PHASES.has(String(s.phase));
    state = {
      ...(s as DrFlitChatState),
      ...clearActionState(),
      queryValue: midGestion ? null : (s.queryValue ?? null),
      helpResults: midGestion ? null : (s.helpResults ?? null),
      manualHomeHref: midGestion ? null : (s.manualHomeHref ?? null),
      ...(midGestion ? { phase: "idle" as const, showBackToSearch: false, ...idleMenuFlags() } : {}),
    };
  }
  if (state.phase === "submitting_support_case") return { ...state, phase: "confirming_support_case", isTyping: false };
  return state;
}

// ── Gestión: capacidades ───────────────────────────────────────────────────────────────────────

export interface SelectCapabilityResult {
  next: DrFlitChatState;
  capability: DrFlitGestionCapability;
}

function valuePrompt(capability: DrFlitGestionCapability, inputIndex: number): string {
  const input = capability.inputs[inputIndex];
  if (inputIndex === 0 && capability.prompt) return capability.prompt;
  return buildValuePrompt(input?.label ?? capability.label);
}

export function applySelectCapability(
  state: DrFlitChatState,
  capability: DrFlitGestionCapability | null | undefined,
): SelectCapabilityResult | null {
  if (!capability) return null;
  return {
    capability,
    next: {
      ...state,
      ...clearActionState(),
      session: "gestion",
      messages: [...state.messages, userMessage(capability.label), botMessage(valuePrompt(capability, 0))],
      phase: "awaiting_value",
      pendingCapability: capability.id,
      showSessionMenu: false,
      showSupportInfo: false,
      showBackToSearch: false,
    },
  };
}

export interface UserTextOptions extends DrFlitConversationOptions {
  /**
   * HU #12926 — el texto libre fuera de un flujo guiado va al chat con LLM. Apagado, se conserva el
   * comportamiento previo: pedir que elija una opción del menú.
   */
  chatEnabled?: boolean;
  /** HU #12931 — sin consentimiento, el texto que iría al LLM pide primero la aceptación. */
  requireConsent?: boolean;
  /** La capacidad de `pendingCapability`, resuelta por quien llama. */
  pendingCapability?: DrFlitGestionCapability | null;
}

function applyHelpResults(
  state: DrFlitChatState,
  text: string,
  results: DrFlitHelpResult[],
  manual: DrFlitManualRuntime | null | undefined,
  hasManual = true,
) {
  if (!hasManual) {
    return {
      ...state,
      ...clearActionState(),
      messages: [...state.messages, botMessage(buildSinManualIntro())],
      phase: "showing_support" as const,
      session: "ayuda" as const,
      queryValue: text,
      showSessionMenu: false,
      showSupportInfo: true,
      showBackToSearch: true,
    };
  }
  return {
    ...state,
    ...clearActionState(),
    messages: [...state.messages, botMessage(buildHelpIntro(text, results.length))],
    phase: "showing_help" as const,
    session: "ayuda" as const,
    queryValue: text,
    showSessionMenu: false,
    showSupportInfo: false,
    showBackToSearch: true,
    helpResults: results,
    manualHomeHref: results.length === 0 ? (manual?.homeHref ?? null) : null,
  };
}

export function applyUserText(state: DrFlitChatState, rawText: string, options: UserTextOptions = {}): DrFlitChatState {
  const text = rawText.trim();
  if (!text) return state;
  const withMessage = { ...state, messages: [...state.messages, userMessage(text)] };

  // Con el chat con IA, la pregunta tras «Necesito ayuda» va a la IA; el buscador local del manual queda
  // para cuando el chat está apagado.
  if (state.phase === "awaiting_help_query" && !options.chatEnabled) {
    const results = options.manual?.search(text, 5) ?? [];
    return applyHelpResults(withMessage, text, results, options.manual, options.hasManual ?? true);
  }

  const capability =
    state.phase === "awaiting_value" && state.pendingCapability && options.pendingCapability?.id === state.pendingCapability
      ? options.pendingCapability
      : null;

  if (!capability && options.chatEnabled) {
    return options.requireConsent ? applyRequestConsent(withMessage, { kind: "chat", text }) : applyChatSend(withMessage, text);
  }

  if (!capability) {
    return {
      ...withMessage,
      messages: [...withMessage.messages, botMessage(buildFreeTextHint(options.hasGestion ?? true))],
      phase: "idle",
      showBackToSearch: false,
      isTyping: false,
      ...idleMenuFlags(),
    };
  }

  const inputs = capability.inputs.length > 0 ? capability.inputs : [{ id: "valor", label: capability.label }];
  const index = Object.keys(state.pendingValues).length;
  const values = { ...state.pendingValues, [inputs[Math.min(index, inputs.length - 1)].id]: text };

  if (Object.keys(values).length < inputs.length) {
    return {
      ...withMessage,
      messages: [...withMessage.messages, botMessage(valuePrompt(capability, Object.keys(values).length))],
      pendingValues: values,
      queryValue: text,
    };
  }

  if (capability.branches && capability.branches.options.length > 0) {
    return {
      ...withMessage,
      ...clearActionState(),
      messages: [...withMessage.messages, botMessage(capability.branches.prompt(values))],
      phase: "awaiting_branch",
      pendingCapability: capability.id,
      pendingValues: values,
      queryValue: text,
      showSessionMenu: false,
      showSupportInfo: false,
      showBranches: true,
      showBackToSearch: true,
    };
  }

  return {
    ...withMessage,
    ...clearActionState(),
    phase: "loading",
    pendingCapability: capability.id,
    pendingValues: values,
    runCapability: capability.id,
    queryValue: text,
    showSessionMenu: false,
    showSupportInfo: false,
    showBackToSearch: false,
    isTyping: true,
  };
}

export function applySelectBranch(state: DrFlitChatState, branch: DrFlitCapabilityBranch | null | undefined): DrFlitChatState {
  if (state.phase !== "awaiting_branch" || !branch) return state;
  return {
    ...state,
    messages: [...state.messages, userMessage(branch.label)],
    phase: "loading",
    runCapability: branch.capability.id,
    showSessionMenu: false,
    showSupportInfo: false,
    showBranches: false,
    showBackToSearch: false,
    capabilityResult: null,
    helpResults: null,
    manualHomeHref: null,
    isTyping: true,
  };
}

export function applyCapabilitySuccess(
  state: DrFlitChatState,
  capability: DrFlitGestionCapability,
  result: unknown,
): DrFlitChatState {
  const values = state.pendingValues;
  const text = capability.describe?.(result, values) ?? "Esto es lo que encontré:";
  return {
    ...state,
    ...clearActionState(),
    messages: [...state.messages, botMessage(text)],
    phase: "showing_result",
    session: "gestion",
    queryValue: state.queryValue,
    showSessionMenu: false,
    showSupportInfo: false,
    showBackToSearch: true,
    capabilityResult: { capabilityId: capability.id, values, result },
  };
}

export function applySearchFailure(state: DrFlitChatState, errorMessage: string): DrFlitChatState {
  return {
    ...state,
    ...clearActionState(),
    messages: [...state.messages, botMessage(buildSearchError(errorMessage))],
    phase: "error",
    session: "gestion",
    queryValue: state.queryValue,
    showSessionMenu: false,
    showSupportInfo: false,
    showBackToSearch: true,
  };
}

export function applyBackToSearch(state: DrFlitChatState, options: DrFlitConversationOptions = {}): DrFlitChatState {
  return {
    ...state,
    messages: [...state.messages, botMessage(buildBackToMenu(options.hasGestion ?? true))],
    phase: "idle",
    ...clearActionState(),
    showBackToSearch: false,
    ...idleMenuFlags(),
  };
}

export function isComposerEnabled(state: DrFlitChatState): boolean {
  return (
    state.phase === "idle" ||
    state.phase === "awaiting_value" ||
    state.phase === "awaiting_help_query" ||
    state.phase === "showing_chat_reply"
  );
}

// ── Ayuda ──────────────────────────────────────────────────────────────────────────────────────

export interface SelectHelpOptions extends DrFlitConversationOptions {
  /** HU-G — artículo del módulo donde está el usuario; se ofrece antes de que escriba. */
  contextArticle?: DrFlitHelpResult | null;
}

export function applySelectHelpOption(
  state: DrFlitChatState,
  optionId: DrFlitHelpOptionId,
  options: SelectHelpOptions = {},
): DrFlitChatState | null {
  const option = getHelpOptionById(optionId);
  if (!option) return null;
  const normativa = options.manual?.normativa;
  const label = optionId === "normativa" && normativa ? normativa.label : option.label;
  const userMsg = userMessage(label);

  if (optionId === "necesito-ayuda" && options.hasManual === false) {
    // Sin manual: se pregunta con sus palabras o se registra un caso (los canales quedan a la vista).
    return {
      ...state,
      ...clearActionState(),
      session: "ayuda",
      messages: [...state.messages, userMsg, botMessage(DR_FLIT_HELP_PROMPT_SIN_MANUAL)],
      phase: "awaiting_help_query",
      showSessionMenu: false,
      showSupportInfo: true,
      showBackToSearch: true,
    };
  }

  if (optionId === "necesito-ayuda") {
    const contextArticle = options.contextArticle ?? null;
    return {
      ...state,
      ...clearActionState(),
      session: "ayuda",
      messages: [
        ...state.messages,
        userMsg,
        botMessage(
          contextArticle
            ? buildContextHelpPrompt(contextArticle.title)
            : (options.manual?.helpPrompt ?? DR_FLIT_DEFAULT_HELP_PROMPT),
        ),
      ],
      phase: "awaiting_help_query",
      showSessionMenu: false,
      showSupportInfo: false,
      showBackToSearch: false,
      helpResults: contextArticle ? [contextArticle] : null,
    };
  }

  if (optionId === "normativa") {
    if (!normativa) return null;
    const article = normativa.article;
    return {
      ...state,
      ...clearActionState(),
      session: "ayuda",
      messages: [...state.messages, userMsg, botMessage(normativa.intro)],
      phase: "showing_help",
      showSessionMenu: false,
      showSupportInfo: false,
      showBackToSearch: true,
      helpResults: article ? [article] : null,
      manualHomeHref: article ? null : (options.manual?.homeHref ?? null),
    };
  }

  return {
    ...state,
    ...clearActionState(),
    session: "ayuda",
    messages: [...state.messages, userMsg, botMessage(buildSupportIntro())],
    phase: "showing_support",
    showSessionMenu: false,
    showSupportInfo: true,
    showBackToSearch: true,
  };
}

// ── Épica #12718 (ADR-0060 §11) — chat con LLM ─────────────────────────────────────────────────

/** Máximo de turnos previos que acepta el backend (`history.maxItems`). */
export const DR_FLIT_CHAT_HISTORY_LIMIT = 12;

/** Máximo de caracteres por turno (`maxLength` del contrato). */
export const DR_FLIT_CHAT_TURN_MAX_LENGTH = 2000;

/** HU #12926 — el texto libre entra a `chat_loading`; `state` ya trae el mensaje del usuario al final. */
export function applyChatSend(state: DrFlitChatState, text: string): DrFlitChatState {
  return {
    ...state,
    ...clearActionState(),
    phase: "chat_loading",
    queryValue: text,
    showSessionMenu: false,
    showSupportInfo: false,
    showBackToSearch: false,
    isTyping: true,
  };
}

/**
 * HU #12926 AC3 — turnos previos al mensaje en curso, acotados a los últimos
 * {@link DR_FLIT_CHAT_HISTORY_LIMIT}. El último mensaje del usuario viaja aparte como `message`.
 */
export function buildChatHistory(state: DrFlitChatState): DrFlitChatTurn[] {
  return state.messages
    .slice(0, -1)
    .filter((m) => m.text.trim().length > 0)
    .slice(-DR_FLIT_CHAT_HISTORY_LIMIT)
    .map((m) => ({
      role: m.role === "user" ? "user" : "assistant",
      text: m.text.slice(0, DR_FLIT_CHAT_TURN_MAX_LENGTH),
    }));
}

/** Tarjeta del manual a partir de una cita del LLM; del manual cargado salen la audiencia y el resumen. */
/** Enlace al manual de una app (`/manual` o `/manual/...`). */
function isManualHref(href: string): boolean {
  return href === "/manual" || href.startsWith("/manual/") || href.startsWith("/manual?");
}

export function citationToHelpResult(citation: DrFlitCitation, manual?: DrFlitManualRuntime | null): DrFlitHelpResult {
  const article = manual?.getBySlug(citation.slug);
  if (article) return article;
  return {
    slug: citation.slug,
    title: citation.title,
    audience: "Todos",
    summary: "",
    href: citation.href,
    ...(citation.sourceHref ? { sourceHref: citation.sourceHref, sourceLabel: "Abrir la fuente" } : {}),
    ...(citation.primarySource ? { primarySource: true } : {}),
  };
}

export interface ChatSuccessOptions extends DrFlitConversationOptions {
  /** HU #12929 — borrador prellenado: con él, «soporte» abre el formulario del caso en el chat. */
  supportDraft?: DrFlitSupportCaseDraft | null;
  /** Capacidades vigentes, para la sugerencia de Gestión del motor. */
  capabilities?: readonly DrFlitGestionCapability[];
}

/**
 * Respuesta del LLM con `status: ok`, bifurcada por intención (ADR-0060 §11): `duda` (reply + citas),
 * `gestion` (a la capacidad sugerida o al menú), `no_claro` (pregunta de seguimiento) y `soporte`.
 */
export function applyChatSuccess(
  state: DrFlitChatState,
  response: DrFlitChatResponse,
  options: ChatSuccessOptions = {},
): DrFlitChatState {
  const withReply = { ...state, messages: [...state.messages, botMessage(response.reply)], chatUsage: response.usage };

  if (response.intent === "gestion") return applyChatGestion(withReply, response, options);

  if (response.intent === "soporte" && options.supportDraft) return applyOpenSupportCase(withReply, options.supportDraft);

  if (response.intent === "soporte") {
    return {
      ...withReply,
      ...clearActionState(),
      phase: "showing_support",
      session: "ayuda",
      showSessionMenu: false,
      showSupportInfo: true,
      showBackToSearch: true,
    };
  }

  // AC4 #14926 — sin manual en esta app, una cita a `/manual/...` llevaría a una página que no existe: se
  // descarta y, en su lugar, quedan a la vista los canales y «Generar un caso de soporte».
  const citations = response.intent === "duda" ? response.citations : [];
  const usable = options.hasManual === false ? citations.filter((c) => !isManualHref(c.href)) : citations;
  const helpResults = usable.map((c) => citationToHelpResult(c, options.manual));
  return {
    ...withReply,
    ...clearActionState(),
    phase: "showing_chat_reply",
    session: "ayuda",
    queryValue: state.queryValue,
    showSessionMenu: false,
    // Sin manual, «no_claro» es la invitación del motor a registrar un caso: los canales quedan a la vista (sin
    // abrir el formulario solo). Con manual, `no_claro` sigue siendo solo la pregunta de seguimiento.
    showSupportInfo: usable.length < citations.length || (options.hasManual === false && response.intent === "no_claro"),
    showBackToSearch: true,
    helpResults: helpResults.length > 0 ? helpResults : null,
  };
}

/**
 * HU #12928 — margen de UI para avisar que quedan pocos mensajes con el asistente hoy. El tope real lo
 * decide y lo cuenta el backend (`usage`).
 */
export const DR_FLIT_USAGE_WARNING_MARGIN = 5;

export function remainingChatMessages(state: DrFlitChatState): number | null {
  const usage = state.chatUsage;
  if (!usage || usage.dailyLimit <= 0) return null;
  return Math.max(0, usage.dailyLimit - usage.messagesUsedToday);
}

export function shouldWarnChatUsage(state: DrFlitChatState): boolean {
  const remaining = remainingChatMessages(state);
  return remaining !== null && remaining > 0 && remaining <= DR_FLIT_USAGE_WARNING_MARGIN;
}

/** HU #12928 AC2 — tope diario alcanzado: el mensaje del backend y de vuelta al menú, que funciona sin LLM. */
export function applyChatRateLimited(state: DrFlitChatState, response: DrFlitChatResponse): DrFlitChatState {
  return {
    ...state,
    ...clearActionState(),
    messages: [...state.messages, botMessage(response.reply)],
    phase: "idle",
    session: "gestion",
    showBackToSearch: false,
    ...idleMenuFlags(),
    chatUsage: response.usage,
  };
}

/**
 * HU #12927 — intención de búsqueda: con una sugerencia que corresponde a una capacidad vigente, pide
 * directamente su valor; si no, deja el menú para que el usuario elija.
 */
function applyChatGestion(state: DrFlitChatState, response: DrFlitChatResponse, options: ChatSuccessOptions): DrFlitChatState {
  const suggestion = response.suggestGestionIntent;
  const capability = suggestion ? options.capabilities?.find((c) => c.suggestionKey === suggestion) : null;
  const selected = applySelectCapability(state, capability);
  if (selected) {
    // applySelectCapability simula el clic en el chip; aquí no hubo clic: solo queda la pregunta del bot.
    const [, prompt] = selected.next.messages.slice(-2);
    return {
      ...selected.next,
      messages: [...state.messages, ...(prompt ? [prompt] : [])],
      showBackToSearch: true,
      chatUsage: state.chatUsage,
    };
  }
  return {
    ...state,
    ...clearActionState(),
    phase: "idle",
    session: "gestion",
    showSessionMenu: true,
    showSupportInfo: false,
    showBackToSearch: false,
  };
}

/**
 * HU #12926 AC2 — el LLM no respondió: responde el buscador del manual con una nota de que es una respuesta
 * rápida. `results` los calcula quien llama (manual cargado o proveedor asíncrono).
 */
export function applyChatDegraded(
  state: DrFlitChatState,
  results: DrFlitHelpResult[],
  options: DrFlitConversationOptions & { usage?: DrFlitChatUsage | null } = {},
): DrFlitChatState {
  const text = state.queryValue ?? "";
  if (options.hasManual === false) {
    const next = applyHelpResults(state, text, [], null, false);
    return {
      ...next,
      messages: [...next.messages.slice(0, -1), { id: next.messages.at(-1)!.id, role: "bot", text: buildQuickSinManualIntro() }],
      chatUsage: options.usage === undefined ? (state.chatUsage ?? null) : options.usage,
    };
  }
  const next = applyHelpResults(state, text, results, options.manual);
  return {
    ...next,
    messages: [...next.messages.slice(0, -1), { id: next.messages.at(-1)!.id, role: "bot", text: buildQuickManualIntro(text, results.length) }],
    chatUsage: options.usage === undefined ? (state.chatUsage ?? null) : options.usage,
  };
}

/** True si hay una interacción en curso (no el menú principal). */
export function hasActiveConversation(state: DrFlitChatState): boolean {
  if (state.phase === "idle" && state.showSessionMenu && !state.isTyping) return false;
  return (
    state.phase !== "idle" ||
    !state.showSessionMenu ||
    state.showBackToSearch ||
    state.showSupportInfo ||
    state.showBranches ||
    state.capabilityResult != null ||
    state.helpResults != null ||
    state.manualHomeHref != null ||
    state.isTyping
  );
}

// ── Feature #12917 — caso de soporte (ADR-0060 §7.2 y §11) ─────────────────────────────────────

export function applyOpenSupportCase(state: DrFlitChatState, draft: DrFlitSupportCaseDraft): DrFlitChatState {
  return {
    ...state,
    ...clearActionState(),
    messages: [
      ...state.messages,
      botMessage("Completa estos datos y te muestro un resumen antes de radicar el caso. Ya llené lo que la plataforma sabe de ti."),
    ],
    phase: "collecting_support_case",
    session: "ayuda",
    showSessionMenu: false,
    showSupportInfo: false,
    showBackToSearch: false,
    supportDraft: draft,
    supportResult: null,
    supportError: null,
  };
}

export function applyUpdateSupportDraft(state: DrFlitChatState, draft: DrFlitSupportCaseDraft): DrFlitChatState {
  return { ...state, supportDraft: draft };
}

/** HU #12929 AC2 — «Continuar»: con campos faltantes no avanza; completo, pasa al resumen. */
export function applyContinueSupportCase(state: DrFlitChatState): DrFlitChatState {
  const draft = state.supportDraft;
  if (!draft || Object.keys(validateSupportDraft(draft)).length > 0) return state;
  return { ...state, phase: "confirming_support_case", supportError: null };
}

export function applyEditSupportCase(state: DrFlitChatState): DrFlitChatState {
  if (!state.supportDraft) return state;
  return { ...state, phase: "collecting_support_case" };
}

export function applyCancelSupportCase(state: DrFlitChatState, options: DrFlitConversationOptions = {}): DrFlitChatState {
  return {
    ...state,
    ...clearActionState(),
    messages: [...state.messages, botMessage(buildCancelSupportCase(options.hasGestion ?? true))],
    phase: "idle",
    showBackToSearch: false,
    ...idleMenuFlags(),
    supportDraft: null,
    supportResult: null,
    supportError: null,
  };
}

/**
 * HU #12930 AC1 — clic explícito en «Confirmar y radicar caso» (o «Reintentar»). Única transición a
 * `submitting_support_case`: ninguna respuesta del LLM puede disparar la radicación (ADR-0060 §8.2.3).
 */
export function applySubmitSupportCase(state: DrFlitChatState): DrFlitChatState {
  if (!state.supportDraft) return state;
  if (state.phase !== "confirming_support_case" && state.phase !== "support_case_error") return state;
  return { ...state, phase: "submitting_support_case", supportError: null, isTyping: true };
}

export function applySupportCaseCreated(state: DrFlitChatState, result: DrFlitSupportCaseCreated): DrFlitChatState {
  return {
    ...state,
    ...clearActionState(),
    messages: [
      ...state.messages,
      botMessage(
        `Tu caso **#${result.caseId}** quedó radicado. El equipo de soporte lo revisará y te contactará por los datos que dejaste.`,
      ),
    ],
    phase: "support_case_created",
    showSessionMenu: false,
    showSupportInfo: false,
    showBackToSearch: true,
    supportDraft: null,
    supportResult: result,
    supportError: null,
  };
}

export function applySupportCaseError(state: DrFlitChatState, message: string): DrFlitChatState {
  return { ...state, phase: "support_case_error", isTyping: false, supportError: message };
}

// ── HU #12931 — consentimiento del tratamiento de datos ───────────────────────────────────────
// El chat con IA y el caso de soporte envían datos a terceros: exigen la aceptación de la versión vigente.
// El menú sin IA (Gestión, Necesito ayuda, Normativa) no la necesita.

export function hasConsent(state: DrFlitChatState): boolean {
  return state.consent?.accepted === true;
}

export function applyConsentStatus(state: DrFlitChatState, status: DrFlitConsentStatus): DrFlitChatState {
  return { ...state, consent: status };
}

export function applyRequestConsent(state: DrFlitChatState, pending: DrFlitPendingConsent): DrFlitChatState {
  return {
    ...state,
    phase: "awaiting_consent",
    pendingConsent: pending,
    consentError: null,
    isTyping: false,
    showSessionMenu: false,
    showSupportInfo: false,
    showBackToSearch: false,
    showBranches: false,
    helpResults: null,
    capabilityResult: null,
    manualHomeHref: null,
  };
}

export function applyConsentAccepted(
  state: DrFlitChatState,
  status: DrFlitConsentStatus,
  supportDraft: DrFlitSupportCaseDraft,
): DrFlitChatState {
  const pending = state.pendingConsent;
  const base: DrFlitChatState = { ...state, consent: status, pendingConsent: null, consentError: null };
  if (pending?.kind === "chat") return applyChatSend(base, pending.text);
  if (pending?.kind === "support") return applyOpenSupportCase(base, supportDraft);
  if (pending?.kind === "submit" && base.supportDraft)
    return { ...base, phase: "submitting_support_case", isTyping: true, supportError: null };
  return { ...base, phase: "idle", ...idleMenuFlags() };
}

export function applyConsentError(state: DrFlitChatState, message: string): DrFlitChatState {
  return { ...state, consentError: message };
}

/**
 * AC2 — «Ahora no»: no se envía nada a terceros y el menú sin IA sigue disponible. La próxima vez que
 * escriba texto libre o abra un caso se vuelve a pedir. Solo nombra las opciones que esta app ofrece.
 */
export function applyConsentDeclined(state: DrFlitChatState, options: DrFlitConversationOptions = {}): DrFlitChatState {
  const opciones = [
    ...((options.hasGestion ?? true) ? ["**Gestión**"] : []),
    "**Necesito ayuda**",
    ...((options.manual === undefined || options.manual?.normativa) ? ["**Normativa**"] : []),
  ];
  const lista = opciones.length > 1 ? `${opciones.slice(0, -1).join(", ")} y ${opciones.at(-1)}` : opciones[0];
  return {
    ...state,
    ...clearActionState(),
    messages: [
      ...state.messages,
      botMessage(`Entendido. Sin tu autorización no uso el asistente con IA ni radico casos. Puedes seguir usando ${lista}.`),
    ],
    phase: "idle",
    showBackToSearch: false,
    ...idleMenuFlags(),
    pendingConsent: null,
    consentError: null,
  };
}
