import fs from "node:fs";
import { describe, expect, it } from "vitest";
import { leerFactura } from "./bogota";

describe("factura de Bogotá", () => {
  it("lee avalúo, número y el valor de la última fecha límite, sin el aporte voluntario", () => {
    // Líneas reales de la factura de LNZ117 (sin datos del contribuyente).
    const texto = fs.readFileSync(new URL("./bogota-factura.txt", import.meta.url), "utf8");
    expect(leerFactura(texto)).toEqual({ valor: 3_143_000, vence: "2026-07-24", avaluo: 113_220_000, formulario: "2026003040151911056" });
    expect(leerFactura("")).toEqual({ valor: null, vence: null, avaluo: null, formulario: null });
  });
});
