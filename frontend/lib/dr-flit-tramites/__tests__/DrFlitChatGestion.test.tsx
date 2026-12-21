import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";

import { TramitesDrFlit } from "@/components/dr-flit/TramitesDrFlit";
import { clearDrFlitSession } from "@flit/dr-flit/session-store";

vi.mock("../search", async () => {
  const actual = await vi.importActual<typeof import("../search")>("../search");
  return { ...actual, searchTramites: vi.fn(), searchValidaciones: vi.fn() };
});

import { searchTramites } from "../search";

/**
 * HU #12927 — en Trámites, el motor sugiere una búsqueda y corre la capacidad de siempre. La API de DR. FLIT se
 * simula en `fetch` (consentimiento aceptado; `/session` en 404 → `turnos`).
 */
const api = vi.hoisted(() => ({ chatReply: null as unknown, chatCalls: 0 }));

function fakeFetch(input: RequestInfo | URL): Promise<Response> {
  const url = typeof input === "string" ? input : input instanceof URL ? input.href : input.url;
  const json = (body: unknown, status = 200) => Promise.resolve(new Response(JSON.stringify(body), { status }));
  if (url.endsWith("/api/v1/dr-flit/consent")) return json({ version: "2026-09-25", accepted: true });
  if (url.endsWith("/api/v1/dr-flit/chat")) {
    api.chatCalls += 1;
    return json(api.chatReply);
  }
  return json({ error: "No encontrado" }, 404);
}

function response(overrides: Record<string, unknown>) {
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

async function abrir(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getByRole("button", { name: "Abrir DR. FLIT" }));
  await screen.findByRole("dialog", { name: /DR\. FLIT/ });
}

describe("HU #12927 — gestión en el panel", () => {
  beforeEach(() => {
    vi.stubGlobal("open", vi.fn());
    vi.stubGlobal("fetch", vi.fn(fakeFetch));
    api.chatReply = null;
    api.chatCalls = 0;
    vi.mocked(searchTramites).mockReset();
    clearDrFlitSession();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    clearDrFlitSession();
  });

  it("AC1 — el LLM sugiere placa, el usuario escribe la placa y corre la búsqueda de siempre", async () => {
    api.chatReply = response({ suggestGestionIntent: "placa", reply: "Te llevo a buscar por placa." });
    vi.mocked(searchTramites).mockResolvedValue({ items: [], total: 0 });
    const user = userEvent.setup();
    render(<TramitesDrFlit displayName="Ana" email={null} />);
    await abrir(user);

    await user.type(screen.getByRole("textbox"), "quiero ver los trámites de una placa{enter}");
    expect(await screen.findByText("Te llevo a buscar por placa.")).toBeInTheDocument();
    await user.type(screen.getByRole("textbox"), "ABC123{enter}");

    await waitFor(() => expect(searchTramites).toHaveBeenCalledWith("placa", "ABC123", expect.anything()));
    expect(api.chatCalls).toBe(1);
  });

  it("AC2 — sin sugerencia aparece el menú de Gestión", async () => {
    api.chatReply = response({ suggestGestionIntent: null });
    const user = userEvent.setup();
    render(<TramitesDrFlit displayName="Ana" email={null} />);
    await abrir(user);

    await user.type(screen.getByRole("textbox"), "necesito buscar algo{enter}");

    expect(await screen.findByText("Te llevo a la búsqueda.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Buscar por placa/i })).toBeInTheDocument();
  });
});
