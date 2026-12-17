import { describe, expect, it } from "vitest";
import { correosDeTexto } from "@/lib/alertas/api";

describe("correosDeTexto", () => {
  it("separa por líneas, comas y punto y coma, sin vacíos", () => {
    expect(correosDeTexto("a@x.co, b@x.co;\n c@x.co\n\n")).toEqual(["a@x.co", "b@x.co", "c@x.co"]);
  });
  it("devuelve vacío con un texto en blanco", () => {
    expect(correosDeTexto("  \n ")).toEqual([]);
  });
});
