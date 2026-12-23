import { afterEach, expect, it, vi } from "vitest";
import { apiFetch } from "@/lib/api";

afterEach(() => vi.unstubAllGlobals());

it("una ruta que todavía no está (501) lo dice sin nombrar la pieza del sprint", async () => {
  vi.stubGlobal("fetch", async () => new Response(JSON.stringify({ code: "EN_CONSTRUCCION", error: "Esta función todavía no está disponible (pieza S1.2)." }), { status: 501 }));
  await expect(apiFetch("/cartas-dp")).rejects.toMatchObject({ status: 501, code: "EN_CONSTRUCCION", message: "Esta función todavía no está disponible." });
});
