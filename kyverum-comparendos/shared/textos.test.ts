import { describe, expect, it } from "vitest";
import { oraciones } from "./textos";

describe("oraciones", () => {
  it("pone mayúscula al comienzo de cada oración sin tocar lo demás", () => {
    expect(oraciones("ordenado por la Ley. además, el vehículo será inmovilizado.")).toBe("Ordenado por la Ley. Además, el vehículo será inmovilizado.");
    expect(oraciones("S.A.S. Los documentos")).toBe("S.A.S. Los documentos");
    expect(oraciones(null)).toBeNull();
  });
});
