import { afterEach, describe, expect, it } from "vitest";
import { cleanup, render, screen } from "@testing-library/react";
import { EnlaceFlotas, olvidarAppsCompartidas, urlFichaFlotas } from "../EnlaceFlotas";
import type { SuiteApp } from "../apps";

const app = (code: string, url: string, comingSoon = false): SuiteApp => ({ code, name: code, icon: "box", url, current: false, comingSoon });

afterEach(() => {
  cleanup();
  olvidarAppsCompartidas();
});

describe("urlFichaFlotas", () => {
  it("arma la ficha con la URL del producto y la placa normalizada", () => {
    expect(urlFichaFlotas([app("flotas", "https://dev.flotas.flitsas.online/")], "abc-123")).toBe("https://dev.flotas.flitsas.online/activos/vehiculo/ABC123");
  });
  it("no hay enlace sin Flotas, en «próximamente» o sin placa", () => {
    expect(urlFichaFlotas([app("impuestos", "https://x")], "ABC123")).toBeNull();
    expect(urlFichaFlotas([app("flotas", "https://x", true)], "ABC123")).toBeNull();
    expect(urlFichaFlotas([app("flotas", "https://x")], "  ")).toBeNull();
    expect(urlFichaFlotas(null, "ABC123")).toBeNull();
  });
});

describe("EnlaceFlotas", () => {
  it("muestra «Ver en Flotas» si el usuario tiene el producto", async () => {
    render(<EnlaceFlotas placa="ABC123" cargar={() => Promise.resolve([app("flotas", "https://flotas.flitsas.com")])} />);
    const enlace = await screen.findByRole("link", { name: "Ver en Flotas" });
    expect(enlace).toHaveAttribute("href", "https://flotas.flitsas.com/activos/vehiculo/ABC123");
  });
  it("no muestra nada si falla la carga", async () => {
    render(<EnlaceFlotas placa="ABC123" cargar={() => Promise.reject(new Error("x"))} />);
    await new Promise((r) => setTimeout(r, 20));
    expect(screen.queryByRole("link")).toBeNull();
  });
});
