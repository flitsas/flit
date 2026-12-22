import { fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { CapturaManualFlow } from "@/app/verificacion/[token]/_components/CapturaManualFlow";
import { StepBar } from "@/app/verificacion/[token]/_components/StepBar";
import { BRAND_BTN } from "@/lib/captura-manual/styles";
import type { ManualCaptureClient } from "@/lib/captura-manual/types";

const client: ManualCaptureClient = {
  getManualCapture: vi.fn().mockResolvedValue({
    fullName: "Persona de Prueba",
    documentType: "CC",
    documentNumber: "1000000000",
    productName: "FLIT 2.0",
    expiresAt: "2030-01-01T00:00:00Z",
    consentTextVersion: "manual-ley1581-v2",
  }),
  postConsent: vi.fn().mockResolvedValue(undefined),
  submit: vi.fn().mockResolvedValue({ status: "pendiente_revision_manual" }),
  postHelp: vi.fn().mockResolvedValue({ solicitudId: "s", ticketId: null, reenvio: false }),
};

describe("botones azules de la captura manual (texto blanco, como Kyverum)", () => {
  it("la clase compartida usa texto blanco, bold y 16px sobre el azul de marca", () => {
    expect(BRAND_BTN).toContain("bg-flit-brand");
    expect(BRAND_BTN).toContain("text-white");
    expect(BRAND_BTN).toContain("text-base");
    expect(BRAND_BTN).toContain("font-bold");
    expect(BRAND_BTN).not.toContain("text-flit-primary");
  });

  it("«Iniciar verificación» usa texto blanco", async () => {
    render(<CapturaManualFlow token="ok" client={client} />);
    const btn = await screen.findByRole("button", { name: "Iniciar verificación" });
    expect(btn).toHaveClass("bg-flit-brand", "text-white", "font-bold");
    expect(btn).not.toHaveClass("text-flit-primary");
    fireEvent.click(screen.getByRole("checkbox"));
  });

  it("la barra de pasos usa el avance del UI Kit 2026: hecho, actual y pendiente", () => {
    render(<StepBar state={{ current: 2, completed: [0, 1], finished: false }} />);
    // Épica #14777: íconos con anillo (activo), insignia ✓ (hecho) y atenuado (pendiente); el color sale de `.kyv-paso[data-estado]`.
    const pasos = screen.getAllByRole("listitem");
    expect(pasos.map((li) => li.getAttribute("data-estado"))).toEqual(["hecho", "hecho", "actual", "pendiente", "pendiente"]);
    for (const li of pasos) expect(li).toHaveClass("kyv-paso");
    expect(pasos[0].querySelector(".kyv-paso__icono svg")).not.toBeNull();
    expect(screen.getAllByTestId("insignia-completado")).toHaveLength(2);
    expect(screen.getByText("Frente")).toHaveClass("kyv-paso__etiqueta");
  });
});
