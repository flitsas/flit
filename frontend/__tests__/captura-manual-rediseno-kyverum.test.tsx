// Épica #14777: rediseño de la página pública a imagen de Kyverum con marca FLIT (cabecera, barra de pasos con
// íconos, saludo con escudo, ficha sin bordes, bombillo, pie de ayuda dentro de la tarjeta, Frente/Atrás).
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { CapturaManualFlow } from "@/app/verificacion/[token]/_components/CapturaManualFlow";
import { PasoDatos } from "@/app/verificacion/[token]/_components/PasoDatos";
import { StepBar } from "@/app/verificacion/[token]/_components/StepBar";
import { RENDERED_CONSENT_TEXT_VERSION } from "@/lib/captura-manual/consent";
import { STEPS } from "@/lib/captura-manual/steps";
import { ManualCaptureError, type ManualCaptureClient, type ManualCaptureView } from "@/lib/captura-manual/types";

const VIEW: ManualCaptureView = {
  fullName: "Persona de Prueba",
  documentType: "CC",
  documentNumber: "1000000000",
  productName: "Traspaso",
  expiresAt: "2030-01-01T00:00:00Z",
  consentTextVersion: RENDERED_CONSENT_TEXT_VERSION,
};

function fakeClient(over: Partial<ManualCaptureClient> = {}): ManualCaptureClient {
  return {
    getManualCapture: vi.fn().mockResolvedValue(VIEW),
    postConsent: vi.fn().mockResolvedValue(undefined),
    submit: vi.fn().mockResolvedValue({ status: "pendiente_revision_manual" }),
    postHelp: vi.fn().mockResolvedValue({ solicitudId: "s", ticketId: null, reenvio: false }),
    ...over,
  };
}

beforeEach(() => {
  const track = { stop: vi.fn() };
  const gum = vi.fn(() => Promise.resolve({ getTracks: () => [track] } as unknown as MediaStream));
  Object.defineProperty(navigator, "mediaDevices", { configurable: true, value: { getUserMedia: gum } });
  HTMLMediaElement.prototype.play = vi.fn(() => Promise.resolve());
  Object.defineProperty(window, "isSecureContext", { configurable: true, value: true });
  Object.defineProperty(HTMLVideoElement.prototype, "videoWidth", { configurable: true, get: () => 1280 });
  Object.defineProperty(HTMLVideoElement.prototype, "videoHeight", { configurable: true, get: () => 720 });
  HTMLCanvasElement.prototype.getContext = vi.fn(() => ({ drawImage: vi.fn(), fillRect: vi.fn() })) as never;
  HTMLCanvasElement.prototype.toBlob = vi.fn(function (this: HTMLCanvasElement, cb: BlobCallback, type?: string) {
    cb(new Blob(["sintetico"], { type }));
  }) as never;
  URL.createObjectURL = vi.fn(() => "blob:preview");
  URL.revokeObjectURL = vi.fn();
});

afterEach(() => {
  Reflect.deleteProperty(navigator, "mediaDevices");
});

describe("StepBar con íconos", () => {
  it("las etiquetas son Datos · Rostro · Frente · Atrás · Firma y cada paso tiene su ícono", () => {
    render(<StepBar state={{ current: 0, completed: [], finished: false }} />);
    expect(STEPS.map((s) => s.label)).toEqual(["Datos", "Rostro", "Frente", "Atrás", "Firma"]);
    const items = screen.getAllByRole("listitem");
    expect(items).toHaveLength(5);
    for (const li of items) expect(li.querySelector(".kyv-paso__icono svg")).not.toBeNull();
    expect(screen.queryByText("Anverso")).not.toBeInTheDocument();
    expect(screen.queryByText("Reverso")).not.toBeInTheDocument();
  });

  it("activo con aria-current, completado con insignia ✓ y pendiente atenuado; sin números", () => {
    render(<StepBar state={{ current: 2, completed: [0, 1], finished: false }} />);
    const items = screen.getAllByRole("listitem");
    expect(items.map((li) => li.getAttribute("data-estado"))).toEqual(["hecho", "hecho", "actual", "pendiente", "pendiente"]);
    expect(items[2]).toHaveAttribute("aria-current", "step");
    expect(screen.getAllByTestId("insignia-completado")).toHaveLength(2);
    expect(within(items[2]).queryByTestId("insignia-completado")).not.toBeInTheDocument();
    expect(items[2].querySelector(".kyv-paso__etiqueta")).toHaveTextContent("Frente");
    for (const li of items) expect(li.querySelector(".kyv-paso__icono")?.textContent).toBe(""); // íconos, no números
  });

  it("etiquetas accesibles «Paso N de 5: …, completado / actual / pendiente»", () => {
    render(<StepBar state={{ current: 3, completed: [0, 1, 2], finished: false }} />);
    const items = screen.getAllByRole("listitem");
    expect(items[0]).toHaveTextContent("Paso 1 de 5: Datos, completado");
    expect(items[3]).toHaveTextContent("Paso 4 de 5: Atrás, actual");
    expect(items[4]).toHaveTextContent("Paso 5 de 5: Firma, pendiente");
    // El texto visible y los íconos no se duplican para el lector de pantalla.
    for (const li of items) expect(li.querySelector(".kyv-paso__icono")).toHaveAttribute("aria-hidden", "true");
  });
});

