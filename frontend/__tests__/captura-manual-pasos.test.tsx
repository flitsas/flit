import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { CapturaManualFlow } from "@/app/verificacion/[token]/_components/CapturaManualFlow";
import { StepBar } from "@/app/verificacion/[token]/_components/StepBar";
import {
  initialStepsState,
  progressText,
  statusOf,
  stepsReducer,
} from "@/lib/captura-manual/steps";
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
    postHelp: vi.fn().mockResolvedValue({ solicitudId: "s1", ticketId: null, reenvio: false }),
    ...over,
  };
}

describe("stepsReducer", () => {
  it("avanza marcando el paso completado", () => {
    const s = stepsReducer(initialStepsState, { type: "next" });
    expect(s.current).toBe(1);
    expect(s.completed).toEqual([0]);
    expect(statusOf(s, 0)).toBe("done");
    expect(statusOf(s, 1)).toBe("active");
    expect(statusOf(s, 2)).toBe("pending");
  });

  it("retrocede y des-completa el paso al que vuelve", () => {
    let s = initialStepsState;
    s = stepsReducer(s, { type: "next" });
    s = stepsReducer(s, { type: "next" });
    s = stepsReducer(s, { type: "back" });
    expect(s.current).toBe(1);
    expect(s.completed).toEqual([0]);
  });

  it("goto salta a un paso anterior des-completando los siguientes y rechaza índices inválidos", () => {
    let s = initialStepsState;
    for (let i = 0; i < 4; i++) s = stepsReducer(s, { type: "next" });
    s = stepsReducer(s, { type: "goto", index: 2 });
    expect(s.current).toBe(2);
    expect(s.completed).toEqual([0, 1]);
    expect(stepsReducer(s, { type: "goto", index: 9 })).toBe(s);
  });

  it("no retrocede del primer paso", () => {
    expect(stepsReducer(initialStepsState, { type: "back" })).toBe(initialStepsState);
  });

  it("termina al completar el quinto paso y ya no avanza", () => {
    let s = initialStepsState;
    for (let i = 0; i < 5; i++) s = stepsReducer(s, { type: "next" });
    expect(s.finished).toBe(true);
    expect(s.completed).toHaveLength(5);
    expect(stepsReducer(s, { type: "next" })).toBe(s);
  });

  it("anuncia «Paso N de 5»", () => {
    expect(progressText(initialStepsState)).toBe("Paso 1 de 5: Datos");
    expect(progressText(stepsReducer(initialStepsState, { type: "next" }))).toBe("Paso 2 de 5: Rostro");
  });
});

describe("StepBar", () => {
  it("muestra las 5 etiquetas, el activo con aria-current y el completado con check", () => {
    const s = stepsReducer(initialStepsState, { type: "next" });
    render(<StepBar state={s} />);
    for (const l of ["Datos", "Rostro", "Frente", "Atrás", "Firma"]) {
      expect(screen.getByText(l)).toBeInTheDocument();
    }
    const items = screen.getAllByRole("listitem");
    expect(items).toHaveLength(5);
    expect(items[1]).toHaveAttribute("aria-current", "step");
    expect(items[0]).toHaveTextContent("Paso 1 de 5: Datos, completado");
    expect(items[1]).toHaveTextContent("Paso 2 de 5: Rostro, actual");
    expect(items[2]).toHaveTextContent("Paso 3 de 5: Frente, pendiente");
    expect(within(items[0]).getByTestId("insignia-completado")).toBeInTheDocument();
    expect(screen.getByRole("status")).toHaveTextContent("Paso 2 de 5: Rostro");
  });
});

describe("CapturaManualFlow", () => {
  it("con sesión válida muestra la barra y avanza de paso", async () => {
    render(<CapturaManualFlow token="ok" client={fakeClient()} />);
    expect(await screen.findByRole("navigation", { name: /progreso/i })).toBeInTheDocument();
    // Un logo por tema (HU #14485): el de tinta se oculta en oscuro y el blanco solo se ve en oscuro; jsdom no
    // aplica `hidden`, así que aquí se ven los dos.
    const logos = screen.getAllByAltText("FLIT");
    expect(logos).toHaveLength(2);
    expect(logos[0]).toHaveClass("dark:hidden");
    expect(logos[1]).toHaveClass("hidden", "dark:block");
    expect(screen.queryByText("Verify")).not.toBeInTheDocument();
    // Cabecera (Épica #14777): producto en negrita a la izquierda y logo FLIT a la derecha, sin «Verify».
    const header = screen.getByRole("banner");
    expect(within(header).getByTestId("cabecera-producto")).toHaveTextContent("FLIT 2.0");
    expect(within(header).getByTestId("cabecera-producto")).toHaveClass("font-bold");
    expect(within(header).getAllByRole("img")).toHaveLength(2);
    for (const logo of logos) expect(logo).toHaveClass("h-10");
    fireEvent.click(screen.getByRole("checkbox"));
    fireEvent.click(screen.getByRole("button", { name: "Iniciar verificación" }));
    await screen.findByRole("heading", { name: "Verificación facial" });
    expect(screen.getAllByRole("listitem")[0]).toHaveTextContent("Datos, completado");
  });

  it.each([
    [410, "expirada", "Este enlace venció"],
    [410, "reemplazado", "Este enlace fue reemplazado"],
    [409, "estado_invalido", "Este enlace ya no se puede usar"],
    [404, "not_found", "No encontramos este enlace"],
  ])("estado terminal %s %s sin mostrar pasos ni datos", async (status, code, title) => {
    const client = fakeClient({
      getManualCapture: vi.fn().mockRejectedValue(new ManualCaptureError(status, code, "x")),
    });
    render(<CapturaManualFlow token="t" client={client} />);
    expect(await screen.findByRole("heading", { name: title })).toBeInTheDocument();
    expect(screen.queryByRole("navigation")).not.toBeInTheDocument();
    expect(screen.queryByText(/Persona de Prueba/)).not.toBeInTheDocument();
    if (code === "not_found" || code === "reemplazado") {
      // Sin validación posible: correo de soporte como texto, sin botón.
      expect(screen.queryByRole("button", { name: "¿Problemas? Solicita ayuda" })).not.toBeInTheDocument();
      expect(screen.getByText("soporte@flitsas.com")).toBeInTheDocument();
    } else {
      expect(screen.getByRole("button", { name: "¿Problemas? Solicita ayuda" })).toBeInTheDocument();
    }
    expect(screen.queryByText(/¿Problemas\? Escríbele/)).not.toBeInTheDocument();
    expect(screen.queryByText(/Pídele a FLIT/)).not.toBeInTheDocument();
  });

  it("un fallo de red ofrece reintentar y recupera", async () => {
    const get = vi.fn().mockRejectedValueOnce(new TypeError("net")).mockResolvedValue(VIEW);
    render(<CapturaManualFlow token="t" client={fakeClient({ getManualCapture: get })} />);
    fireEvent.click(await screen.findByRole("button", { name: "Reintentar" }));
    await waitFor(() => expect(screen.getByRole("navigation")).toBeInTheDocument());
    expect(get).toHaveBeenCalledTimes(2);
  });
});
