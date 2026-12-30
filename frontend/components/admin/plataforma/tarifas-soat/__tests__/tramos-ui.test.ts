// HU #15300 §5 — rango, lectura de cilindraje y cruce de tramos.
// Uso de ejemplo: describirRango({ minCc: 0, maxCc: 7 }) → "0 a 7 cc"
import { describe, expect, it } from "vitest";
import { buscarCruce, describirRango, leerCilindraje } from "../tramos-ui";
import { alto, tramo } from "./servidor-soat";

const banda = (t: ReturnType<typeof tramo>) => ({ ...t, hasTariffs: false });

describe("tramos-ui", () => {
  it.each([
    [0, 7, "0 a 7 cc"],
    [8, null, "8 cc en adelante"],
    [9, 9, "9 cc"],
    [1234, 99999, "1.234 a 99.999 cc"],
  ])("describe el rango de %s a %s", (minCc, maxCc, esperado) => {
    expect(describirRango({ minCc, maxCc })).toBe(esperado);
  });

  it.each([
    ["0", 0],
    ["99999", 99999],
    [" 12 ", 12],
    ["", null],
    ["  ", null],
  ])("lee «%s»", (texto, esperado) => expect(leerCilindraje(texto)).toBe(esperado));

  it.each(["1.234", "1,5", "-1", "+1", "12cc", "100000", "1 2", "1e3"])("rechaza «%s» sin filtrarlo", (texto) => {
    expect(leerCilindraje(texto)).toBe("invalido");
  });

  it("encuentra el tramo activo que se cruza; ignora el mismo, los inactivos y los huecos", () => {
    const lista = [banda(tramo()), banda(alto({ minCc: 20 }))];
    expect(buscarCruce(lista, { minCc: 7, maxCc: 9 })?.id).toBe("b1");
    expect(buscarCruce(lista, { minCc: 8, maxCc: null })?.id).toBe("b2");
    expect(buscarCruce(lista, { minCc: 8, maxCc: 19 })).toBeUndefined();
    expect(buscarCruce(lista, { id: "b1", minCc: 0, maxCc: 9 })).toBeUndefined();
    expect(buscarCruce([banda(tramo({ isActive: false }))], { minCc: 0, maxCc: 1 })).toBeUndefined();
  });
});
