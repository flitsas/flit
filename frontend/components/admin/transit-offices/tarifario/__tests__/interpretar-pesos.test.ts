// HU #15296 U-1 — un importe escrito o pegado nunca cambia de magnitud en silencio.
// Uso de ejemplo: interpretarPesos("279.000") → { tipo: "valido", valor: 279000 }
import { describe, expect, it } from "vitest";
import { ERROR_CENTAVOS, ERROR_FORMATO, ERROR_MAXIMO, interpretarPesos } from "../interpretar-pesos";

const valido = (valor: number) => ({ tipo: "valido", valor });
const error = (mensaje: string) => ({ tipo: "error", mensaje });

describe("interpretarPesos", () => {
  it.each([
    "279000", "279.000", "279,000", "279 000", "$ 279.000", "$279.000", "  279.000 ", "$\u00a0279.000", "279\u202f000",
    "279.000,00", "279,000.00", "279000,00", "279000.0", "0279000",
  ])("«%s» son 279000 pesos", (texto) => {
    expect(interpretarPesos(texto)).toEqual(valido(279000));
  });

  it.each([["0", 0], ["000", 0], ["5", 5], ["1.234.567", 1234567], ["1,234,567.00", 1234567]])(
    "«%s» son %i pesos",
    (texto, valor) => expect(interpretarPesos(texto)).toEqual(valido(valor)),
  );

  it.each(["279.000,50", "279,000.50", "279000,5", "279000.05"])("«%s» tiene centavos", (texto) => {
    expect(interpretarPesos(texto)).toEqual(error("Tiene centavos. Escribe pesos enteros."));
  });

  it.each([
    "279.00", "279,50", "2.79.000", "279.0005", "279.000,", "1.234,567", "0.500", "-5", "(279.000)", "2,79E+05",
    "NO APLICA", "279.000 155.000", "279000 155000", "279.000\t155.000", "279.000,00 $", "+5",
  ])("«%s» no se reconoce", (texto) => {
    expect(interpretarPesos(texto)).toEqual(
      error("No se reconoce el valor. Escribe solo pesos enteros, por ejemplo 279.000."),
    );
  });

  it("admite 12 dígitos y con 13 avisa del máximo, sin recortar", () => {
    expect(interpretarPesos("999.999.999.999")).toEqual(valido(999_999_999_999));
    expect(interpretarPesos("0000999999999999")).toEqual(valido(999_999_999_999));
    for (const texto of ["1000000000000", "1.000.000.000.000,00"]) {
      expect(interpretarPesos(texto)).toEqual(error("El valor máximo es 999.999.999.999."));
    }
  });

  it("vacío, solo espacios o solo el signo es vacío", () => {
    expect(interpretarPesos("")).toEqual({ tipo: "vacio" });
    expect(interpretarPesos(" \u00a0")).toEqual({ tipo: "vacio" });
    expect(interpretarPesos("$")).toEqual({ tipo: "vacio" });
  });

  it("los tres textos son distintos", () => {
    expect(new Set([ERROR_CENTAVOS, ERROR_FORMATO, ERROR_MAXIMO]).size).toBe(3);
  });
});
