import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { render, waitFor } from "@testing-library/react";
import { LimpiarVisorRetirado } from "./LimpiarVisorRetirado";

describe("LimpiarVisorRetirado (Bug #14912)", () => {
  const borrarCache = vi.fn(async () => true);

  beforeEach(() => {
    window.localStorage.clear();
    borrarCache.mockClear();
    vi.stubGlobal("caches", { delete: borrarCache });
  });
  afterEach(() => {
    vi.unstubAllGlobals();
    Reflect.deleteProperty(navigator, "serviceWorker");
  });

  it("sin registros no falla y borra la caché", async () => {
    Object.defineProperty(navigator, "serviceWorker", {
      configurable: true,
      value: { getRegistrations: vi.fn(async () => []) },
    });
    render(<LimpiarVisorRetirado />);
    await waitFor(() => expect(borrarCache).toHaveBeenCalled());
  });

  it("si getRegistrations rechaza no lanza y reintentará en la próxima carga", async () => {
    const getRegistrations = vi.fn(async () => {
      throw new Error("denegado");
    });
    Object.defineProperty(navigator, "serviceWorker", { configurable: true, value: { getRegistrations } });
    render(<LimpiarVisorRetirado />);
    await waitFor(() => expect(getRegistrations).toHaveBeenCalled());
    await Promise.resolve();
    expect(window.localStorage.getItem("flit.visor-documento.limpio")).toBeNull();
  });
});
