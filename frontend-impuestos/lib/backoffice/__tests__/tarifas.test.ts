import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  ERRORES_TARIFAS,
  RUTAS_TARIFAS,
  aniosCatalogo,
  entradaDeCatalogo,
  guardarCatalogoTarifas,
  obtenerCatalogoTarifas,
  validarCatalogoTarifas,
  type CatalogoTarifas,
} from "@/lib/backoffice/tarifas";

// Uso de ejemplo: obtenerCatalogoTarifas(2027) → GET /api/v1/impuestos/backoffice/tarifas/2027 (CatalogoTarifas, contrato
// impuestos.v1.yaml 1.4.0, G1). guardarCatalogoTarifas(2027, entrada) → PUT con CatalogoTarifasEntrada (sin anio ni
// validado: additionalProperties false). validarCatalogoTarifas(2027) → POST …/validar sin cuerpo.

const CATALOGO: CatalogoTarifas = {
  anio: 2027,
  validado: true,
  validadoPor: "Área tributaria",
  validadoEn: "2026-12-10T15:00:00Z",
  tarifas: [{ avaluoDesde: 0, avaluoHasta: 50_000_000, tarifaMilaje: 15, fuente: "Ordenanza 1" }],
  beneficios: [{ codigo: "ELEC", descripcion: "Vehículo eléctrico", porcentaje: 50, fuente: "Ley 1964" }],
  ipc: { optimista: 0.03, base: 0.04, conservador: 0.06 },
  depreciacion: 0.08,
};

let fetchMock: ReturnType<typeof vi.fn>;
beforeEach(() => {
  fetchMock = vi.fn(async () => Response.json(CATALOGO));
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => vi.unstubAllGlobals());

const llamada = (i = 0) => {
  const [url, init] = fetchMock.mock.calls[i] as [string, RequestInit];
  return { url, method: init?.method ?? "GET", body: init?.body ? JSON.parse(String(init.body)) : undefined };
};

describe("lib/backoffice/tarifas — rutas y cuerpos del contrato 1.4.0 (G1)", () => {
  it("las rutas son las del yaml, con el año en la ruta y sin ?empresa=", () => {
    expect(RUTAS_TARIFAS.catalogo(2027)).toBe("/backoffice/tarifas/2027");
    expect(RUTAS_TARIFAS.validar(2027)).toBe("/backoffice/tarifas/2027/validar");
  });

  it("obtener hace GET /backoffice/tarifas/{anio} y devuelve el catálogo", async () => {
    const r = await obtenerCatalogoTarifas(2027);
    expect(llamada().url).toBe("/api/v1/impuestos/backoffice/tarifas/2027");
    expect(llamada().method).toBe("GET");
    expect(r.validado).toBe(true);
  });

  it("guardar hace PUT con solo tarifas, beneficios, ipc y depreciación (sin anio ni validado)", async () => {
    await guardarCatalogoTarifas(2027, entradaDeCatalogo(CATALOGO));
    const { url, method, body } = llamada();
    expect(url).toBe("/api/v1/impuestos/backoffice/tarifas/2027");
    expect(method).toBe("PUT");
    expect(Object.keys(body).sort()).toEqual(["beneficios", "depreciacion", "ipc", "tarifas"]);
    expect(body.tarifas[0]).toEqual({ avaluoDesde: 0, avaluoHasta: 50_000_000, tarifaMilaje: 15, fuente: "Ordenanza 1" });
  });

  it("validar hace POST …/validar sin cuerpo", async () => {
    await validarCatalogoTarifas(2027);
    const { url, method, body } = llamada();
    expect(url).toBe("/api/v1/impuestos/backoffice/tarifas/2027/validar");
    expect(method).toBe("POST");
    expect(body).toBeUndefined();
  });

  it("los errores usan los literales de x-flit-literales.errores", () => {
    expect(ERRORES_TARIFAS.FUENTE_REQUERIDA).toBe("La fuente es obligatoria");
    expect(ERRORES_TARIFAS.TARIFA_INVALIDA).toBe("Una tarifa no es válida.");
    expect(ERRORES_TARIFAS.CATALOGO_VACIO).toBe("El catálogo no tiene tarifas.");
  });

  it("los años del selector van del anterior al actual hasta dos después, dentro de 2000–2100", () => {
    expect(aniosCatalogo(2026)).toEqual([2025, 2026, 2027, 2028]);
    expect(aniosCatalogo(2100)).toEqual([2099, 2100]);
  });
});
