import { describe, expect, it } from "vitest";
import { resolveApiUrl } from "@/lib/api/client";
import { resolverVisorUrl } from "./visor-url";

describe("Bug #14912 — resolverVisorUrl", () => {
  const ruta = "/api/v1/visor-documento/tk/consolidado_FT1-1_ABC123.pdf";

  it("resuelve la ruta relativa contra el API", () => {
    expect(resolverVisorUrl(ruta)).toBe(resolveApiUrl(ruta));
  });

  it("acepta una absoluta solo si su origen es el del API", () => {
    const propia = resolveApiUrl(ruta);
    expect(resolverVisorUrl(propia)).toBe(propia);
    expect(resolverVisorUrl("https://otro.example.com" + ruta)).toBeNull();
  });

  it("ignora vacíos y rutas ajenas al visor", () => {
    expect(resolverVisorUrl(null)).toBeNull();
    expect(resolverVisorUrl("  ")).toBeNull();
    expect(resolverVisorUrl("/api/v1/otra-cosa/x.pdf")).toBeNull();
  });
});
