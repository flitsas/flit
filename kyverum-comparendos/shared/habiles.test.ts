import { describe, expect, it } from "vitest";
import { esHabil, festivos, habilesEntre, sumarHabiles } from "./habiles";

describe("días hábiles en Colombia", () => {
  it("calcula los festivos de 2026 por regla", () => {
    expect([...festivos(2026)].sort()).toEqual([
      "2026-01-01", "2026-01-12", "2026-03-23", "2026-04-02", "2026-04-03", "2026-05-01", "2026-05-18", "2026-06-08", "2026-06-15",
      "2026-06-29", "2026-07-20", "2026-08-07", "2026-08-17", "2026-10-12", "2026-11-02", "2026-11-16", "2026-12-08", "2026-12-25",
    ]);
    // 2027: Pascua el 28 de marzo.
    expect(festivos(2027).has("2027-03-25")).toBe(true);
    expect(festivos(2027).has("2027-03-26")).toBe(true);
    expect(festivos(2027).has("2027-01-11")).toBe(true);
  });

  it("cuenta el término saltando fines de semana y festivos", () => {
    expect(esHabil("2026-11-14")).toBe(false);
    expect(esHabil("2026-11-16")).toBe(false);
    expect(esHabil("2026-11-17")).toBe(true);
    // Enviada el jueves 12 de noviembre de 2026: los quince días hábiles terminan el viernes 4 de diciembre.
    expect(sumarHabiles("2026-11-12", 15)).toBe("2026-12-04");
    expect(habilesEntre("2026-11-12", "2026-12-04")).toBe(15);
    expect(habilesEntre("2026-12-04", "2026-12-09")).toBe(2);
    expect(habilesEntre("2026-12-09", "2026-12-04")).toBe(-2);
    expect(habilesEntre("2026-12-04", "2026-12-04")).toBe(0);
  });
});
