import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";

import { render, screen, waitFor, within } from "@testing-library/react";

import userEvent from "@testing-library/user-event";

import { TramitesDrFlit } from "@/components/dr-flit/TramitesDrFlit";
import { clearDrFlitSession } from "@flit/dr-flit/session-store";

/**
 * Épica #14791 — DR. FLIT en Trámites de punta a punta: el paquete `@flit/dr-flit` con los puertos de esta app
 * (capacidades de Gestión, manual real, identidad y cliente HTTP). La búsqueda se sustituye; la API de DR. FLIT
 * se simula en `fetch` (`/session` aún responde 404 → transporte `turnos`).
 */
vi.mock("@/lib/dr-flit-tramites/search", async () => {
  const actual = await vi.importActual<typeof import("@/lib/dr-flit-tramites/search")>("@/lib/dr-flit-tramites/search");
  return { ...actual, searchTramites: vi.fn(), searchValidaciones: vi.fn() };
});

import { searchTramites, searchValidaciones } from "@/lib/dr-flit-tramites/search";

const api = vi.hoisted(() => ({
  chatReply: null as unknown,
  chatRequests: [] as Array<{ message: string; history: unknown[] }>,
  sessionRequests: 0,
}));

function fakeFetch(input: RequestInfo | URL, init?: RequestInit): Promise<Response> {
  const url = typeof input === "string" ? input : input instanceof URL ? input.href : input.url;
  const json = (body: unknown, status = 200) => Promise.resolve(new Response(JSON.stringify(body), { status }));
  // HU #12931 — consentimiento aceptado: estas pruebas son del menú y del panel, no de la autorización.
  if (url.endsWith("/api/v1/dr-flit/consent")) return json({ version: "2026-09-25", accepted: true });
  if (url.endsWith("/api/v1/dr-flit/session")) {
    api.sessionRequests += 1;
    return json({ error: "No encontrado" }, 404);
  }
  if (url.endsWith("/api/v1/dr-flit/chat")) {
    api.chatRequests.push(JSON.parse(String(init?.body)));
    return json(api.chatReply);
  }
  return json({}, 404);
}

async function abrir(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getByRole("button", { name: "Abrir DR. FLIT" }));
  await screen.findByRole("dialog", { name: /DR\. FLIT/ });
}

