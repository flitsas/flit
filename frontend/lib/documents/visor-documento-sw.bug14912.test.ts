import { readFileSync } from "node:fs";
import { join } from "node:path";
import { describe, expect, it, vi } from "vitest";

// Uso de ejemplo: los navegadores que aún tienen el service worker viejo lo actualizan a este, que se da de baja.

describe("Bug #14912 — service worker de auto-baja", () => {
  const codigo = readFileSync(join(process.cwd(), "public", "visor-documento-sw.js"), "utf8");

  function cargar() {
    const handlers: Record<string, (e: { waitUntil: (p: Promise<unknown>) => void }) => void> = {};
    const unregister = vi.fn(async () => true);
    const borrar = vi.fn(async () => true);
    const self = {
      skipWaiting: vi.fn(),
      registration: { unregister },
      addEventListener: (tipo: string, fn: (e: { waitUntil: (p: Promise<unknown>) => void }) => void) => {
        handlers[tipo] = fn;
      },
    };
    new Function("self", "caches", codigo)(self, { delete: borrar });
    return { handlers, unregister, borrar, self };
  }

  it("no intercepta peticiones (sin fetch)", () => {
    expect(cargar().handlers.fetch).toBeUndefined();
  });

  it("al activarse borra la caché del visor y se desregistra", async () => {
    const { handlers, unregister, borrar } = cargar();
    let espera: Promise<unknown> = Promise.resolve();
    handlers.activate({ waitUntil: (p) => (espera = p) });
    await espera;
    expect(borrar).toHaveBeenCalledWith("flit-visor-documento");
    expect(unregister).toHaveBeenCalledTimes(1);
  });

  it("se desregistra aunque borrar la caché falle", async () => {
    const handlers: Record<string, (e: { waitUntil: (p: Promise<unknown>) => void }) => void> = {};
    const unregister = vi.fn(async () => true);
    new Function("self", "caches", codigo)(
      { skipWaiting: vi.fn(), registration: { unregister }, addEventListener: (t: string, f: never) => (handlers[t] = f) },
      { delete: async () => Promise.reject(new Error("x")) },
    );
    let espera: Promise<unknown> = Promise.resolve();
    handlers.activate({ waitUntil: (p) => (espera = p) });
    await espera.catch(() => undefined);
    expect(unregister).toHaveBeenCalledTimes(1);
  });
});
