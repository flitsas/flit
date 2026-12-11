import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { CapturaManualFlow } from "@/app/verificacion/[token]/_components/CapturaManualFlow";
import { LinkTerminal } from "@/app/verificacion/[token]/_components/LinkTerminal";
import { createHttpClient } from "@/lib/captura-manual/client";
import { ManualCaptureError, type ManualCaptureClient } from "@/lib/captura-manual/types";

const VIEW = {
  fullName: "Persona de Prueba",
  documentType: "CC",
  documentNumber: "1000000000",
  productName: "FLIT 2.0",
  expiresAt: "2030-01-01T00:00:00Z",
  consentTextVersion: "manual-ley1581-v2",
};

function fakeClient(over: Partial<ManualCaptureClient> = {}): ManualCaptureClient {
  return {
    getManualCapture: vi.fn().mockResolvedValue(VIEW),
    postConsent: vi.fn().mockResolvedValue(undefined),
    submit: vi.fn().mockResolvedValue({ status: "pendiente_revision_manual" }),
    postHelp: vi.fn().mockResolvedValue({ solicitudId: "s1", ticketId: "14999", reenvio: false }),
    ...over,
  };
}

async function abrir(client: ManualCaptureClient) {
  render(<CapturaManualFlow token="tok" client={client} />);
  fireEvent.click(await screen.findByRole("button", { name: "¿Problemas? Solicita ayuda" }));
  return screen.findByRole("dialog");
}

const enviar = () => screen.getByRole("button", { name: "Enviar" });
const campo = () => screen.getByLabelText("¿Qué problema tienes?");

describe("Solicitar ayuda (página pública)", () => {
  it("el botón está en el pie del paso Datos y el modal trae etiqueta, contexto y aviso", async () => {
    const dialog = await abrir(fakeClient());
    expect(dialog).toHaveAttribute("aria-modal", "true");
    expect(campo()).toHaveFocus();
    expect(screen.getByText("Se enviará con: paso Datos de esta verificación.")).toBeInTheDocument();
    expect(screen.getByText("Usaremos lo que escribas solo para atender tu solicitud.")).toBeInTheDocument();
    expect(screen.getByTestId("ayuda-contador")).toHaveTextContent("0/1000");
  });

  it("«Enviar» está deshabilitado mientras la novedad esté vacía o solo tenga espacios", async () => {
    await abrir(fakeClient());
    expect(enviar()).toBeDisabled();
    fireEvent.change(campo(), { target: { value: "   " } });
    expect(enviar()).toBeDisabled();
    fireEvent.change(campo(), { target: { value: "No abre la cámara" } });
    expect(enviar()).toBeEnabled();
    expect(screen.getByTestId("ayuda-contador")).toHaveTextContent("17/1000");
  });

  it("envía novedad y paso actual y muestra el número de caso", async () => {
    const client = fakeClient();
    await abrir(client);
    fireEvent.change(campo(), { target: { value: "  No abre la cámara " } });
    fireEvent.click(enviar());
    expect(await screen.findByText("Recibimos tu solicitud. Soporte te contactará.")).toBeInTheDocument();
    expect(screen.getByText("Caso #14999")).toBeInTheDocument();
    expect(client.postHelp).toHaveBeenCalledWith("tok", { novedad: "No abre la cámara", paso: "datos" });
  });

  it("sin ticketId no muestra «Caso»", async () => {
    await abrir(fakeClient({ postHelp: vi.fn().mockResolvedValue({ solicitudId: "s1", ticketId: null, reenvio: false }) }));
    fireEvent.change(campo(), { target: { value: "x" } });
    fireEvent.click(enviar());
    await screen.findByText("Recibimos tu solicitud. Soporte te contactará.");
    expect(screen.queryByText(/Caso #/)).not.toBeInTheDocument();
  });

  it("si es reenvío avisa que se agregó a la solicitud anterior", async () => {
    await abrir(fakeClient({ postHelp: vi.fn().mockResolvedValue({ solicitudId: "s1", ticketId: "14999", reenvio: true }) }));
    fireEvent.change(campo(), { target: { value: "sigue igual" } });
    fireEvent.click(enviar());
    expect(await screen.findByText("Agregamos tu mensaje a tu solicitud anterior.")).toBeInTheDocument();
    expect(screen.getByText("Caso #14999")).toBeInTheDocument();
  });

  it("429 muestra el mensaje de espera y conserva lo escrito", async () => {
    await abrir(fakeClient({ postHelp: vi.fn().mockRejectedValue(new ManualCaptureError(429, "x", "x")) }));
    fireEvent.change(campo(), { target: { value: "hola" } });
    fireEvent.click(enviar());
    expect(
      await screen.findByText("Ya enviaste varias solicitudes. Espera un momento antes de intentar de nuevo."),
    ).toBeInTheDocument();
    expect(campo()).toHaveValue("hola");
  });

  it("un error de red ofrece reintentar y el correo de soporte como texto", async () => {
    const postHelp = vi
      .fn()
      .mockRejectedValueOnce(new TypeError("net"))
      .mockResolvedValue({ solicitudId: "s", ticketId: null, reenvio: false });
    await abrir(fakeClient({ postHelp }));
    fireEvent.change(campo(), { target: { value: "hola" } });
    fireEvent.click(enviar());
    const alerta = await screen.findByRole("alert");
    expect(alerta).toHaveTextContent("No pudimos enviar tu solicitud");
    expect(alerta).toHaveTextContent("soporte@flitsas.com");
    expect(alerta.querySelector("a")).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Reintentar" }));
    expect(await screen.findByText("Recibimos tu solicitud. Soporte te contactará.")).toBeInTheDocument();
    expect(postHelp).toHaveBeenCalledTimes(2);
  });

  it("un 5xx también cae en el mensaje con salida por correo", async () => {
    await abrir(fakeClient({ postHelp: vi.fn().mockRejectedValue(new ManualCaptureError(503, "error", "x")) }));
    fireEvent.change(campo(), { target: { value: "hola" } });
    fireEvent.click(enviar());
    expect(await screen.findByRole("alert")).toHaveTextContent("soporte@flitsas.com");
  });

  it("Escape cierra el modal y devuelve el foco al botón", async () => {
    await abrir(fakeClient());
    fireEvent.keyDown(screen.getByRole("dialog"), { key: "Escape" });
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "¿Problemas? Solicita ayuda" })).toHaveFocus();
  });

  it("el foco queda atrapado: Tab desde el último elemento vuelve al primero", async () => {
    await abrir(fakeClient());
    fireEvent.change(campo(), { target: { value: "x" } });
    const botones = screen.getByRole("dialog").querySelectorAll("button");
    const ultimo = botones[botones.length - 1] as HTMLElement;
    ultimo.focus();
    fireEvent.keyDown(screen.getByRole("dialog"), { key: "Tab" });
    expect(campo()).toHaveFocus();
  });

  it("también está disponible en los pasos con cámara y manda el paso «rostro»", async () => {
    const client = fakeClient();
    render(<CapturaManualFlow token="tok" client={client} />);
    fireEvent.click(await screen.findByRole("checkbox"));
    fireEvent.click(screen.getByRole("button", { name: "Iniciar verificación" }));
    await screen.findByRole("heading", { name: "Verificación facial" });
    fireEvent.click(screen.getByRole("button", { name: "¿Problemas? Solicita ayuda" }));
    expect(await screen.findByText("Se enviará con: paso Rostro de esta verificación.")).toBeInTheDocument();
    fireEvent.change(campo(), { target: { value: "no hay cámara" } });
    fireEvent.click(enviar());
    await waitFor(() =>
      expect(client.postHelp).toHaveBeenCalledWith("tok", { novedad: "no hay cámara", paso: "rostro" }),
    );
  });
});

