import { describe, expect, it } from "vitest";
import { nombreMes, porcentaje, TRAMOS } from "@/lib/flota/monitores";

describe("monitores", () => {
  it("calcula porcentajes sin dividir por cero", () => {
    expect(porcentaje(1, 4)).toBe(25);
    expect(porcentaje(3, 0)).toBe(0);
  });
  it("nombra los meses en español y cubre todos los tramos de la distribución", () => {
    expect(nombreMes("2026-12")).toBe("dic 2026");
    expect(TRAMOS.map((t) => t.clave)).toEqual(["vencidos", "hasta7", "hasta30", "hasta60", "mas60", "sinFecha"]);
  });
});