describe("PasoDatos: saludo con escudo y ficha sin bordes", () => {
  function setup() {
    render(<PasoDatos token="t" view={VIEW} client={fakeClient()} onDone={vi.fn()} />);
  }

  it("lleva el escudo a la izquierda del saludo y el subtítulo con el producto", () => {
    setup();
    const h1 = screen.getByRole("heading", { level: 1, name: "Hola Persona de Prueba" });
    const fila = h1.parentElement?.parentElement as HTMLElement;
    expect(fila.firstElementChild).toHaveAttribute("aria-hidden", "true");
    expect(fila.firstElementChild?.querySelector("svg")).not.toBeNull();
    expect(screen.getByText(/^Traspaso necesita verificar tu identidad/)).toBeInTheDocument();
  });

  it("la caja de datos es una lista de definición sin cabecera «Tus datos» ni bordes", () => {
    setup();
    expect(screen.queryByRole("table")).not.toBeInTheDocument();
    expect(screen.queryByText(/^tus datos$/i)).not.toBeInTheDocument(); // sin cabecera visible
    const dl = screen.getByLabelText("Tus datos");
    expect(dl.tagName).toBe("DL");
    expect(dl).toHaveClass("kyv-caja");
    expect(dl.className).not.toMatch(/border/);
    const etiqueta = within(dl).getByText("Nombre");
    expect(etiqueta.tagName).toBe("DT");
    expect(etiqueta).toHaveClass("text-muted-foreground");
    expect(within(dl).getByText("Persona de Prueba").tagName).toBe("DD");
    expect(within(dl).getByText("Persona de Prueba")).toHaveClass("font-bold", "text-right");
    expect(within(dl).getByText("CC 1000000000")).toHaveClass("font-bold");
  });

  it("explica la verificación facial con dos giros de cabeza y las fotos de los dos lados", () => {
    setup();
    expect(
      screen.getByText(/Haremos una verificación facial con dos giros de cabeza y fotos de los dos lados de tu documento/),
    ).toBeInTheDocument();
    expect(screen.queryByText(/anverso|reverso/i)).not.toBeInTheDocument();
  });

  it("«Para que salga bien» lleva ícono de bombillo y el título en azul", () => {
    setup();
    const titulo = screen.getByRole("heading", { level: 2, name: "Para que salga bien" });
    expect(titulo.querySelector("svg")).not.toBeNull();
    expect(titulo).toHaveClass("text-flit-brand-ink");
    expect(titulo.closest("aside")).toHaveClass("kyv-caja");
  });
});