describe("LinkTerminal", () => {
  it.each(["expirada", "estado_invalido"] as const)(
    "%s ofrece «Solicitar ayuda» con paso terminal",
    async (kind) => {
      const client = fakeClient();
      render(<LinkTerminal kind={kind} token="tok" client={client} />);
      fireEvent.click(screen.getByRole("button", { name: "¿Problemas? Solicita ayuda" }));
      fireEvent.change(await screen.findByLabelText("¿Qué problema tienes?"), {
        target: { value: "necesito otro enlace" },
      });
      fireEvent.click(enviar());
      await waitFor(() =>
        expect(client.postHelp).toHaveBeenCalledWith("tok", { novedad: "necesito otro enlace", paso: "terminal" }),
      );
    },
  );

  // El backend ya no tiene el hash de un token reemplazado (se sobrescribe al regenerar) y respondería 404.
  it.each(["not_found", "reemplazado"] as const)(
    "%s no tiene botón: muestra el correo de soporte como texto",
    (kind) => {
      render(<LinkTerminal kind={kind} token="tok" client={fakeClient()} />);
      expect(screen.queryByRole("button")).not.toBeInTheDocument();
      expect(screen.getByText("soporte@flitsas.com")).toBeInTheDocument();
    },
  );
});

describe("cliente HTTP postHelp", () => {
  it("hace POST anónimo a /help con la novedad y el paso", async () => {
    const fetchImpl = vi
      .fn()
      .mockResolvedValue(new Response(JSON.stringify({ solicitudId: "s1", ticketId: "1", reenvio: false }), { status: 202 }));
    const res = await createHttpClient(fetchImpl as unknown as typeof fetch).postHelp("a b", {
      novedad: "hola",
      paso: "firma",
    });
    expect(res.ticketId).toBe("1");
    const [url, init] = fetchImpl.mock.calls[0] as [string, RequestInit];
    expect(url).toContain("/api/v1/public/manual-capture/a%20b/help");
    expect(init.method).toBe("POST");
    expect(JSON.parse(init.body as string)).toEqual({ novedad: "hola", paso: "firma" });
    expect(init.headers).not.toHaveProperty("Authorization");
  });

  it("propaga el 429 como ManualCaptureError", async () => {
    const fetchImpl = vi.fn().mockResolvedValue(new Response("{}", { status: 429 }));
    await expect(
      createHttpClient(fetchImpl as unknown as typeof fetch).postHelp("t", { novedad: "x", paso: null }),
    ).rejects.toMatchObject({ status: 429 });
  });
});

