import { beforeEach, describe, expect, it } from "vitest";

import {
  applyChatSuccess,
  applyUserText,
  createInitialState,
  isComposerEnabled,
  resetMessageIdSeq,
} from "../conversation";
import type { DrFlitChatResponse } from "../chat-types";
import { byKey, fakeCapabilities } from "./fixtures";

/**
 * HU #12927 — intención «gestión» enrutada a la capacidad sugerida (o al menú) y manejo de «no claro».
 * Épica #14791: la sugerencia del motor (`suggestGestionIntent`) se busca entre las capacidades vigentes.
 */
const capabilities = fakeCapabilities();

function response(overrides: Partial<DrFlitChatResponse>): DrFlitChatResponse {
  return {
    status: "ok",
    intent: "gestion",
    reply: "Te llevo a la búsqueda.",
    citations: [],
    suggestGestionIntent: null,
    usage: { messagesUsedToday: 2, dailyLimit: 30 },
    ...overrides,
  };
}

const loading = () => applyUserText(createInitialState("Ana"), "búscame el trámite de la placa ABC123", { chatEnabled: true });

describe("HU #12927 — gestión y no claro (máquina de estados)", () => {
  beforeEach(() => resetMessageIdSeq());

  it("AC1 — gestión con sugerencia: pide el valor de ese tipo de búsqueda, como el menú", () => {
    const next = applyChatSuccess(loading(), response({ suggestGestionIntent: "placa" }), { capabilities });

    expect(next.phase).toBe("awaiting_value");
    expect(next.pendingCapability).toBe(byKey(capabilities, "placa").id);
    expect(next.session).toBe("gestion");
    expect(next.messages.slice(-2).map((m) => m.role)).toEqual(["bot", "bot"]);
    expect(next.messages.at(-2)?.text).toBe("Te llevo a la búsqueda.");
    expect(next.messages.at(-1)?.text).toMatch(/placa/i);
    // No se simula un clic del usuario en «Buscar por placa».
    expect(next.messages.some((m) => m.role === "user" && /Buscar por placa/i.test(m.text))).toBe(false);
    expect(isComposerEnabled(next)).toBe(true);
    expect(next.chatUsage).toEqual({ messagesUsedToday: 2, dailyLimit: 30 });
  });

  it.each(["vin", "tramite", "cliente"] as const)("AC1 — gestión con sugerencia %s", (target) => {
    const next = applyChatSuccess(loading(), response({ suggestGestionIntent: target }), { capabilities });

    expect(next.phase).toBe("awaiting_value");
    expect(next.pendingCapability).toBe(byKey(capabilities, target).id);
  });

  it("AC2 — gestión sin sugerencia: menú de Gestión para elegir, sin error", () => {
    const next = applyChatSuccess(loading(), response({ suggestGestionIntent: null }), { capabilities });

    expect(next.phase).toBe("idle");
    expect(next.session).toBe("gestion");
    expect(next.showSessionMenu).toBe(true);
    expect(next.pendingCapability).toBeNull();
    expect(next.messages.at(-1)?.text).toBe("Te llevo a la búsqueda.");
  });

  it("AC3 — no claro: muestra la pregunta de seguimiento y permite seguir escribiendo al LLM", () => {
    const next = applyChatSuccess(
      loading(),
      response({ intent: "no_claro", reply: "¿Quieres buscar un trámite o saber cómo crearlo?" }),
    );

    expect(next.messages.at(-1)).toMatchObject({ role: "bot", text: "¿Quieres buscar un trámite o saber cómo crearlo?" });
    expect(next.helpResults).toBeNull();
    expect(isComposerEnabled(next)).toBe(true);
    expect(applyUserText(next, "buscarlo", { chatEnabled: true }).phase).toBe("chat_loading");
  });

  it("soporte: muestra los canales de soporte con el reply del LLM", () => {
    const next = applyChatSuccess(loading(), response({ intent: "soporte", reply: "Lamento el error, te ayudo." }));

    expect(next.phase).toBe("showing_support");
    expect(next.showSupportInfo).toBe(true);
    expect(next.messages.at(-1)?.text).toBe("Lamento el error, te ayudo.");
  });
});

describe("Épica #14791 — sugerencia sin capacidad", () => {
  beforeEach(() => resetMessageIdSeq());

  it("la sugerencia de una búsqueda que la app no registró deja el menú, sin error", () => {
    const next = applyChatSuccess(loading(), response({ suggestGestionIntent: "placa" }), { capabilities: [] });
    expect(next.phase).toBe("idle");
    expect(next.pendingCapability).toBeNull();
    expect(next.showSessionMenu).toBe(true);
  });
});
