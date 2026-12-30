// HU #15318 — el porcentaje del avalúo se lee completo o se rechaza; nunca cambia de magnitud ni se recorta.
// Uso de ejemplo: interpretarPorcentaje("0,5") → { tipo: "valido", valor: 0.005 }
import { describe, expect, it } from "vitest";
import { interpretarPorcentaje, textoPorcentaje } from "../interpretar-porcentaje";

const FORMATO = "No se reconoce el porcentaje. Escribe un número de 0 a 100, por ejemplo 1,5.";

describe("interpretarPorcentaje", () => {
  it.each([
    ["1", 0.01], ["0,5", 0.005], ["0.5", 0.005], ["1 %", 0.01], ["1,5%", 0.015], [" 2 ", 0.02], ["\u00a03", 0.03],
    ["0", 0], ["100", 1], ["100,0000", 1], ["0,0001", 0.000001], ["1.2345", 0.012345], ["1,125", 0.01125], ["0.500", 0.005], ["1.25", 0.0125], ["7,07", 0.0707], ["33,3333", 0.333333],
  ])("«%s» se envía como %d", (texto, valor) => {
    expect(interpretarPorcentaje(texto)).toEqual({ tipo: "valido", valor });
  });

  it.each(["1,", ",5", "-1", "1.000,5", "1,5,5", "uno", "1 2", "1e2", "01", "1 por ciento", "1\t2", "1.000", "58.600", "100.000", "1.125", "1.000 %"])(
    "«%s» no se reconoce",
    (texto) => expect(interpretarPorcentaje(texto)).toEqual({ tipo: "error", mensaje: FORMATO }),
  );

  it.each(["100,0001", "101", "1000", "12345678901234567890"])("«%s» pasa de 100", (texto) => {
    expect(interpretarPorcentaje(texto)).toEqual({ tipo: "error", mensaje: "El porcentaje debe estar entre 0 y 100." });
  });

  it("más de 4 decimales se rechaza, no se redondea", () => {
    expect(interpretarPorcentaje("0,12345")).toEqual({ tipo: "error", mensaje: "Usa hasta 4 decimales." });
  });

  it("vacío es vacío", () => expect(interpretarPorcentaje("  ")).toEqual({ tipo: "vacio" }));

  it.each([[0.01, "1"], [0.005, "0,5"], [0.012345, "1,2345"], [0.07, "7"], [1, "100"], [0, "0"], [0.000001, "0,0001"]])(
    "la tasa %d se escribe %s",
    (tasa, texto) => expect(textoPorcentaje(tasa)).toBe(texto),
  );
});