describe("Solicitar ayuda: accesibilidad del modal (code review)", () => {
  it("al pasar a éxito el foco va al botón «Cerrar»", async () => {
    await abrir(fakeClient());
    fireEvent.change(campo(), { target: { value: "hola" } });
    fireEvent.click(enviar());
    const cerrar = await screen.findByRole("button", { name: "Cerrar" });
    await waitFor(() => expect(cerrar).toHaveFocus());
  });

  it("Escape cierra el modal aunque el foco haya caído en body", async () => {
    await abrir(fakeClient());
    (document.activeElement as HTMLElement).blur();
    expect(document.body).toHaveFocus();
    fireEvent.keyDown(document, { key: "Escape" });
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("Tab con el foco fuera del panel lo devuelve dentro y el panel es enfocable", async () => {
    const dialog = await abrir(fakeClient());
    expect(dialog).toHaveAttribute("tabindex", "-1");
    (document.activeElement as HTMLElement).blur();
    fireEvent.keyDown(document, { key: "Tab" });
    expect(dialog.contains(document.activeElement)).toBe(true);
    // Shift+Tab desde el primero salta al último.
    campo().focus();
    fireEvent.keyDown(document, { key: "Tab", shiftKey: true });
    expect(dialog.contains(document.activeElement)).toBe(true);
    expect(document.activeElement).not.toBe(campo());
  });

  it("el resto de la página queda inerte y sin scroll mientras el modal está abierto, y se restaura al cerrar", async () => {
    await abrir(fakeClient());
    const principal = screen.getByRole("main");
    expect(principal.closest("[inert]")).not.toBeNull();
    expect(screen.getByRole("dialog").closest("[inert]")).toBeNull();
    expect(document.body.style.position).toBe("fixed");
    fireEvent.keyDown(document, { key: "Escape" });
    expect(principal.closest("[inert]")).toBeNull();
    expect(document.body.style.position).not.toBe("fixed");
  });

  it("la región viva ya existe antes del éxito y recibe el mensaje", async () => {
    await abrir(fakeClient());
    const viva = screen.getByTestId("ayuda-ok");
    expect(viva).toHaveAttribute("role", "status");
    expect(viva).toHaveAttribute("aria-live", "polite");
    expect(viva).toBeEmptyDOMElement();
    fireEvent.change(campo(), { target: { value: "hola" } });
    fireEvent.click(enviar());
    await screen.findByText("Recibimos tu solicitud. Soporte te contactará.");
    expect(screen.getByTestId("ayuda-ok")).toBe(viva);
    expect(viva).toHaveTextContent("Recibimos tu solicitud");
  });

  it.each([
    [429, "Ya enviaste varias solicitudes", false],
    [400, "Cuéntanos tu problema", true],
    [503, "No pudimos enviar tu solicitud", false],
  ])("el error %s queda asociado al textarea con aria-describedby", async (status, texto, invalido) => {
    await abrir(fakeClient({ postHelp: vi.fn().mockRejectedValue(new ManualCaptureError(status, "x", "x")) }));
    expect(campo()).not.toHaveAttribute("aria-invalid");
    fireEvent.change(campo(), { target: { value: "hola" } });
    fireEvent.click(enviar());
    const alerta = await screen.findByRole("alert");
    expect(alerta).toHaveTextContent(texto);
    expect(campo().getAttribute("aria-describedby")?.split(" ")).toContain(alerta.id);
    if (invalido) expect(campo()).toHaveAttribute("aria-invalid", "true");
    else expect(campo()).not.toHaveAttribute("aria-invalid");
  });

  it("M-4: advierte no escribir documento ni datos bancarios, asociado al textarea", async () => {
    await abrir(fakeClient());
    const ayuda = screen.getByText("No escribas tu número de documento ni datos bancarios.");
    expect(campo().getAttribute("aria-describedby")?.split(" ")).toContain(ayuda.id);
  });
});
