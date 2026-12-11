// Épica #14777: prueba de vida dentro del paso Rostro. Detector simulado (el yaw lo fija la prueba): sin MediaPipe en jsdom.
import { act, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi, type Mock } from "vitest";
import { CapturaManualFlow } from "@/app/verificacion/[token]/_components/CapturaManualFlow";
import { PruebaVida, type ResultadoVida } from "@/app/verificacion/[token]/_components/PruebaVida";
import { createHttpClient } from "@/lib/captura-manual/client";
import type { EstimadorGiro, MotorVida } from "@/lib/captura-manual/pruebaVida";
import type { ManualCaptureClient, ManualCaptureView } from "@/lib/captura-manual/types";
import type { MotorFotos } from "@/lib/captura-manual/validacionFotos";

const VIEW: ManualCaptureView = {
  fullName: "Persona de Prueba",
  documentType: "CC",
  documentNumber: "1000000000",
  productName: "FLIT 2.0",
  expiresAt: "2030-01-01T00:00:00Z",
  consentTextVersion: "manual-ley1581-v2",
};

/** Yaw que devuelve el detector simulado (positivo = derecha de la persona; null = sin rostro). */
let yaw: number | null = 0;
let cerrado: Mock;

function motorVida(opts: { falla?: boolean; disponible?: boolean } = {}): MotorVida {
  return {
    disponible: () => opts.disponible ?? true,
    cargar: vi.fn(async (): Promise<EstimadorGiro> => {
      if (opts.falla) throw new Error("no carga");
      return { estimar: () => yaw, cerrar: cerrado };
    }),
  };
}

function motor(vida?: MotorVida): MotorFotos {
  return {
    rostros: vi.fn(async () => ({ imgW: 1280, imgH: 720, cajas: [{ x: 540, y: 210, w: 200, h: 260 }] })),
    hayCodigo: vi.fn(async () => true),
    hayDocumento: vi.fn(async () => true),
    precargar: vi.fn(),
    vida,
  };
}

function fakeClient(submit: Mock = vi.fn().mockResolvedValue({ status: "pendiente_revision_manual" })): ManualCaptureClient {
  return {
    getManualCapture: vi.fn().mockResolvedValue(VIEW),
    postConsent: vi.fn().mockResolvedValue(undefined),
    submit,
    postHelp: vi.fn(),
  };
}

beforeEach(() => {
  yaw = 0;
  cerrado = vi.fn();
  const track = { stop: vi.fn() };
  const gum = vi.fn(() => Promise.resolve({ getTracks: () => [track] } as unknown as MediaStream));
  Object.defineProperty(navigator, "mediaDevices", { configurable: true, value: { getUserMedia: gum } });
  HTMLMediaElement.prototype.play = vi.fn(() => Promise.resolve());
  Object.defineProperty(window, "isSecureContext", { configurable: true, value: true });
  Object.defineProperty(HTMLVideoElement.prototype, "videoWidth", { configurable: true, get: () => 1280 });
  Object.defineProperty(HTMLVideoElement.prototype, "videoHeight", { configurable: true, get: () => 720 });
  HTMLCanvasElement.prototype.getContext = vi.fn(() => ({
    drawImage: vi.fn(),
    fillRect: vi.fn(),
    beginPath: vi.fn(),
    moveTo: vi.fn(),
    lineTo: vi.fn(),
    stroke: vi.fn(),
  })) as never;
  HTMLCanvasElement.prototype.toBlob = vi.fn(function (this: HTMLCanvasElement, cb: BlobCallback, type?: string) {
    cb(new Blob(["sintetico"], { type }));
  }) as never;
  URL.createObjectURL = vi.fn(() => "blob:preview");
  URL.revokeObjectURL = vi.fn();
});

afterEach(() => {
  Reflect.deleteProperty(navigator, "mediaDevices");
  vi.restoreAllMocks();
});

async function capturar(label: RegExp) {
  const btn = screen.getByRole("button", { name: label });
  await waitFor(() => expect(btn).toBeEnabled());
  fireEvent.click(btn);
  await waitFor(() => expect(screen.queryByText("Revisando tu foto…")).not.toBeInTheDocument());
}

function sign() {
  const canvas = screen.getByLabelText(/Lienzo para trazar tu firma/);
  fireEvent.pointerDown(canvas, { pointerId: 1, clientX: 5, clientY: 5, button: 0 });
  fireEvent.pointerMove(canvas, { pointerId: 1, clientX: 40, clientY: 20 });
  fireEvent.pointerUp(canvas, { pointerId: 1 });
}

