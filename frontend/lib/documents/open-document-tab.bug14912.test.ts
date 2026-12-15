import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  borrarVisorDocumento,
  limpiarVisorDocumentoRetirado,
  VISOR_DOCUMENTO_CACHE,
  VISOR_DOCUMENTO_SCOPE,
} from "./open-document-tab";

// Uso de ejemplo: al cargar la app, void limpiarVisorDocumentoRetirado() desregistra el service worker
// viejo del visor (Bug #14912); al cerrar sesión, borrarVisorDocumento() vacía su caché.

describe("Bug #14912 — limpieza del visor con service worker retirado", () => {
  const borrarCache = vi.fn(async () => true);
  const desregistrar = vi.fn(async () => true);
  const desregistrarAjeno = vi.fn(async () => true);

  beforeEach(() => {
    window.localStorage.clear();
    borrarCache.mockClear();
    desregistrar.mockClear();
    desregistrarAjeno.mockClear();
    vi.stubGlobal("caches", { delete: borrarCache });
    Object.defineProperty(navigator, "serviceWorker", {
      configurable: true,
      value: {
        getRegistrations: vi.fn(async () => [
          { scope: `http://localhost:3013${VISOR_DOCUMENTO_SCOPE}`, unregister: desregistrar },
          { scope: "http://localhost:3013/", unregister: desregistrarAjeno },
        ]),
      },
    });
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    Reflect.deleteProperty(navigator, "serviceWorker");
  });

  it("desregistra solo el worker con scope /visor-documento/ y borra la caché", async () => {
    await limpiarVisorDocumentoRetirado();
    expect(desregistrar).toHaveBeenCalledTimes(1);
    expect(desregistrarAjeno).not.toHaveBeenCalled();
    expect(borrarCache).toHaveBeenCalledWith(VISOR_DOCUMENTO_CACHE);
  });

  it("corre una sola vez por navegador", async () => {
    await limpiarVisorDocumentoRetirado();
    await limpiarVisorDocumentoRetirado();
    expect(desregistrar).toHaveBeenCalledTimes(1);
  });

  it("sin service workers ni caché no falla", async () => {
    Reflect.deleteProperty(navigator, "serviceWorker");
    vi.stubGlobal("caches", undefined);
    await expect(limpiarVisorDocumentoRetirado()).resolves.toBeUndefined();
  });

  it("borrarVisorDocumento borra la caché entera del visor (cierre de sesión)", () => {
    borrarVisorDocumento();
    expect(borrarCache).toHaveBeenCalledWith(VISOR_DOCUMENTO_CACHE);
  });
});