describe("TramitesDrFlit", () => {
  beforeEach(() => {
    vi.stubGlobal("open", vi.fn());
    vi.stubGlobal("fetch", vi.fn(fakeFetch));
    api.chatReply = null;
    api.chatRequests = [];
    api.sessionRequests = 0;
    vi.mocked(searchTramites).mockReset();
    vi.mocked(searchValidaciones).mockReset();
    clearDrFlitSession();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    clearDrFlitSession();
  });

  it("muestra sesiones Gestión y Ayuda en el chat", async () => {
    const user = userEvent.setup();
    render(<TramitesDrFlit displayName="Juan" email={null} />);
    await abrir(user);

    expect(screen.queryByRole("tablist")).not.toBeInTheDocument();
    expect(screen.getByLabelText("Gestión")).toBeInTheDocument();
    expect(screen.getByLabelText("Ayuda")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Buscar por placa/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Necesito ayuda/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Normativa/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Soporte/i })).toBeInTheDocument();
  });

  it("Normativa — abre el resumen del manual o el PDF de la resolución en pestaña nueva", async () => {
    const user = userEvent.setup();
    render(<TramitesDrFlit displayName="Juan" email={null} />);
    await abrir(user);
    await user.click(screen.getByRole("button", { name: /Normativa/i }));

    // Aparece en el mensaje del bot y en el resumen de la tarjeta.
    expect(screen.getAllByText(/fuente principal que respalda a FLIT/).length).toBeGreaterThanOrEqual(2);
    const list = screen.getByLabelText("Artículos del manual");
    await user.click(within(list).getByRole("button", { name: /Abrir la norma \(PDF\)/ }));
    expect(window.open).toHaveBeenCalledWith(
      "/legal/resolucion-20233040017145-2023-mintransporte.pdf",
      "_blank",
      "noopener,noreferrer",
    );
    await user.click(within(list).getByRole("button", { name: /Resolución 20233040017145 de 2023/ }));
    expect(window.open).toHaveBeenCalledWith(
      "/manual/5-normativa/1-resolucion-20233040017145-2023",
      "_blank",
      "noopener,noreferrer",
    );
    // Sigue habiendo salida al menú: la opción no es un callejón sin salida.
    expect(screen.getByRole("button", { name: "Volver al menú" })).toBeInTheDocument();
  });

  it("Soporte muestra canales y abre el formulario del caso dentro del chat", async () => {
    const user = userEvent.setup();
    render(<TramitesDrFlit displayName="Juan" email={null} />);
    await abrir(user);
    await user.click(screen.getByRole("button", { name: /Soporte/i }));

    expect(screen.getByText("soporte@flitsas.com")).toBeInTheDocument();
    // HU-F — sin NEXT_PUBLIC_DR_FLIT_SUPPORT_PHONE no se inventa una línea de atención.
    expect(screen.queryByText("Línea de atención")).not.toBeInTheDocument();

    // Bug #14629 — el formulario web legado de FLIT 1.0 ya no se ofrece: el único canal para
    // radicar un caso es «Generar un caso de soporte», que abre el formulario dentro del chat.
    expect(
      screen.queryByRole("button", { name: /formulario web de FLIT SAS/i }),
    ).not.toBeInTheDocument();

    await user.click(
      screen.getByRole("button", { name: /Generar un caso de soporte/i }),
    );
    expect(screen.getByRole("form", { name: "Formulario del caso de soporte" })).toBeInTheDocument();
  });

  it("placa consulta API y muestra resultados", async () => {
    vi.mocked(searchTramites).mockResolvedValue({
      items: [
        {
          id: "11111111-1111-4111-a111-111111111111",
          radicado: "R-2026-001",
          fecha: "01/03/2026 10:00",
          estado: "borrador",
          placa: "ABC123",
          vin: "VIN1",
          tipoTramite: "Traspaso",
          compania: null,
          href: "/tramites/11111111-1111-4111-a111-111111111111",
        },
      ],
      total: 1,
    });

    const user = userEvent.setup();
    render(<TramitesDrFlit displayName="Juan" email={null} />);
    await abrir(user);
    await user.click(screen.getByRole("button", { name: /Buscar por placa/i }));
    await user.type(
      screen.getByLabelText("Pregúntale a DR. FLIT"),
      "ABC123{Enter}",
    );

    await waitFor(() => {
      // Sin JWT en el test: rol efectivo gestor, sin alcance de red.
      expect(searchTramites).toHaveBeenCalledWith(
        "placa",
        "ABC123",
        expect.objectContaining({ role: "gestor", network: { active: false } }),
      );
    });
    await waitFor(() => {
      expect(screen.getByLabelText("Resultados de trámites")).toBeInTheDocument();
    });
    expect(screen.getByText("Radicado R-2026-001")).toBeInTheDocument();
    // HU-E — pista de acción por estado (borrador) y etiquetas del catálogo canónico.
    expect(screen.getByText(/Aún no radicado/)).toBeInTheDocument();
    expect(screen.getByText("Fecha radicación")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Ver trámite/i })).toBeInTheDocument();

    // HU-C — atajo al historial de la placa consultada.
    await user.click(
      screen.getByRole("button", { name: /Ver historial completo de la placa/i }),
    );
    expect(window.open).toHaveBeenCalledWith(
      "/?m=historial-placa&placa=ABC123",
      "_blank",
      "noopener,noreferrer",
    );
  });

  it("HU-C — sin el módulo Historial por placa no se ofrece el atajo", async () => {
    vi.mocked(searchTramites).mockResolvedValue({
      items: [
        {
          id: "11111111-1111-4111-a111-111111111111",
          radicado: "R-2026-001",
          fecha: "01/03/2026 10:00",
          estado: "borrador",
          placa: "ABC123",
          vin: "VIN1",
          tipoTramite: "Traspaso",
          compania: null,
          href: "/tramites/11111111-1111-4111-a111-111111111111",
        },
      ],
      total: 1,
    });

    const user = userEvent.setup();
    render(<TramitesDrFlit displayName="Juan" email={null} historialPlacaEnabled={false} />);
    await abrir(user);
    await user.click(screen.getByRole("button", { name: /Buscar por placa/i }));
    await user.type(
      screen.getByLabelText("Pregúntale a DR. FLIT"),
      "ABC123{Enter}",
    );

    await waitFor(() => {
      expect(screen.getByLabelText("Resultados de trámites")).toBeInTheDocument();
    });
    expect(
      screen.queryByRole("button", { name: /Ver historial completo de la placa/i }),
    ).not.toBeInTheDocument();
  });

  it("al cerrar con X conserva la conversación al reabrir", async () => {
    const user = userEvent.setup();
    render(<TramitesDrFlit displayName="Juan" email={null} />);
    await abrir(user);
    await user.click(screen.getByRole("button", { name: /Buscar por placa/i }));
    expect(
      screen.getByText("Indícame el valor de placa a consultar."),
    ).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Cerrar DR. FLIT" }));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();

    await abrir(user);
    expect(
      screen.getByText("Indícame el valor de placa a consultar."),
    ).toBeInTheDocument();
    expect(
      screen.getByRole("button", {
        name: "Terminar chat y borrar la conversación",
      }),
    ).toBeInTheDocument();
  });

  it("Terminar chat reinicia la conversación sin cerrar el panel", async () => {
    const user = userEvent.setup();
    render(<TramitesDrFlit displayName="Juan" email={null} />);
    await abrir(user);
    await user.click(screen.getByRole("button", { name: /Buscar por placa/i }));
    expect(
      screen.getByText("Indícame el valor de placa a consultar."),
    ).toBeInTheDocument();

    await user.click(
      screen.getByRole("button", {
        name: "Terminar chat y borrar la conversación",
      }),
    );
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    expect(screen.getByLabelText("Sesiones del chat")).toBeInTheDocument();
    expect(
      screen.queryByText("Indícame el valor de placa a consultar."),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", {
        name: "Terminar chat y borrar la conversación",
      }),
    ).not.toBeInTheDocument();
  });

  it("persiste conversación tras remount pero cierra el panel", async () => {
    const user = userEvent.setup();
    const { unmount } = render(<TramitesDrFlit displayName="Juan" email={null} />);
    await abrir(user);
    await user.click(screen.getByRole("button", { name: /Buscar por placa/i }));
    expect(
      screen.getByText("Indícame el valor de placa a consultar."),
    ).toBeInTheDocument();

    unmount();
    render(<TramitesDrFlit displayName="Juan" email={null} />);

    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();

    await abrir(user);
    expect(
      screen.getByText("Indícame el valor de placa a consultar."),
    ).toBeInTheDocument();
  });

  it("al cambiar routeScope cierra el panel y conserva la conversación", async () => {
    const user = userEvent.setup();
    const { rerender } = render(
      <TramitesDrFlit displayName="Juan" email={null} routeScope="/|dashboard" />,
    );
    await abrir(user);
    await user.click(screen.getByRole("button", { name: /Buscar por placa/i }));
    expect(screen.getByRole("dialog")).toBeInTheDocument();

    rerender(
      <TramitesDrFlit displayName="Juan" email={null} routeScope="/tramites|tramites" />,
    );

    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();

    await abrir(user);
    expect(
      screen.getByText("Indícame el valor de placa a consultar."),
    ).toBeInTheDocument();
  });

  it("al volver al menú Gestión/Ayuda no muestra Terminar chat", async () => {
    vi.mocked(searchTramites).mockResolvedValue({
      items: [
        {
          id: "11111111-1111-4111-a111-111111111111",
          radicado: "R-2026-001",
          fecha: "01/03/2026 10:00",
          estado: "borrador",
          placa: "ABC123",
          vin: "VIN1",
          tipoTramite: "Traspaso",
          compania: null,
          href: "/tramites/11111111-1111-4111-a111-111111111111",
        },
      ],
      total: 1,
    });

    const user = userEvent.setup();
    render(<TramitesDrFlit displayName="Juan" email={null} />);
    await abrir(user);
    await user.click(screen.getByRole("button", { name: /Buscar por placa/i }));
    await user.type(
      screen.getByLabelText("Pregúntale a DR. FLIT"),
      "ABC123{Enter}",
    );

    await waitFor(() => {
      expect(screen.getByRole("button", { name: "Volver al menú" })).toBeInTheDocument();
    });
    expect(
      screen.getByRole("button", {
        name: "Terminar chat y borrar la conversación",
      }),
    ).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Volver al menú" }));
    expect(screen.getByLabelText("Sesiones del chat")).toBeInTheDocument();
    expect(
      screen.queryByRole("button", {
        name: "Terminar chat y borrar la conversación",
      }),
    ).not.toBeInTheDocument();
  });

  // Épica #14791 (HU #14922) — cambio pedido: Escape cierra el panel (conserva la conversación) y el foco vuelve
  // al botón. Antes Escape no hacía nada.
  it("Escape cierra el panel, devuelve el foco al botón y conserva la conversación", async () => {
    const user = userEvent.setup();
    render(<TramitesDrFlit displayName="Juan" email={null} />);
    await abrir(user);
    await user.click(screen.getByRole("button", { name: /Buscar por placa/i }));
    await user.keyboard("{Escape}");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole("button", { name: "Abrir DR. FLIT" })).toHaveFocus());
    await abrir(user);
    expect(screen.getByText("Indícame el valor de placa a consultar.")).toBeInTheDocument();
  });

  it("el panel no es modal (sistema usable detrás)", async () => {
    const user = userEvent.setup();
    render(<TramitesDrFlit displayName={null} email={null} />);
    await abrir(user);
    expect(screen.getByRole("dialog")).toHaveAttribute("aria-modal", "false");
    expect(
      screen.queryByRole("button", { name: "Cerrar asistente" }),
    ).not.toBeInTheDocument();
  });

  it("HU-G — «Necesito ayuda» sugiere el artículo del módulo actual antes de preguntar", async () => {
    const user = userEvent.setup();
    render(<TramitesDrFlit displayName="Juan" email={null} routeScope="/tramites/nuevo|tramites" />);
    await abrir(user);
    await user.click(screen.getByRole("button", { name: /Necesito ayuda/i }));

    // El bot lo nombra en el mensaje y lo ofrece como chip abriendo el manual.
    expect(screen.getByText(/Estás en un módulo con documentación/)).toBeInTheDocument();
    const list = screen.getByLabelText("Artículos del manual");
    await user.click(within(list).getByRole("button", { name: /Cómo crear un trámite/ }));
    expect(window.open).toHaveBeenCalledWith(
      "/manual/1-gestor/2-crear-tramite",
      "_blank",
      "noopener,noreferrer",
    );
    // La pregunta libre sigue abierta: el composer está habilitado.
    expect(screen.getByLabelText("Pregúntale a DR. FLIT")).toBeEnabled();
  });

  it("HU-G — sin artículo para el lugar, pide la consulta como siempre", async () => {
    const user = userEvent.setup();
    render(<TramitesDrFlit displayName="Juan" email={null} routeScope="/|log-qx" />);
    await abrir(user);
    await user.click(screen.getByRole("button", { name: /Necesito ayuda/i }));

    expect(screen.getByText(/Cuéntame qué necesitas/)).toBeInTheDocument();
    expect(screen.queryByText(/Cómo crear un trámite/)).not.toBeInTheDocument();
  });

  it("«Necesito ayuda» con el chat con IA: la pregunta va a la IA, no al buscador local", async () => {
    api.chatReply = ({
      status: "ok",
      intent: "duda",
      reply: "Para crear un traspaso entra a Trámites.",
      citations: [],
      suggestGestionIntent: null,
      usage: { messagesUsedToday: 1, dailyLimit: 30 },
    });
    const user = userEvent.setup();
    render(<TramitesDrFlit displayName="Juan" email={null} />);
    await abrir(user);
    await user.click(screen.getByRole("button", { name: /Necesito ayuda/i }));

    const input = screen.getByLabelText("Pregúntale a DR. FLIT");
    await waitFor(() => expect(input).toHaveFocus());
    await user.type(input, "cómo creo un traspaso{Enter}");

    expect(await screen.findByText("Para crear un traspaso entra a Trámites.")).toBeInTheDocument();
    expect(api.chatRequests[0]!.message).toBe("cómo creo un traspaso");
  });

  it("Gestión en chips compactos con el nombre completo de la acción y un ejemplo en la caja", async () => {
    const user = userEvent.setup();
    render(<TramitesDrFlit displayName="Juan" email={null} />);
    await abrir(user);

    const gestion = screen.getByLabelText("Gestión");
    const chips = within(gestion).getAllByRole("button");
    expect(chips.map((c) => c.textContent)).toEqual(["Placa", "VIN", "Trámite", "Cliente"]);
    expect(within(gestion).getByRole("button", { name: "Buscar por placa" })).toBeInTheDocument();
    expect(screen.getByLabelText("Pregúntale a DR. FLIT")).toHaveAttribute(
      "placeholder",
      "Ej.: ¿cómo creo un traspaso?",
    );

    // Pidiendo un valor, el ejemplo de pregunta no aplica.
    await user.click(within(gestion).getByRole("button", { name: "Buscar por placa" }));
    expect(screen.getByLabelText("Pregúntale a DR. FLIT")).toHaveAttribute(
      "placeholder",
      "Pregúntale a DR. FLIT...",
    );
  });
});