async function aPruebaDeVida(m: MotorFotos, client = fakeClient()) {
  render(<CapturaManualFlow token="ok" client={client} motorFotos={m} />);
  fireEvent.click(await screen.findByRole("checkbox"));
  fireEvent.click(screen.getByRole("button", { name: "Iniciar verificación" }));
  await screen.findByRole("heading", { name: "Verificación facial" });
  await capturar(/Capturar rostro/);
  fireEvent.click(screen.getByRole("button", { name: "Confirmar" }));
}

async function terminarFlujo() {
  await screen.findByRole("heading", { name: "Documento — frente" });
  await capturar(/Capturar frente/);
  fireEvent.click(screen.getByRole("button", { name: "Confirmar" }));
  await screen.findByRole("heading", { name: "Documento — parte de atrás" });
  await capturar(/Capturar parte de atrás/);
  fireEvent.click(screen.getByRole("button", { name: "Confirmar" }));
  await screen.findByRole("heading", { name: "Autorización de trámite digital" });
  sign();
  const firmar = screen.getByRole("button", { name: /Firmar y autorizar/ });
  await waitFor(() => expect(firmar).toBeEnabled());
  fireEvent.click(firmar);
}

describe("prueba de vida en el paso Rostro", () => {
  it("tras confirmar el rostro muestra la sub-pantalla con el texto y la instrucción, sin botón de captura", async () => {
    await aPruebaDeVida(motor(motorVida()));
    expect(await screen.findByRole("heading", { name: "Prueba de vida" })).toBeInTheDocument();
    expect(
      screen.getByText("Para confirmar que eres tú en este momento, gira la cabeza cuando se te indique. Tomamos una foto en cada giro."),
    ).toBeInTheDocument();
    const instruccion = await screen.findByText("Gira la cabeza despacio hacia tu derecha");
    expect(instruccion.closest("[aria-live]")).toHaveAttribute("aria-live", "polite");
    expect(instruccion.closest("[aria-live]")).toHaveClass("font-bold");
    expect(screen.queryByRole("button", { name: /Capturar/ })).not.toBeInTheDocument();
  });

  it("captura automática: derecha, luego izquierda, y el flujo sigue al frente; el envío lleva las dos fotos y vida verificada", async () => {
    const submit = vi.fn().mockResolvedValue({ status: "pendiente_revision_manual" });
    await aPruebaDeVida(motor(motorVida()), fakeClient(submit));
    await screen.findByText("Gira la cabeza despacio hacia tu derecha");
    yaw = 0.7;
    await screen.findByText("Gira la cabeza despacio hacia tu izquierda", undefined, { timeout: 3000 });
    // Sigue mirando a la derecha: no cuenta como el segundo giro.
    await act(async () => {
      await new Promise((r) => setTimeout(r, 500));
    });
    expect(screen.queryByRole("heading", { name: "Documento — frente" })).not.toBeInTheDocument();
    yaw = -0.7;
    await terminarFlujo();
    await waitFor(() => expect(submit).toHaveBeenCalledTimes(1));
    const files = submit.mock.calls[0][1] as Record<string, Blob>;
    expect(Object.keys(files).sort()).toEqual(["anverso", "firma", "reverso", "rostro", "vidaDerecha", "vidaIzquierda"]);
    expect(submit.mock.calls[0][2].vida).toEqual({ estado: "verificada", motivo: null });
    expect(cerrado).toHaveBeenCalled(); // el detector se libera al terminar
  });

  it("un giro hacia el lado contrario no avanza ni captura", async () => {
    await aPruebaDeVida(motor(motorVida()));
    await screen.findByText("Gira la cabeza despacio hacia tu derecha");
    yaw = -0.9; // izquierda
    await act(async () => {
      await new Promise((r) => setTimeout(r, 600));
    });
    expect(screen.getByText("Gira la cabeza despacio hacia tu derecha")).toBeInTheDocument();
  });

  it("sin soporte del motor (no disponible): continúa directo, sin sub-pantalla, y envía vida no verificada / sin_soporte", async () => {
    const submit = vi.fn().mockResolvedValue({ status: "pendiente_revision_manual" });
    await aPruebaDeVida(motor(motorVida({ disponible: false })), fakeClient(submit));
    await screen.findByRole("heading", { name: "Documento — frente" });
    expect(screen.queryByRole("heading", { name: "Prueba de vida" })).not.toBeInTheDocument();
    await terminarFlujo();
    await waitFor(() => expect(submit).toHaveBeenCalledTimes(1));
    expect(submit.mock.calls[0][2].vida).toEqual({ estado: "no_verificada", motivo: "sin_soporte" });
    expect(Object.keys(submit.mock.calls[0][1] as object)).not.toContain("vidaDerecha");
  });

  it("si el detector no carga: continúa solo, como sin_soporte", async () => {
    const submit = vi.fn().mockResolvedValue({ status: "pendiente_revision_manual" });
    await aPruebaDeVida(motor(motorVida({ falla: true })), fakeClient(submit));
    await screen.findByRole("heading", { name: "Documento — frente" });
    await terminarFlujo();
    await waitFor(() => expect(submit).toHaveBeenCalledTimes(1));
    expect(submit.mock.calls[0][2].vida).toEqual({ estado: "no_verificada", motivo: "sin_soporte" });
  });

  it("el motor sin capacidad de vida (sin la propiedad) también la omite", async () => {
    await aPruebaDeVida(motor(undefined));
    await screen.findByRole("heading", { name: "Documento — frente" });
  });
});

