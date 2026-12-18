import { afterEach, describe, expect, it, vi } from "vitest";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";

import { MotivoRechazoCelda } from "@/components/shared/MotivoRechazoCelda";

const LARGO =
  "Falta el certificado de tradición.\nAdemás la cédula del comprador está ilegible por ambos lados.";

/** jsdom no mide: simulamos si el texto se corta (scrollHeight > clientHeight). */
function simularMedidas(cortado: boolean) {
  vi.spyOn(HTMLElement.prototype, "scrollHeight", "get").mockReturnValue(cortado ? 80 : 20);
  vi.spyOn(HTMLElement.prototype, "clientHeight", "get").mockReturnValue(40);
}

const pintar = (motivo: string | null, rechazado = true) =>
  render(
    <MotivoRechazoCelda
      rechazado={rechazado}
      motivo={motivo}
      testIdPrefix="t"
      rechazadoPor="Ana Pérez"
      rechazadoEn="10/12/2026 09:30"
    />,
  );

afterEach(() => vi.restoreAllMocks());

describe("MotivoRechazoCelda", () => {
  it("no rechazado: «—»; sin motivo: «Sin motivo registrado»", () => {
    const { container, rerender } = pintar("x", false);
    expect(container).toHaveTextContent("—");
    rerender(<MotivoRechazoCelda rechazado motivo={null} testIdPrefix="t" />);
    expect(screen.getByText("Sin motivo registrado")).toBeInTheDocument();
  });

  it("motivo corto: se ve entero y no hay botón «Ver completo»", () => {
    simularMedidas(false);
    pintar("Falta el SOAT");
    expect(screen.getByTestId("t-motivo-rechazo")).toHaveTextContent("Falta el SOAT");
    expect(screen.queryByRole("button", { name: "Ver completo" })).not.toBeInTheDocument();
  });

  it("motivo largo: 2 líneas, title con el texto y botón «Ver completo»", () => {
    simularMedidas(true);
    pintar(LARGO);
    const texto = screen.getByTestId("t-motivo-rechazo");
    expect(texto.className).toContain("line-clamp-2");
    expect(texto).toHaveAttribute("title", LARGO);
    expect(screen.getByRole("button", { name: "Ver completo" })).toBeInTheDocument();
  });

  it("abre la ventanita con el texto completo y el autor, foco en Cerrar, y Cerrar devuelve el foco", async () => {
    simularMedidas(true);
    pintar(LARGO);
    const ver = screen.getByRole("button", { name: "Ver completo" });
    await userEvent.click(ver);
    const dialogo = screen.getByRole("dialog", { name: "Motivo del rechazo" });
    expect(screen.getByTestId("t-motivo-rechazo-completo").textContent).toBe(LARGO);
    expect(dialogo).toHaveTextContent("Rechazado por Ana Pérez · 10/12/2026 09:30");
    const cerrar = screen.getByRole("button", { name: "Cerrar" });
    expect(cerrar).toHaveFocus();
    await userEvent.click(cerrar);
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(ver).toHaveFocus();
  });

  it("Escape cierra la ventanita y devuelve el foco al botón", async () => {
    simularMedidas(true);
    pintar(LARGO);
    const ver = screen.getByRole("button", { name: "Ver completo" });
    await userEvent.click(ver);
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    await userEvent.keyboard("{Escape}");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(ver).toHaveFocus();
  });

  it("la ventanita se pinta en un portal a document.body (no dentro de la celda) y cierra con clic fuera", async () => {
    simularMedidas(true);
    const { container } = pintar(LARGO);
    await userEvent.click(screen.getByRole("button", { name: "Ver completo" }));
    const dialogo = screen.getByRole("dialog", { name: "Motivo del rechazo" });
    expect(container.contains(dialogo)).toBe(false);
    expect(dialogo.parentElement).toBe(document.body);
    expect(dialogo.className).toContain("fixed");
    await userEvent.click(document.body);
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });
});
