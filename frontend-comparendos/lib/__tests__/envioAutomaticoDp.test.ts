import { describe, expect, it } from "vitest";
import { ApiError } from "@/lib/api";
import { errorTope, mensajeError } from "@/lib/envioAutomaticoDp";

describe("envío automático de DP (HU #14614)", () => {
  it("el tope es un entero de 1 a 500", () => {
    for (const v of [1, 50, 500]) expect(errorTope(v)).toBeNull();
    for (const v of [0, 501, -1, 2.5, Number.NaN]) expect(errorTope(v)).toMatch(/entre 1 y 500/);
  });

  it("cada error del contrato sale en español claro, sin el código", () => {
    for (const c of ["CAPACIDAD_DP_INACTIVA", "TOPE_INVALIDO"]) {
      const m = mensajeError(new ApiError(409, "texto de la API", c), "x");
      expect(m).not.toContain("_");
      expect(m).not.toBe("texto de la API");
    }
    expect(mensajeError(new ApiError(422, "Escribe la nota.", "NOTA_REQUERIDA"), "x")).toBe("Escribe la nota.");
    expect(mensajeError("raro", "No se pudo guardar.")).toBe("No se pudo guardar.");
  });
});