describe("PruebaVida: tiempo límite y 3 intentos", () => {
  const CFG = { umbral: 0.35, framesEstables: 3, tiempoLimiteMs: 250, maxIntentos: 3 } as const;

  it("tras 3 intentos sin giro ofrece «Continuar» y termina como no verificada / giro_no_detectado", async () => {
    const onTerminar = vi.fn<(r: ResultadoVida) => void>();
    render(<PruebaVida motor={motorVida()} onTerminar={onTerminar} config={CFG} />);
    await screen.findByText("Gira la cabeza despacio hacia tu derecha");
    const continuar = await screen.findByRole("button", { name: "Continuar" }, { timeout: 4000 });
    expect(screen.getAllByText("No pudimos ver el giro de tu cabeza.").length).toBeGreaterThan(0);
    expect(onTerminar).not.toHaveBeenCalled();
    fireEvent.click(continuar);
    expect(onTerminar).toHaveBeenCalledTimes(1);
    expect(onTerminar.mock.calls[0][0]).toEqual({ resultado: { estado: "no_verificada", motivo: "giro_no_detectado" } });
  });

  it("si el primer giro sí se logra y el segundo falla, conserva la foto tomada", async () => {
    const onTerminar = vi.fn<(r: ResultadoVida) => void>();
    render(<PruebaVida motor={motorVida()} onTerminar={onTerminar} config={CFG} />);
    await screen.findByText("Gira la cabeza despacio hacia tu derecha");
    yaw = 0.8;
    await screen.findByText("Gira la cabeza despacio hacia tu izquierda", undefined, { timeout: 3000 });
    yaw = 0;
    fireEvent.click(await screen.findByRole("button", { name: "Continuar" }, { timeout: 4000 }));
    const r = onTerminar.mock.calls[0][0];
    expect(r.resultado).toEqual({ estado: "no_verificada", motivo: "giro_no_detectado" });
    expect(r.derecha).toBeInstanceOf(Blob);
    expect(r.izquierda).toBeUndefined();
  });

  it("entre intentos avisa en una región viva y muestra el número de intento", async () => {
    render(<PruebaVida motor={motorVida()} onTerminar={vi.fn()} config={CFG} />);
    await screen.findByText(/intento 2 de 3/, undefined, { timeout: 3000 });
    expect(screen.getAllByText("No alcanzamos a ver el giro. Inténtalo de nuevo.").length).toBeGreaterThan(0);
  });
});

describe("envío HTTP con las fotos de la prueba de vida", () => {
  it("agrega vida_derecha y vida_izquierda como JPEG solo cuando existen", async () => {
    const fetchImpl = vi.fn(async () => new Response(JSON.stringify({ status: "ok" }), { status: 200 }));
    const client = createHttpClient(fetchImpl as unknown as typeof fetch);
    const b = (t: string) => new Blob(["x"], { type: t });
    const base = { rostro: b("image/jpeg"), anverso: b("image/jpeg"), reverso: b("image/jpeg"), firma: b("image/png") };
    const vida = { estado: "verificada" as const, motivo: null };
    const validacion = {
      rostro: vida,
      anverso: vida,
      reverso: vida,
      vida,
    };
    await client.submit("tok", { ...base, vidaDerecha: b("image/jpeg"), vidaIzquierda: b("image/jpeg") }, validacion);
    const form = (fetchImpl.mock.calls[0] as unknown as [string, { body: FormData }])[1].body;
    expect((form.get("vida_derecha") as File).name).toBe("vida_derecha.jpg");
    expect((form.get("vida_izquierda") as File).name).toBe("vida_izquierda.jpg");
    expect(JSON.parse(form.get("validacionFotos") as string).vida).toEqual({ estado: "verificada", motivo: null });

    await client.submit("tok", base, { ...validacion, vida: { estado: "no_verificada", motivo: "giro_no_detectado" } });
    const sin = (fetchImpl.mock.calls[1] as unknown as [string, { body: FormData }])[1].body;
    expect(sin.has("vida_derecha")).toBe(false);
    expect(sin.has("vida_izquierda")).toBe(false);
    expect(JSON.parse(sin.get("validacionFotos") as string).vida).toEqual({ estado: "no_verificada", motivo: "giro_no_detectado" });
  });
});
