import { beforeEach, describe, expect, it } from "vitest";

import {
  applyBackToSearch,
  applyCapabilitySuccess,
  applySelectBranch,
  applySelectCapability,
  applySelectHelpOption,
  applyUserText,
  createInitialState,
  hasActiveConversation,
  isComposerEnabled,
  resetMessageIdSeq,
  restoreChatState,
} from "../conversation";
import { buildFreeTextHint, buildGreeting, buildValuePrompt, DR_FLIT_DEFAULT_HELP_PROMPT } from "../copy";
import { ARTICLES, byKey, clienteTramites, clienteValidaciones, fakeCapabilities, fakeManualRuntime } from "./fixtures";

const caps = fakeCapabilities();
const placa = byKey(caps, "placa");
const vin = byKey(caps, "vin");
const tramite = byKey(caps, "tramite");
const cliente = byKey(caps, "cliente");
const manual = fakeManualRuntime();

describe("copy", () => {
  it("arma saludo", () => {
    expect(buildGreeting("Juan")).toContain("Hola Juan");
    // Un correo no es un nombre: se saluda sin él.
    expect(buildGreeting("demo@flit.local")).toMatch(/^Hola 👋/);
    // Con el chat con IA se invita a escribir; sin él, solo el menú.
    expect(buildGreeting("Juan", true)).toContain("Escríbeme tu duda con tus palabras");
    expect(buildGreeting("Juan", false)).not.toContain("Escríbeme");
  });

  it("Épica #14791 — sin capacidades el saludo no nombra Gestión", () => {
    expect(buildGreeting("Juan", true, true)).toContain("**Gestión**");
    expect(buildGreeting("Juan", true, false)).not.toContain("Gestión");
    expect(buildGreeting("Juan", false, false)).not.toContain("Gestión");
  });
});

