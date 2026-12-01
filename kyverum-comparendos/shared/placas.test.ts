import { describe, expect, it } from "vitest";
import { leerPlacas } from "./placas";

describe("placas", () => {
  it("cuenta las placas, dice lo que no es placa y cuántas se repiten", () => {
    expect(leerPlacas("abc123, DEF-456\nabc123 hola 12 XYZ98F")).toEqual({ placas: ["ABC123", "DEF456", "XYZ98F"], descartes: ["HOLA", "12"], repetidas: 1 });
    expect(leerPlacas("")).toEqual({ placas: [], descartes: [], repetidas: 0 });
  });
});
