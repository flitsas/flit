import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";

import { clearDrFlitSession } from "../session-store";
import { fakeManualRuntime, navigate, openPanel, renderAssistant, runs } from "./fixtures";

// El consentimiento ya está aceptado: aquí se prueban el montaje, el menú y la sesión de asistente.
vi.mock("../api", async (importOriginal) => ({
  ...(await importOriginal<typeof import("../api")>()),
  postDrFlitChat: vi.fn(),
  getDrFlitConsent: vi.fn().mockResolvedValue({ version: "2026-09-25", accepted: true }),
  postDrFlitSession: vi.fn(),
}));

import { postDrFlitChat, postDrFlitSession } from "../api";
import { DrFlitHttpError } from "../http";

/**
 * Épica #14791 (HU #14922 y Feature C) — el asistente genérico del paquete: botón siempre cargado, panel
 * diferido, Gestión = capacidades registradas, sesión de asistente con caída a `turnos` y Escape.
 */
describe("DrFlitAssistant (paquete)", () => {
  beforeEach(() => {
    navigate.mockReset();
    vi.mocked(postDrFlitSession).mockReset().mockRejectedValue(new DrFlitHttpError(404, "No encontrado", null));
    Object.values(runs).forEach((r) => r.mockReset().mockResolvedValue([]));
    clearDrFlitSession();
  });

  afterEach(() => clearDrFlitSession());

  it("el panel no se monta hasta abrir: solo el botón está en la página", () => {
    renderAssistant();
    expect(screen.getByRole("button", { name: "Abrir DR. FLIT" })).toBeInTheDocument();
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(postDrFlitSession).not.toHaveBeenCalled();
  });

  it("Escape cierra el panel, el foco vuelve al botón y la conversación sigue", async () => {
    renderAssistant();
    const user = await openPanel();
    await user.click(screen.getByRole("button", { name: "Buscar por placa" }));
    expect(screen.getByText("Indícame el valor de placa a consultar.")).toBeInTheDocument();

    await user.keyboard("{Escape}");

    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole("button", { name: "Abrir DR. FLIT" })).toHaveFocus());
    await openPanel(user);
    expect(screen.getByText("Indícame el valor de placa a consultar.")).toBeInTheDocument();
  });

  it("al abrir, el foco va a la X; cerrar con la X lo devuelve al botón", async () => {
    renderAssistant();
    const user = await openPanel();
    await waitFor(() => expect(screen.getByRole("button", { name: "Cerrar DR. FLIT" })).toHaveFocus());
    await user.click(screen.getByRole("button", { name: "Cerrar DR. FLIT" }));
    await waitFor(() => expect(screen.getByRole("button", { name: "Abrir DR. FLIT" })).toHaveFocus());
  });

  it("sin capacidades el menú NO ofrece Gestión (ni el saludo la nombra); Ayuda sigue", async () => {
    renderAssistant({ capabilities: [] });
    await openPanel();

    expect(screen.queryByLabelText("Gestión")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Buscar por/ })).not.toBeInTheDocument();
    expect(screen.queryByText(/Gestión/)).not.toBeInTheDocument();
    expect(screen.getByLabelText("Ayuda")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Necesito ayuda/ })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Soporte/ })).toBeInTheDocument();
  });

  it("sin manual no se ofrece Normativa", async () => {
    renderAssistant({ manual: null });
    await openPanel();
    expect(screen.getByRole("button", { name: /Necesito ayuda/ })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Normativa/ })).not.toBeInTheDocument();
  });

  it("AC4 #14926 — sin manual, «Necesito ayuda» no promete documentación ni enlaza al manual: lleva a registrar un caso", async () => {
    vi.mocked(postDrFlitChat).mockRejectedValue(new Error("Failed to fetch"));
    renderAssistant({ manual: null, capabilities: [] });
    const user = await openPanel();

    const ayuda = screen.getByRole("button", { name: /Necesito ayuda/ });
    expect(ayuda).toHaveTextContent("Pregunta tu duda o registra un caso de soporte");
    expect(ayuda).not.toHaveTextContent(/documentación/);
    await user.click(ayuda);

    expect(screen.getByText(/registra un caso de soporte y el equipo te contactará/)).toBeInTheDocument();
    expect(screen.queryByLabelText("Artículos del manual")).not.toBeInTheDocument();
    expect(screen.queryByText("Abrir Centro de Ayuda")).not.toBeInTheDocument();

    // Si el asistente no responde, tampoco cae a un manual que no existe: ofrece el caso.
    await user.type(screen.getByLabelText("Pregúntale a DR. FLIT"), "no me carga el reporte{Enter}");
    expect(await screen.findByText(/no puedo responderte con el asistente\. Si necesitas ayuda, registra un caso/)).toBeInTheDocument();
    expect(screen.queryByText(/manual/i)).not.toBeInTheDocument();
    expect(navigate).not.toHaveBeenCalled();

    await user.click(screen.getByRole("button", { name: /Generar un caso de soporte/ }));
    expect(screen.getByRole("form", { name: "Formulario del caso de soporte" })).toBeInTheDocument();
  });

  it("AC4 #14926 — sin manual, las citas del motor a /manual/... no se muestran (serían un 404) y se ofrece el caso", async () => {
    vi.mocked(postDrFlitChat).mockResolvedValue({
      status: "ok",
      intent: "duda",
      reply: "Eso se hace desde el módulo de reportes.",
      citations: [
        { slug: "1-gestor/2-crear-tramite", title: "Crear un trámite", href: "/manual/1-gestor/2-crear-tramite", sourceHref: null, primarySource: false },
        { slug: "externo/guia", title: "Guía del producto", href: "/ayuda/guia", sourceHref: null, primarySource: false },
      ],
      suggestGestionIntent: null,
      usage: { messagesUsedToday: 1, dailyLimit: 30 },
    });
    renderAssistant({ manual: null, capabilities: [] });
    const user = await openPanel();
    await user.type(screen.getByLabelText("Pregúntale a DR. FLIT"), "cómo saco un reporte{Enter}");

    expect(await screen.findByText("Eso se hace desde el módulo de reportes.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Crear un trámite/ })).not.toBeInTheDocument();
    // Lo que no es del manual se conserva.
    expect(within(screen.getByLabelText("Artículos del manual")).getByRole("button", { name: /Guía del producto/ })).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Generar un caso de soporte/ }));
    expect(screen.getByRole("form", { name: "Formulario del caso de soporte" })).toBeInTheDocument();
    expect(navigate).not.toHaveBeenCalled();
  });

  it("AC4 #14926 — sin manual, «no_claro» deja a la vista los canales y el caso, sin abrir el formulario solo", async () => {
    vi.mocked(postDrFlitChat).mockResolvedValue({
      status: "ok",
      intent: "no_claro",
      reply: "No tengo esa información. Si algo no funciona, registra un caso de soporte.",
      citations: [],
      suggestGestionIntent: null,
      usage: { messagesUsedToday: 1, dailyLimit: 30 },
    });
    renderAssistant({ manual: null, capabilities: [] });
    const user = await openPanel();
    await user.type(screen.getByLabelText("Pregúntale a DR. FLIT"), "no me sale el reporte{Enter}");

    expect(await screen.findByText(/registra un caso de soporte\./)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Generar un caso de soporte/ })).toBeInTheDocument();
    expect(screen.queryByRole("form", { name: "Formulario del caso de soporte" })).not.toBeInTheDocument();
    // Se puede seguir escribiendo.
    expect(screen.getByLabelText("Pregúntale a DR. FLIT")).toBeEnabled();
  });

  it("con manual, «no_claro» sigue siendo solo la pregunta de seguimiento (sin canales)", async () => {
    vi.mocked(postDrFlitChat).mockResolvedValue({
      status: "ok",
      intent: "no_claro",
      reply: "¿Quieres buscar un trámite o saber cómo crearlo?",
      citations: [],
      suggestGestionIntent: null,
      usage: { messagesUsedToday: 1, dailyLimit: 30 },
    });
    renderAssistant();
    const user = await openPanel();
    await user.type(screen.getByLabelText("Pregúntale a DR. FLIT"), "lo del trámite{Enter}");
    expect(await screen.findByText("¿Quieres buscar un trámite o saber cómo crearlo?")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Generar un caso de soporte/ })).not.toBeInTheDocument();
  });

  it("con manual, las citas al manual se muestran como siempre y no se fuerza el caso", async () => {
    vi.mocked(postDrFlitChat).mockResolvedValue({
      status: "ok",
      intent: "duda",
      reply: "Así se crea.",
      citations: [{ slug: "gestor/crear-tramite", title: "Crear un trámite", href: "/manual/gestor/crear-tramite", sourceHref: null, primarySource: false }],
      suggestGestionIntent: null,
      usage: { messagesUsedToday: 1, dailyLimit: 30 },
    });
    renderAssistant();
    const user = await openPanel();
    await user.type(screen.getByLabelText("Pregúntale a DR. FLIT"), "cómo creo un trámite{Enter}");
    expect(await screen.findByRole("button", { name: /Crear un trámite/ })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Generar un caso de soporte/ })).not.toBeInTheDocument();
  });

  it("manual diferido: «Normativa» está desde el primer momento y Ayuda espera al manual si aún no llegó", async () => {
    let release: (runtime: ReturnType<typeof fakeManualRuntime>) => void = () => undefined;
    const runtime = fakeManualRuntime();
    const slow = {
      load: vi.fn(() => new Promise<ReturnType<typeof fakeManualRuntime>>((resolve) => (release = resolve))),
      search: vi.fn(async () => []),
      menu: { normativa: { label: "Normativa", description: "La norma de prueba" } },
    };
    renderAssistant({ manual: slow });
    const user = await openPanel();

    // El manual no ha llegado y la opción ya está (el menú no cambia al llegar el chunk).
    expect(screen.getByRole("button", { name: /Normativa/ })).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Normativa/ }));
    expect(screen.queryByText(runtime.normativa!.intro.replace(/\*\*/g, ""))).not.toBeInTheDocument();

    release(runtime);
    expect(await screen.findByText("Resolución de prueba", { selector: "strong" })).toBeInTheDocument();
    expect(slow.load).toHaveBeenCalledTimes(1);
  });

  it("con capacidades: chips en el orden registrado y la capacidad corre con el valor escrito", async () => {
    runs.placa.mockResolvedValue([{ radicado: "R-1", href: "/tramites/1" }]);
    renderAssistant();
    const user = await openPanel();

    const gestion = screen.getByLabelText("Gestión");
    expect(within(gestion).getAllByRole("button").map((b) => b.textContent)).toEqual(["Placa", "VIN", "Trámite", "Cliente"]);

    await user.click(within(gestion).getByRole("button", { name: "Buscar por placa" }));
    await user.type(screen.getByLabelText("Pregúntale a DR. FLIT"), "ABC123{Enter}");

    await waitFor(() => expect(runs.placa).toHaveBeenCalledWith({ placa: "ABC123" }, expect.any(AbortSignal)));
    const results = await screen.findByLabelText("Resultados");
    await user.click(within(results).getByRole("button", { name: "R-1" }));
    expect(navigate).toHaveBeenCalledWith("/tramites/1");
    expect(screen.getByRole("button", { name: "Volver al menú" })).toBeInTheDocument();
  });

  it("rama: pide elegir y corre la capacidad de la rama con el mismo valor", async () => {
    renderAssistant();
    const user = await openPanel();
    await user.click(screen.getByRole("button", { name: "Buscar por cliente" }));
    await user.type(screen.getByLabelText("Pregúntale a DR. FLIT"), "900123{Enter}");

    const branches = screen.getByLabelText("Opciones por cliente");
    await user.click(within(branches).getByRole("button", { name: /Ver validación de identidad/ }));

    await waitFor(() => expect(runs.clienteValidaciones).toHaveBeenCalledWith({ cliente: "900123" }, expect.any(AbortSignal)));
    expect(runs.clienteTramites).not.toHaveBeenCalled();
  });

  it("Feature C — al abrir pide la sesión con el producto y todas las capacidades (con las de las ramas)", async () => {
    renderAssistant();
    await openPanel();

    await waitFor(() => expect(postDrFlitSession).toHaveBeenCalledTimes(1));
    const [, request] = vi.mocked(postDrFlitSession).mock.calls[0]!;
    expect(request).toEqual({
      product: "tramites",
      capabilities: [
        "prueba.buscar-placa",
        "prueba.buscar-vin",
        "prueba.buscar-tramite",
        "prueba.buscar-cliente",
        "prueba.cliente-tramites",
        "prueba.cliente-validaciones",
      ],
    });
  });

  it("Feature C — /session en 404 (backend sin la ruta): cae a turnos con todas las capacidades", async () => {
    renderAssistant();
    await openPanel();
    await waitFor(() => expect(postDrFlitSession).toHaveBeenCalled());
    await Promise.resolve();
    expect(within(screen.getByLabelText("Gestión")).getAllByRole("button")).toHaveLength(4);
  });

  it("Feature C — la sesión habilita un subconjunto: solo esas capacidades (y ramas) se ofrecen", async () => {
    vi.mocked(postDrFlitSession).mockResolvedValue({
      mode: "turnos",
      capabilities: ["prueba.buscar-placa", "prueba.buscar-cliente", "prueba.cliente-tramites"],
      external: null,
    });
    renderAssistant();
    const user = await openPanel();

    await waitFor(() =>
      expect(within(screen.getByLabelText("Gestión")).getAllByRole("button").map((b) => b.textContent)).toEqual([
        "Placa",
        "Cliente",
      ]),
    );
    await user.click(screen.getByRole("button", { name: "Buscar por cliente" }));
    await user.type(screen.getByLabelText("Pregúntale a DR. FLIT"), "900{Enter}");
    const branches = screen.getByLabelText("Opciones por cliente");
    expect(within(branches).getAllByRole("button").map((b) => b.textContent)).toEqual(["Ver trámites"]);
  });

  it("Feature C — la sesión no habilita ninguna: desaparece Gestión", async () => {
    vi.mocked(postDrFlitSession).mockResolvedValue({ mode: "turnos", capabilities: [], external: null });
    renderAssistant();
    await openPanel();
    await waitFor(() => expect(screen.queryByLabelText("Gestión")).not.toBeInTheDocument());
  });

  it("al cambiar routeScope cierra el panel y conserva la conversación", async () => {
    const { rerender } = renderAssistant({ routeScope: "/|dashboard" });
    const user = await openPanel();
    await user.click(screen.getByRole("button", { name: "Buscar por placa" }));

    const { DrFlitAssistant } = await import("../DrFlitAssistant");
    const { fakeCapabilities, fakeManualPort, identity, HTTP } = await import("./fixtures");
    rerender(
      <DrFlitAssistant
        identity={identity()}
        http={HTTP}
        manual={fakeManualPort()}
        capabilities={fakeCapabilities()}
        navigate={navigate}
        routeScope="/tramites|tramites"
      />,
    );
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    await openPanel(user);
    expect(screen.getByText("Indícame el valor de placa a consultar.")).toBeInTheDocument();
  });

  it("el panel no es modal (la página sigue usable detrás)", async () => {
    renderAssistant();
    await openPanel(userEvent.setup());
    expect(screen.getByRole("dialog")).toHaveAttribute("aria-modal", "false");
  });
});
