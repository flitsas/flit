"use client";

/**
 * Estado y efectos del chat de DR. FLIT. Vive en el chunk diferido del panel (Épica #14791): nada de esto
 * se descarga hasta que el usuario abre el asistente (o pasa el puntero por el botón).
 */
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  acceptDrFlitConsent,
  createSupportCase,
  getDrFlitConsent,
  isConsentRequiredError,
  uploadSupportAttachment,
} from "./api";
import type { DrFlitChatResponse, DrFlitConsentStatus, DrFlitSupportCaseDraft } from "./chat-types";
import { DR_FLIT_CHAT_ENABLED, type DrFlitHelpOptionId } from "./copy";
import type { DrFlitCapability, DrFlitIdentity, DrFlitManualProvider } from "./contracts";
import {
  applyBackToSearch,
  applyCancelSupportCase,
  applyCapabilitySuccess,
  applyChatDegraded,
  applyChatRateLimited,
  applyChatSuccess,
  applyConsentAccepted,
  applyConsentDeclined,
  applyConsentError,
  applyConsentStatus,
  applyContinueSupportCase,
  applyEditSupportCase,
  applyOpenSupportCase,
  applyRequestConsent,
  applySearchFailure,
  applySelectBranch,
  applySelectCapability,
  applySelectHelpOption,
  applySubmitSupportCase,
  applySupportCaseCreated,
  applySupportCaseError,
  applyUpdateSupportDraft,
  applyUserText,
  buildChatHistory,
  createInitialState,
  hasConsent,
  restoreChatState,
  type DrFlitChatState,
} from "./conversation";
import type { DrFlitHelpResult } from "./help-types";
import { DrFlitHttpError, type DrFlitHttpClient } from "./http";
import { isManualPort, loadManualOnce, type DrFlitGestionCapability, type DrFlitManualRuntime } from "./ports";
import { clearDrFlitSession, readDrFlitSession, saveDrFlitSession } from "./session-store";
import { createSupportDraft, toSupportCaseRequest } from "./support-case";
import { createTurnosTransport, resolveDrFlitSession } from "./transport";

/** HU #12931 — estado del consentimiento a partir de un 428 (trae la versión vigente) o del previo. */
function consentFromError(err: unknown, prev: DrFlitChatState): DrFlitConsentStatus {
  const version = err instanceof DrFlitHttpError ? (err.body as { version?: string } | null)?.version : undefined;
  return { version: version ?? prev.consent?.version ?? "", accepted: false };
}

function errorMessage(err: unknown): string {
  if (err instanceof Error && err.message) return err.message;
  return "Error de red o permisos. Intenta de nuevo.";
}

function refToHelp(ref: { slug: string; title: string; href: string }): DrFlitHelpResult {
  return { slug: ref.slug, title: ref.title, href: ref.href, audience: "", summary: "" };
}

/** Todas las capacidades registradas, con las de sus ramas: es lo que se anuncia a `/dr-flit/session`. */
function collectCapabilities(capabilities: readonly DrFlitGestionCapability[]): DrFlitCapability[] {
  const all: DrFlitCapability[] = [];
  for (const c of capabilities) {
    all.push(c);
    for (const b of c.branches?.options ?? []) all.push(b.capability);
  }
  return all;
}

/** Deja solo lo que la sesión habilitó; una capacidad con ramas sin ninguna rama habilitada desaparece. */
function filterEnabled(
  capabilities: readonly DrFlitGestionCapability[],
  enabled: ReadonlySet<string> | null,
): DrFlitGestionCapability[] {
  if (!enabled) return [...capabilities];
  const out: DrFlitGestionCapability[] = [];
  for (const c of capabilities) {
    if (!enabled.has(c.id)) continue;
    if (!c.branches) {
      out.push(c);
      continue;
    }
    const options = c.branches.options.filter((b) => enabled.has(b.capability.id));
    if (options.length > 0) out.push({ ...c, branches: { ...c.branches, options } });
  }
  return out;
}