describe("pie de ayuda dentro de la tarjeta", () => {
  it("«¿Problemas? Solicita ayuda» está dentro de la tarjeta, centrado, subrayado, y abre el modal", async () => {
    const { container } = render(<CapturaManualFlow token="ok" client={fakeClient()} />);
    const enlace = await screen.findByRole("button", { name: "¿Problemas? Solicita ayuda" });
    const tarjeta = container.querySelector(".kyv-card") as HTMLElement;
    expect(tarjeta.contains(enlace)).toBe(true);
    expect(enlace).toHaveClass("kyv-enlace");
    expect(enlace).toHaveAttribute("aria-haspopup", "dialog");
    expect(enlace.parentElement).toHaveClass("justify-center");
    expect(screen.queryByRole("button", { name: "Solicitar ayuda" })).not.toBeInTheDocument();
    fireEvent.click(enlace);
    expect(await screen.findByRole("dialog", { name: "Solicitar ayuda" })).toBeInTheDocument();
  });

  it("también aparece en el paso Rostro, dentro de la tarjeta", async () => {
    const { container } = render(<CapturaManualFlow token="ok" client={fakeClient()} />);
    fireEvent.click(await screen.findByRole("checkbox"));
    fireEvent.click(screen.getByRole("button", { name: "Iniciar verificación" }));
    await screen.findByRole("heading", { name: "Verificación facial" });
    expect((container.querySelector(".kyv-card") as HTMLElement).contains(screen.getByRole("button", { name: "¿Problemas? Solicita ayuda" }))).toBe(true);
  });

  it("en not_found y reemplazado sigue el correo en texto, sin enlace de ayuda", async () => {
    for (const [status, code] of [
      [404, "not_found"],
      [410, "reemplazado"],
    ] as const) {
      const { unmount } = render(
        <CapturaManualFlow token="t" client={fakeClient({ getManualCapture: vi.fn().mockRejectedValue(new ManualCaptureError(status, code, "x")) })} />,
      );
      await screen.findByTestId(`terminal-${code}`);
      expect(screen.queryByRole("button", { name: /Solicita ayuda/ })).not.toBeInTheDocument();
      expect(screen.getByText(/@/)).toBeInTheDocument();
      unmount();
    }
  });

  it("en expirada (terminal con validación) el enlace de ayuda sigue disponible", async () => {
    render(
      <CapturaManualFlow
        token="t"
        client={fakeClient({ getManualCapture: vi.fn().mockRejectedValue(new ManualCaptureError(410, "expirada", "x")) })}
      />,
    );
    await screen.findByTestId("terminal-expirada");
    expect(screen.getByRole("button", { name: "¿Problemas? Solicita ayuda" })).toBeInTheDocument();
  });
});

describe("Frente / Atrás en toda la página", () => {
  it("títulos, botones y barra dicen Frente y parte de atrás; nunca Anverso/Reverso", async () => {
    render(<CapturaManualFlow token="ok" client={fakeClient()} />);
    fireEvent.click(await screen.findByRole("checkbox"));
    fireEvent.click(screen.getByRole("button", { name: "Iniciar verificación" }));
    await screen.findByRole("heading", { name: "Verificación facial" });
    const capturarRostro = screen.getByRole("button", { name: "Capturar rostro" });
    await waitFor(() => expect(capturarRostro).toBeEnabled());
    fireEvent.click(capturarRostro);
    fireEvent.click(await screen.findByRole("button", { name: "Confirmar" }));
    await screen.findByRole("heading", { name: "Documento — frente" });
    expect(await screen.findByRole("button", { name: "Capturar frente" })).toBeInTheDocument();
    expect(document.body.textContent).not.toMatch(/anverso|reverso/i);
    await waitFor(() => expect(screen.getByRole("button", { name: "Capturar frente" })).toBeEnabled());
    fireEvent.click(screen.getByRole("button", { name: "Capturar frente" }));
    fireEvent.click(await screen.findByRole("button", { name: "Confirmar" }));
    await screen.findByRole("heading", { name: "Documento — parte de atrás" });
    expect(await screen.findByRole("button", { name: "Capturar parte de atrás" })).toBeInTheDocument();
    expect(document.body.textContent).not.toMatch(/anverso|reverso/i);
  });
});

describe("firma: lienzo", () => {
  it("el contenedor del lienzo es #eef5ff y el lienzo se funde con él (la imagen enviada sigue blanca)", async () => {
    const { SignaturePad } = await import("@/app/verificacion/[token]/_components/SignaturePad");
    render(<SignaturePad onChange={vi.fn()} />);
    const canvas = screen.getByLabelText(/Lienzo para trazar tu firma/);
    expect(canvas.parentElement).toHaveClass("bg-[#eef5ff]", "border-dashed");
    expect(canvas).toHaveClass("mix-blend-multiply");
  });
});
