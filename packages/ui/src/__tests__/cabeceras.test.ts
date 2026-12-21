import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import { cabecerasDeSeguridad } from "../cabeceras";

const RAIZ = path.resolve(__dirname, "../../../..");
const valor = (clave: string) => cabecerasDeSeguridad().find((c) => c.key === clave)?.value;

describe("cabecerasDeSeguridad", () => {
  it("solo deja enmarcar la página desde su propio origen", () => {
    expect(valor("Content-Security-Policy")).toContain("frame-ancestors 'self'");
    expect(valor("X-Frame-Options")).toBe("SAMEORIGIN");
  });

  it("conserva la cámara, que usa la verificación de identidad", () => {
    expect(valor("Permissions-Policy")).toContain("camera=(self)");
  });

  it.each(["frontend", "frontend-hub", "frontend-comparendos", "frontend-iruc", "frontend-diagnostico"])(
    "%s las aplica a todas las rutas y no anuncia el framework",
    (app) => {
      const config = readFileSync(path.join(RAIZ, app, "next.config.ts"), "utf8");
      expect(config).toContain('source: "/:path*", headers: cabecerasDeSeguridad()');
      expect(config).toContain("poweredByHeader: false");
    },
  );
});