describe("conversation", () => {
  beforeEach(() => {
    resetMessageIdSeq();
  });

  it("inicia con menú de sesiones Gestión y Ayuda", () => {
    const state = createInitialState("Ana");
    expect(state.messages[0].text).toBe(buildGreeting("Ana"));
    expect(state.phase).toBe("idle");
    expect(state.showSessionMenu).toBe(true);
  });

  it("al elegir una capacidad pide el valor", () => {
    const next = applySelectCapability(createInitialState(), placa)!.next;
    expect(next.phase).toBe("awaiting_value");
    expect(next.messages.at(-2)?.text).toBe("Buscar por placa");
    expect(next.messages.at(-1)?.text).toBe(buildValuePrompt("placa"));
    expect(next.showSessionMenu).toBe(false);
    expect(next.pendingCapability).toBe(placa.id);
  });

  it("una capacidad con pregunta propia la usa (radicado, no GUID)", () => {
    const next = applySelectCapability(createInitialState(), tramite)!.next;
    expect(next.messages.at(-1)?.text).toMatch(/radicado/i);
  });

  it("placa/VIN/trámite pasan a loading al enviar valor", () => {
    const awaiting = applySelectCapability(createInitialState(), vin)!.next;
    const next = applyUserText(awaiting, "1HGCM82633A004352", { pendingCapability: vin });
    expect(next.phase).toBe("loading");
    expect(next.isTyping).toBe(true);
    expect(next.queryValue).toBe("1HGCM82633A004352");
    expect(next.runCapability).toBe(vin.id);
    expect(next.pendingValues).toEqual({ vin: "1HGCM82633A004352" });
  });

  it("cliente pregunta la rama sin ejecutar nada aún", () => {
    const awaiting = applySelectCapability(createInitialState(), cliente)!.next;
    const next = applyUserText(awaiting, "900123456", { pendingCapability: cliente });
    expect(next.phase).toBe("awaiting_branch");
    expect(next.showBranches).toBe(true);
    expect(next.runCapability).toBeNull();
    expect(next.messages.at(-1)?.text).toBe("¿Qué deseas consultar para **900123456**?");
  });

  it("la rama elegida entra en loading con su propia capacidad", () => {
    const awaiting = applySelectCapability(createInitialState(), cliente)!.next;
    const branched = applyUserText(awaiting, "CLIENTE-1", { pendingCapability: cliente });
    const next = applySelectBranch(branched, cliente.branches!.options[0]);
    expect(next.phase).toBe("loading");
    expect(next.runCapability).toBe(clienteTramites.id);
    expect(next.messages.at(-1)?.text).toBe("Ver trámites");
    expect(next.pendingValues).toEqual({ cliente: "CLIENTE-1" });
  });

  it("éxito de la capacidad: mensaje de la capacidad, resultado guardado y volver al menú", () => {
    const awaiting = applySelectCapability(createInitialState(), placa)!.next;
    const loading = applyUserText(awaiting, "ABC123", { pendingCapability: placa });
    const next = applyCapabilitySuccess(loading, placa, [{ radicado: "R-1", href: "/t/1" }]);
    expect(next.phase).toBe("showing_result");
    expect(next.capabilityResult).toEqual({ capabilityId: placa.id, values: { placa: "ABC123" }, result: [{ radicado: "R-1", href: "/t/1" }] });
    expect(next.messages.at(-1)?.text).toContain("`ABC123`");
    expect(next.showBackToSearch).toBe(true);
    expect(next.isTyping).toBe(false);
    expect(hasActiveConversation(next)).toBe(true);

    const back = applyBackToSearch(next);
    expect(back.capabilityResult).toBeNull();
    expect(back.phase).toBe("idle");
    expect(back.showSessionMenu).toBe(true);
  });

  it("éxito de la rama de validaciones", () => {
    const awaiting = applySelectCapability(createInitialState(), cliente)!.next;
    const branched = applyUserText(awaiting, "900", { pendingCapability: cliente });
    const loading = applySelectBranch(branched, cliente.branches!.options[1]);
    const next = applyCapabilitySuccess(loading, clienteValidaciones, [{ radicado: "V-1", href: "/v" }]);
    expect(next.phase).toBe("showing_result");
    expect(next.capabilityResult?.capabilityId).toBe(clienteValidaciones.id);
  });

  it("texto libre sin capacidad muestra el aviso unificado", () => {
    const next = applyUserText(createInitialState(), "hola");
    expect(next.messages.at(-1)?.text).toBe(buildFreeTextHint());
    expect(next.messages.at(-1)?.text).toBe("Elige una opción de Gestión o Ayuda.");
    expect(next.showSessionMenu).toBe(true);
    // Sin Gestión, el aviso no la nombra.
    expect(applyUserText(createInitialState(), "hola", { hasGestion: false }).messages.at(-1)?.text).toBe(
      "Elige una opción de Ayuda.",
    );
  });

  it("Necesito ayuda (chat apagado) muestra artículos del manual", () => {
    const awaiting = applySelectHelpOption(createInitialState(), "necesito-ayuda", { manual })!;
    expect(awaiting.phase).toBe("awaiting_help_query");
    expect(awaiting.messages.at(-1)?.text).toBe(manual.helpPrompt);
    const next = applyUserText(awaiting, "cómo crear un trámite", { manual });
    expect(next.phase).toBe("showing_help");
    expect(next.helpResults?.[0]?.slug).toBe("gestor/crear-tramite");
    expect(next.showBackToSearch).toBe(true);
  });

  it("Necesito ayuda sin coincidencias ofrece el Centro de Ayuda; sin manual, la pregunta genérica", () => {
    const awaiting = applySelectHelpOption(createInitialState(), "necesito-ayuda", { manual })!;
    const next = applyUserText(awaiting, "xyzzy-no-existe-12345", { manual });
    expect(next.helpResults).toEqual([]);
    expect(next.manualHomeHref).toBe("/manual");

    const sinManual = applySelectHelpOption(createInitialState(), "necesito-ayuda")!;
    expect(sinManual.messages.at(-1)?.text).toBe(DR_FLIT_DEFAULT_HELP_PROMPT);
    expect(applyUserText(sinManual, "algo").manualHomeHref).toBeNull();
  });

  it("HU-G — el artículo de contexto se ofrece como primer chip", () => {
    const next = applySelectHelpOption(createInitialState(), "necesito-ayuda", { contextArticle: ARTICLES[0], manual })!;
    expect(next.helpResults).toEqual([ARTICLES[0]]);
    expect(next.messages.at(-1)?.text).toContain(ARTICLES[0].title);
    expect(isComposerEnabled(next)).toBe(true);
  });

  it("Normativa sale del manual; sin ella no hay opción", () => {
    const next = applySelectHelpOption(createInitialState(), "normativa", { manual })!;
    expect(next.phase).toBe("showing_help");
    expect(next.helpResults).toEqual([ARTICLES[2]]);
    expect(next.messages.at(-1)?.text).toBe(manual.normativa!.intro);
    expect(applySelectHelpOption(createInitialState(), "normativa")).toBeNull();
  });

  it("Soporte muestra panel de canales y regresar restaura el menú", () => {
    const support = applySelectHelpOption(createInitialState(), "soporte")!;
    expect(support.phase).toBe("showing_support");
    expect(support.showSupportInfo).toBe(true);
    const back = applyBackToSearch(support);
    expect(back.showSessionMenu).toBe(true);
    expect(back.showSupportInfo).toBe(false);
    expect(back.messages.at(-1)?.text).toBe("Listo. Elige otra opción de Gestión o Ayuda.");
  });

  it("hasActiveConversation distingue menú inicial de consulta en curso", () => {
    const idle = createInitialState("Juan");
    expect(hasActiveConversation(idle)).toBe(false);
    const awaiting = applySelectCapability(idle, placa)!.next;
    expect(hasActiveConversation(awaiting)).toBe(true);
    expect(hasActiveConversation(applyBackToSearch(awaiting))).toBe(false);
  });

  it("restaura la conversación guardada tal cual (también esperando un valor)", () => {
    const awaiting = applySelectCapability(createInitialState(), placa)!.next;
    expect(restoreChatState(JSON.parse(JSON.stringify(awaiting)))).toEqual(awaiting);
    expect(restoreChatState({ open: true })).toBeNull();
  });

  it("una conversación de la versión anterior a mitad de Gestión vuelve al menú con sus mensajes", () => {
    const legacy = {
      messages: [{ id: "dr-flit-msg-7", role: "bot", text: "Encontré 1 trámite" }],
      session: "gestion",
      phase: "showing_tramites",
      pendingIntent: null,
      tramiteResults: [{ id: "x" }],
      showSessionMenu: false,
      showBackToSearch: true,
    };
    const restored = restoreChatState(legacy)!;
    expect(restored.phase).toBe("idle");
    expect(restored.showSessionMenu).toBe(true);
    expect(restored.capabilityResult).toBeNull();
    expect(restored.messages).toHaveLength(1);
  });

  it("HU #12930 — una radicación interrumpida al recargar vuelve al resumen (radicar exige un clic)", () => {
    const base = createInitialState();
    const submitting = { ...base, phase: "submitting_support_case" as const, isTyping: true, supportDraft: null };
    const restored = restoreChatState(JSON.parse(JSON.stringify(submitting)))!;
    expect(restored.phase).toBe("confirming_support_case");
    expect(restored.isTyping).toBe(false);
  });

  it("sin manual (chat apagado): la consulta de ayuda lleva a soporte, no al Centro de Ayuda", () => {
    const awaiting = applySelectHelpOption(createInitialState(), "necesito-ayuda", { hasManual: false })!;
    expect(awaiting.showSupportInfo).toBe(true);
    const next = applyUserText(awaiting, "no me carga", { hasManual: false });
    expect(next.phase).toBe("showing_support");
    expect(next.showSupportInfo).toBe(true);
    expect(next.manualHomeHref).toBeNull();
    expect(next.helpResults).toBeNull();
    expect(next.messages.at(-1)?.text).toMatch(/registra un caso de soporte/);
  });
});
