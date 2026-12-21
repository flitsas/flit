import { beforeEach, describe, expect, it, vi } from "vitest";

import { render, screen } from "@testing-library/react";

vi.mock("../search", async () => {
  const actual = await vi.importActual<typeof import("../search")>("../search");
  return { ...actual, searchTramites: vi.fn(), searchValidaciones: vi.fn() };
});

import { searchTramites } from "../search";
import { buildTramitesCapabilities, TRAMITES_CAPABILITY_IDS } from "../capabilities";
import { DR_FLIT_NO_NETWORK, type DrFlitRole } from "../context";
import { buildHistorialPlacaHref, buildTramitesIntro } from "../copy";

const row = {
  id: "11111111-1111-4111-a111-111111111111",
  radicado: "R-1",
  fecha: "01/01/2026 08:00",
  estado: "borrador",
  placa: "ABC123",
  vin: "X",
  tipoTramite: "Traspaso",
  compania: null,
  href: "/tramites/11111111-1111-4111-a111-111111111111",
};

function placa(role: DrFlitRole = "gestor", historialPlacaEnabled = true) {
  const caps = buildTramitesCapabilities({
    context: () => ({ role, tenantId: null, network: DR_FLIT_NO_NETWORK }),
    historialPlacaEnabled,
    canSearchValidaciones: true,
  });
  return caps.find((c) => c.id === TRAMITES_CAPABILITY_IDS.placa)!;
}

const signal = new AbortController().signal;

describe("capacidad «Buscar por placa» de Trámites", () => {
  beforeEach(() => vi.mocked(searchTramites).mockReset());

  it("HU-C — buildHistorialPlacaHref normaliza la placa", () => {
    expect(buildHistorialPlacaHref(" abc 123 ")).toBe("/?m=historial-placa&placa=ABC123");
  });

  it("HU-C — con resultados ofrece el historial; sin resultados no", async () => {
    vi.mocked(searchTramites).mockResolvedValue({ items: [row], total: 1 });
    const con = await placa().run({ placa: "abc 123" }, signal);
    render(<>{placa().render(con, { navigate: vi.fn() })}</>);
    expect(await screen.findByRole("button", { name: /Ver historial completo de la placa/i })).toBeInTheDocument();

    vi.mocked(searchTramites).mockResolvedValue({ items: [], total: 0 });
    const sin = await placa().run({ placa: "ZZZ999" }, signal);
    expect((sin as { historialHref: string | null }).historialHref).toBe("/?m=historial-placa&placa=ZZZ999");
    render(<div data-testid="sin">{placa().render(sin, { navigate: vi.fn() })}</div>);
    expect(screen.getAllByRole("button", { name: /Ver historial completo de la placa/i })).toHaveLength(1);
  });

  it("HU-C — al Organismo de Tránsito no se le ofrece (su universo es la bandeja)", async () => {
    vi.mocked(searchTramites).mockResolvedValue({ items: [row], total: 1 });
    const ot = await placa("ot_admin").run({ placa: "ABC123" }, signal);
    expect((ot as { historialHref: string | null }).historialHref).toBeNull();
  });

  it("corre la búsqueda de siempre con el contexto vigente y describe con la intro de Trámites", async () => {
    vi.mocked(searchTramites).mockResolvedValue({ items: [row], total: 37 });
    const result = await placa().run({ placa: "ABC123" }, signal);
    expect(searchTramites).toHaveBeenCalledWith("placa", "ABC123", { role: "gestor", tenantId: null, network: { active: false } });
    expect(placa().describe!(result, { placa: "ABC123" })).toBe(buildTramitesIntro("placa", "ABC123", 1, 37));
  });
});

describe("intro de resultados de Trámites (HU #12104)", () => {
  it("con total mayor al mostrado avisa cuántos se muestran; exacto, no", () => {
    const intro = buildTramitesIntro("placa", "ABC123", 1, 37);
    expect(intro).toContain("37 trámites");
    expect(intro).toContain("Te muestro los 1 más recientes");
    expect(buildTramitesIntro("placa", "ABC123", 1, 1)).not.toContain("Te muestro");
    expect(buildTramitesIntro("radicado", "12", 0)).toBe("No encontré trámites asociados a **radicado** `12`.");
  });
});