export interface UseDrFlitChatOptions {
  identity: DrFlitIdentity;
  http: DrFlitHttpClient;
  capabilities?: readonly DrFlitGestionCapability[];
  manual?: DrFlitManualProvider | null;
  routeScope?: string;
  open: boolean;
  navigate(href: string): void;
  /** Módulo afectado del caso de soporte según la ruta (cada producto conoce los suyos). */
  resolveAffectedModule?: (routeScope: string | undefined) => string | null;
}

export function useDrFlitChat(options: UseDrFlitChatOptions) {
  const { identity, http, open, routeScope } = options;
  const registered = options.capabilities ?? [];
  // Sin manual la ayuda no promete documentación: lleva a preguntar o a registrar un caso.
  const hasManual = Boolean(options.manual);

  // Épica #14791 (Feature C) — sesión de asistente: modo y capacidades habilitadas. Mientras responde (o si
  // el backend aún no tiene la ruta) valen todas las registradas, como antes de la épica.
  const [enabledIds, setEnabledIds] = useState<ReadonlySet<string> | null>(null);
  const allIds = useMemo(() => collectCapabilities(registered).map((c) => c.id), [registered]);
  const allIdsKey = allIds.join("|");
  useEffect(() => {
    const controller = new AbortController();
    void resolveDrFlitSession(http, { product: identity.product, capabilities: allIds }, controller.signal).then((s) => {
      if (!controller.signal.aborted) setEnabledIds(new Set(s.capabilities));
    });
    return () => controller.abort();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [http, identity.product, allIdsKey]);

  const capabilities = useMemo(() => filterEnabled(registered, enabledIds), [registered, enabledIds]);
  const hasGestion = capabilities.length > 0;
  const registry = useMemo(() => {
    const map = new Map<string, DrFlitGestionCapability>();
    for (const c of collectCapabilities(capabilities)) map.set(c.id, c as DrFlitGestionCapability);
    return map;
  }, [capabilities]);

  // Manual diferido: el catálogo de la app llega en su propio chunk al montar el panel.
  const [manual, setManual] = useState<DrFlitManualRuntime | null>(null);
  const manualRef = useRef<DrFlitManualRuntime | null>(null);
  manualRef.current = manual;
  useEffect(() => {
    const provider = options.manual;
    if (!isManualPort(provider)) return;
    let cancelled = false;
    loadManualOnce(provider)
      .then((runtime) => {
        if (!cancelled) setManual(runtime);
      })
      .catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [options.manual]);

  const transport = useRef(createTurnosTransport(http, { routeScope: () => routeScopeRef.current }));
  const routeScopeRef = useRef(routeScope);
  routeScopeRef.current = routeScope;

  const displayName = identity.displayName;
  const [consentBusy, setConsentBusy] = useState(false);
  const [state, setState] = useState<DrFlitChatState>(
    () => restoreChatState(readDrFlitSession()?.state) ?? createInitialState(displayName, { hasGestion: registered.length > 0 }),
  );
  const stateRef = useRef(state);
  useEffect(() => {
    stateRef.current = state;
  }, [state]);

  const closeButtonRef = useRef<HTMLButtonElement>(null);
  const panelRef = useRef<HTMLDivElement>(null);
  const inputRef = useRef<HTMLInputElement>(null);
  const searchGen = useRef(0);
  const runAbort = useRef<AbortController | null>(null);

  useEffect(() => {
    saveDrFlitSession({ open, state });
  }, [open, state]);

  /** HU #12931 — al abrir el panel se consulta si el usuario ya aceptó la versión vigente. */
  useEffect(() => {
    if (!open || state.consent) return;
    let cancelled = false;
    getDrFlitConsent(http)
      .then((status) => {
        if (!cancelled) setState((prev) => applyConsentStatus(prev, status));
      })
      .catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [open, state.consent, http]);

  /** Al abrir (siempre por gesto: tras un remount el panel arranca cerrado) el foco va a la X. */
  useEffect(() => {
    if (!open) return;
    const t = window.setTimeout(() => closeButtonRef.current?.focus(), 0);
    return () => window.clearTimeout(t);
  }, [open]);

  const cancelRun = useCallback(() => {
    searchGen.current += 1;
    runAbort.current?.abort();
    runAbort.current = null;
  }, []);

  /** Ejecuta la capacidad cuando el estado entra en `loading`. */
  useEffect(() => {
    if (state.phase !== "loading" || !state.runCapability) return;
    const gen = ++searchGen.current;
    const capability = registry.get(state.runCapability);
    const owner = (state.pendingCapability && registry.get(state.pendingCapability)) || capability;
    const values = state.pendingValues;
    if (!capability || !owner) {
      setState((prev) => applySearchFailure(prev, "Esta consulta no está disponible."));
      return;
    }
    const controller = new AbortController();
    runAbort.current = controller;
    void (async () => {
      try {
        const result = await capability.run(values, controller.signal);
        if (gen !== searchGen.current) return;
        // El mensaje lo arma la capacidad que corrió (la rama sabe describir su resultado).
        setState((prev) => applyCapabilitySuccess(prev, capability as DrFlitGestionCapability, result));
      } catch (err) {
        if (gen !== searchGen.current || controller.signal.aborted) return;
        setState((prev) => applySearchFailure(prev, errorMessage(err)));
      }
    })();
    // Solo la entrada a `loading` dispara la consulta: relanzarla duplicaría resultados.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [state.phase, state.runCapability]);

  /** Resultados del manual para la respuesta rápida (manual cargado o proveedor asíncrono). */
  const searchManual = useCallback(
    async (text: string): Promise<DrFlitHelpResult[]> => {
      if (manualRef.current) return manualRef.current.search(text, 5);
      const provider = options.manual;
      if (!provider) return [];
      try {
        return (await provider.search(text, 5)).map(refToHelp);
      } catch {
        return [];
      }
    },
    [options.manual],
  );

  /** HU #12929 — borrador del caso prellenado con lo que la plataforma ya sabe del usuario. */
  const newSupportDraft = useCallback(
    () =>
      createSupportDraft(
        { name: identity.displayName, email: identity.email, company: identity.tenantName },
        options.resolveAffectedModule?.(routeScopeRef.current) ?? null,
      ),
    [identity.displayName, identity.email, identity.tenantName, options.resolveAffectedModule],
  );

  /**
   * HU #12926 — texto libre al «cerebro» por el transporte de la sesión. Cualquier respuesta que no sea
   * `ok` (o un error) cae al buscador del manual: el chat nunca se queda sin responder.
   */
  useEffect(() => {
    if (state.phase !== "chat_loading") return;
    const gen = ++searchGen.current;
    const message = state.queryValue ?? "";
    const history = buildChatHistory(state);

    void (async () => {
      let response: DrFlitChatResponse | null = null;
      let failure: unknown = null;
      try {
        response = (await transport.current.send(message, history)) as DrFlitChatResponse;
      } catch (err) {
        failure = err;
      }
      if (gen !== searchGen.current) return;
      if (response?.status === "ok") {
        const ok = response;
        setState((prev) =>
          applyChatSuccess(prev, ok, {
            supportDraft: ok.intent === "soporte" ? newSupportDraft() : null,
            capabilities,
            manual: manualRef.current,
            hasManual,
            hasGestion,
          }),
        );
        return;
      }
      if (response?.status === "rate_limited") {
        const limited = response;
        setState((prev) => applyChatRateLimited(prev, limited));
        return;
      }
      // HU #12931 — el backend exige el consentimiento: se pide y el mensaje se envía al aceptar.
      if (failure && isConsentRequiredError(failure)) {
        setState((prev) =>
          applyRequestConsent({ ...prev, consent: consentFromError(failure, prev) }, { kind: "chat", text: message }),
        );
        return;
      }
      const results = await searchManual(message);
      if (gen !== searchGen.current) return;
      const usage = response?.usage;
      setState((prev) =>
        applyChatDegraded(prev, results, { manual: manualRef.current, hasManual, ...(usage ? { usage } : {}) }),
      );
    })();
    // Solo la entrada a chat_loading dispara la llamada; el resto del estado se lee en ese momento.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [state.phase, state.queryValue]);

  /** HU #12930 — la radicación ocurre SOLO al entrar en `submitting_support_case` (clic explícito). */
  useEffect(() => {
    if (state.phase !== "submitting_support_case" || !state.supportDraft) return;
    const request = toSupportCaseRequest(state.supportDraft);
    let cancelled = false;
    void (async () => {
      try {
        const created = await createSupportCase(http, request);
        if (!cancelled) setState((prev) => applySupportCaseCreated(prev, created));
      } catch (err) {
        if (cancelled) return;
        setState((prev) =>
          isConsentRequiredError(err)
            ? applyRequestConsent({ ...prev, consent: consentFromError(err, prev) }, { kind: "submit" })
            : applySupportCaseError(prev, errorMessage(err)),
        );
      }
    })();
    return () => {
      cancelled = true;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [state.phase]);

  const submitSupportCase = useCallback(() => {
    setState((prev) => (hasConsent(prev) ? applySubmitSupportCase(prev) : applyRequestConsent(prev, { kind: "submit" })));
  }, []);

  const editSupportCase = useCallback(() => setState((prev) => applyEditSupportCase(prev)), []);

  const openSupportCase = useCallback(() => {
    // HU #12931 — el caso envía datos a soporte: sin consentimiento, primero se pide.
    setState((prev) =>
      hasConsent(prev) ? applyOpenSupportCase(prev, newSupportDraft()) : applyRequestConsent(prev, { kind: "support" }),
    );
  }, [newSupportDraft]);

  /** HU #12931 — registra la aceptación de la versión vigente y continúa lo pendiente. */
  const acceptConsent = useCallback(async () => {
    setConsentBusy(true);
    try {
      const version = stateRef.current.consent?.version || (await getDrFlitConsent(http)).version;
      const status = await acceptDrFlitConsent(http, version);
      setState((prev) => applyConsentAccepted(prev, status, newSupportDraft()));
    } catch (err) {
      const current =
        err instanceof DrFlitHttpError && err.status === 409 ? (err.body as { version?: string } | null)?.version : null;
      setState((prev) =>
        current
          ? applyConsentError(
              applyConsentStatus(prev, { version: current, accepted: false }),
              "El texto se actualizó. Léelo de nuevo antes de aceptar.",
            )
          : applyConsentError(prev, errorMessage(err)),
      );
    } finally {
      setConsentBusy(false);
    }
  }, [http, newSupportDraft]);

  const declineConsent = useCallback(() => {
    setState((prev) => applyConsentDeclined(prev, { hasGestion, manual: manualRef.current ?? (options.manual ? undefined : null) }));
  }, [hasGestion, options.manual]);

  const updateSupportDraft = useCallback((draft: DrFlitSupportCaseDraft) => {
    setState((prev) => applyUpdateSupportDraft(prev, draft));
  }, []);

  const continueSupportCase = useCallback(() => setState((prev) => applyContinueSupportCase(prev)), []);

  const cancelSupportCase = useCallback(() => {
    setState((prev) => applyCancelSupportCase(prev, { hasGestion }));
  }, [hasGestion]);

  /** Sube un adjunto y guarda solo su id en el borrador. Devuelve el motivo si falló. */
  const attachSupportFile = useCallback(
    async (file: File): Promise<string | null> => {
      try {
        const uploaded = await uploadSupportAttachment(http, file);
        setState((prev) =>
          prev.supportDraft
            ? applyUpdateSupportDraft(prev, { ...prev.supportDraft, attachments: [...prev.supportDraft.attachments, uploaded] })
            : prev,
        );
        return null;
      } catch (err) {
        return errorMessage(err);
      }
    },
    [http],
  );

  /** El manual cargado; si la app lo da en diferido y aún no llegó, se espera (una sola carga). */
  const ensureManual = useCallback(async (): Promise<DrFlitManualRuntime | null> => {
    if (manualRef.current) return manualRef.current;
    const provider = options.manual;
    if (!isManualPort(provider)) return null;
    try {
      const runtime = await loadManualOnce(provider);
      manualRef.current = runtime;
      setManual(runtime);
      return runtime;
    } catch {
      return null;
    }
  }, [options.manual]);

  const selectHelpOption = useCallback(
    (optionId: DrFlitHelpOptionId) => {
      const apply = (runtime: DrFlitManualRuntime | null) => {
        // HU-G — artículo del módulo actual, si el manual lo tiene para el perfil.
        const contextArticle = runtime?.contextArticle?.(routeScopeRef.current) ?? null;
        setState((prev) => applySelectHelpOption(prev, optionId, { contextArticle, manual: runtime, hasManual }) ?? prev);
        queueMicrotask(() => inputRef.current?.focus());
      };
      // Soporte no usa el manual; las demás opciones esperan al manual si aún no llegó.
      if (manualRef.current || optionId === "soporte" || !isManualPort(options.manual)) apply(manualRef.current);
      else void ensureManual().then(apply);
    },
    [ensureManual, options.manual, hasManual],
  );

  /** Opción «Normativa» del menú: del manual cargado o, mientras llega, de lo que el puerto declara. */
  const menuNormativa =
    manual?.normativa ?? (isManualPort(options.manual) ? (options.manual.menu?.normativa ?? null) : null);

  const selectCapability = useCallback(
    (capabilityId: string) => {
      setState((prev) => applySelectCapability(prev, registry.get(capabilityId))?.next ?? prev);
      queueMicrotask(() => inputRef.current?.focus());
    },
    [registry],
  );

  const selectBranch = useCallback(
    (branchId: string) => {
      setState((prev) => {
        const owner = prev.pendingCapability ? registry.get(prev.pendingCapability) : null;
        return applySelectBranch(prev, owner?.branches?.options.find((b) => b.id === branchId));
      });
    },
    [registry],
  );

  const backToSearch = useCallback(() => {
    cancelRun();
    setState((prev) => applyBackToSearch(prev, { hasGestion }));
  }, [cancelRun, hasGestion]);

  const sendText = useCallback(
    (text: string) => {
      // HU #12931 AC2 — escribir cuenta como haber visto el aviso: no bloquea ni se repite.
      setState((prev) =>
        applyUserText(prev, text, {
          chatEnabled: DR_FLIT_CHAT_ENABLED,
          requireConsent: !hasConsent(prev),
          pendingCapability: prev.pendingCapability ? registry.get(prev.pendingCapability) : null,
          manual: manualRef.current,
          hasManual,
          hasGestion,
        }),
      );
    },
    [registry, hasGestion, hasManual],
  );

  const endChat = useCallback(() => {
    cancelRun();
    clearDrFlitSession();
    setState(createInitialState(displayName, { hasGestion }));
    queueMicrotask(() => closeButtonRef.current?.focus());
  }, [cancelRun, displayName, hasGestion]);

  return {
    state,
    capabilities,
    hasGestion,
    manual,
    menuNormativa,
    hasManual,
    registry,
    selectCapability,
    selectBranch,
    selectHelpOption,
    backToSearch,
    sendText,
    endChat,
    navigate: options.navigate,
    openSupportCase,
    updateSupportDraft,
    continueSupportCase,
    cancelSupportCase,
    attachSupportFile,
    submitSupportCase,
    editSupportCase,
    acceptConsent,
    declineConsent,
    consentBusy,
    closeButtonRef,
    panelRef,
    inputRef,
  };
}
