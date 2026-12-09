// Feature B — el nombre de respaldo del PDF del historial por placa NO lleva la placa (REX/JULES): historial-placa-{aaaammdd}.pdf,
// con la fecha de Colombia, como el servidor.
import { afterEach, describe, expect, it, vi } from "vitest";
import { tramitesClient } from "@/lib/api/tramites-client";

afterEach(() => {
  vi.unstubAllGlobals();
  vi.useRealTimers();
});

describe("downloadPlateHistoryPdf — nombre de respaldo", () => {
  it("sin Content-Disposition: historial-placa-{fecha de Colombia}.pdf, sin la placa", async () => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date("2026-12-04T03:30:00Z")); // 3 dic. 22:30 en Bogotá (UTC-5)
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(new Response("%PDF", { status: 200, headers: { "content-type": "application/pdf" } })));
    const r = await tramitesClient.downloadPlateHistoryPdf("ABC123");
    expect(r.filename).toBe("historial-placa-20261203.pdf");
    expect(r.filename).not.toContain("ABC123");
  });
});
