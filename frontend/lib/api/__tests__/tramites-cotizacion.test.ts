// HU #15307 — cliente de la cotización contra el servidor simulado.
// Uso de ejemplo: await leerCotizacion("inst-1", { tenantId }) → QuoteDto, o null si nunca se cotizó
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  cotizacion,
  crearServidorCotizacion,
  json,
  rutaCotizacion,
} from "@/components/cotizacion/__tests__/servidor-cotizacion";
import { cotizarTramite, leerCotizacion } from "../tramites-cotizacion";

let servidor: ReturnType<typeof crearServidorCotizacion>;
beforeEach(() => {
  servidor = crearServidorCotizacion();
  vi.stubGlobal("fetch", servidor.fetch);
});
afterEach(() => vi.unstubAllGlobals());

const RUTA = rutaCotizacion();

describe("Leer la cotización", () => {
  it("devuelve la vigente y solo hace GET", async () => {
    servidor.estado.vigentes.set("inst-1", cotizacion());
    await expect(leerCotizacion("inst-1")).resolves.toEqual(cotizacion());
    expect(servidor.llamadas.map((l) => l.metodo)).toEqual(["GET"]);
  });

  it("solo cotizacion_no_encontrada significa «sin cotización» (CG-5)", async () => {
    await expect(leerCotizacion("inst-1")).resolves.toBeNull();
  });

  it.each([
    [404, { error: "tramite_no_encontrado" }],
    [404, undefined],
    [403, undefined],
    [500, { error: "cotizacion_no_encontrada" }],
  ])("%i %o es un error, no un vacío", async (status, cuerpo) => {
    servidor.fijas.set(`GET ${RUTA}`, () => json(status, cuerpo));
    await expect(leerCotizacion("inst-1")).rejects.toMatchObject({ status });
  });

  it("se puede cancelar", async () => {
    const control = new AbortController();
    await leerCotizacion("inst-1", { signal: control.signal });
    expect(servidor.fetch.mock.calls[0][1]?.signal).toBe(control.signal);
  });
});

describe("Cotizar", () => {
  it("envía solo el id de la vigente, o null la primera vez (A-33)", async () => {
    const primera = await cotizarTramite("inst-1", null);
    await cotizarTramite("inst-1", primera.id);
    expect(servidor.llamadas.map((l) => [l.metodo, l.ruta, l.cuerpo])).toEqual([
      ["POST", RUTA, { currentQuoteId: null }],
      ["POST", RUTA, { currentQuoteId: primera.id }],
    ]);
  });

  it.each([
    ["sin red", () => Promise.reject(new TypeError("Failed to fetch"))],
    ["con 504", () => json(504)],
  ])("%s no se reintenta solo: cada intento paga consultas (A-22)", async (_caso, respuesta) => {
    vi.useFakeTimers();
    try {
      servidor.fijas.set(`POST ${RUTA}`, respuesta);
      const resultado = expect(cotizarTramite("inst-1", null)).rejects.toThrow();
      await vi.advanceTimersByTimeAsync(5_000);
      await resultado;
      expect(servidor.contar("POST", RUTA)).toBe(1);
    } finally {
      vi.useRealTimers();
    }
  });

  it("conserva el código y la espera del 429", async () => {
    servidor.fijas.set(`POST ${RUTA}`, () => json(429, { error: "limite_cotizaciones", retryAfterSeconds: 30 }));
    await expect(cotizarTramite("inst-1", null)).rejects.toMatchObject({
      status: 429,
      problem: { error: "limite_cotizaciones", retryAfterSeconds: 30 },
    });
  });
});

it("GET y POST llevan el tenantId recibido (A-26)", async () => {
  await leerCotizacion("inst-1", { tenantId: "empresa-x" });
  await cotizarTramite("inst-1", null, "empresa-x");
  expect(servidor.llamadas.map((l) => l.tenant)).toEqual(["empresa-x", "empresa-x"]);
});
