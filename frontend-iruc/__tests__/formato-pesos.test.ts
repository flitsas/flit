import { describe, expect, it } from "vitest";
import { formatearEntradaPesos, soloDigitos } from "@/lib/formato";

describe("campos de pesos", () => {
  it("quita todo lo que no sea dígito", () => {
    expect(soloDigitos("$ 1.200,50")).toBe("120050");
    expect(soloDigitos("abc")).toBe("");
  });

  it("agrupa miles al mostrar", () => {
    expect(formatearEntradaPesos("1200")).toBe("1.200");
    expect(formatearEntradaPesos("1234567")).toBe("1.234.567");
    expect(formatearEntradaPesos("900")).toBe("900");
  });

  it("muestra vacío cuando no hay dígitos", () => {
    expect(formatearEntradaPesos("")).toBe("");
  });
});
