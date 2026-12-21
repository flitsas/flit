import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen, within } from "@testing-library/react";
import DpPage from "@/app/(app)/reportes/dp/page";
import { ImpactoFlit } from "@/components/inicio/SuperAdminInicio";
import { P } from "@/lib/nav";

// Frente 2 (HU #15035): la pestaña DP de Reportes y el Impacto de FLIT muestran lo por confirmar aparte, solo si hay.
const apiFetch = vi.fn();
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: (...a: unknown[]) => apiFetch(...a) }));
const gestora = {
  usuario: { id: "u1", email: "g@x.test", esSuperAdmin: false },
  permisos: [P.bandejaVer, P.reportesVer],
  empresa: { id: "e1", nombre: "Gestora Uno", capacidades: { derechosPeticion: true, consultaContraventor: false, cambioContraventor: false, ocr: false, reportes: true } },
};
vi.mock("@/components/ComparendosShell", () => ({ useSesion: () => ({ sesion: gestora, cargando: false, error: null }) }));
vi.mock("next/navigation", () => ({ useSearchParams: () => new URLSearchParams(""), useRouter: () => ({ replace: vi.fn(), push: vi.fn() }), usePathname: () => "/reportes/dp" }));
vi.mock("@/components/Toast", () => ({ useToast: () => ({ show: vi.fn() }) }));
vi.mock("recharts", async (original) => ({ ...(await original<typeof import("recharts")>()), ResponsiveContainer: () => null }));

const reporte = (ahorroPorConfirmar: number, dpPorConfirmar: number) => ({
  alcance: { empresa: null, nit: null, desde: "2026-11-01", hasta: "2026-11-30" },
  dp: {
    tasaExito: 0.5, ahorro: 604_054, ahorroPorConfirmar, dpPorConfirmar, favorables: 1, desfavorables: 1, sinRespuesta: 26, enviados: 28,
    porOrganismo: [], porInfraccion: [], cruce: [], positivos: [], totalPositivos: 0, acumulado: [], vencidos: [], totalVencidos: 7, consolidado: null,
  },
});
const impacto = (dpPorConfirmar: number) => ({
  anio: 2026, desde: "2026-01-01", hasta: "2026-12-13", ahorroLogrado: 604_054, ahorroPorConfirmar: dpPorConfirmar ? 633_111 : 0, dpPorConfirmar,
  dp: { enviados: 28, favorables: 1, tasa: 0.5, porConfirmar: dpPorConfirmar }, comparendosGestionados: 40, avisosEnviados: 10,
  cambiosContraventor: { solicitados: 0, aceptados: 0 }, topEmpresas: [],
});
let respuestaDp: unknown;
let respuestaImpacto: unknown;
beforeEach(() => {
  apiFetch.mockImplementation(async (ruta: string) => {
    if (ruta === "/reportes/dp") return respuestaDp;
    if (ruta === "/admin/resumen") return respuestaImpacto;
    throw new Error("no simulado");
  });
});
afterEach(() => {
  cleanup();
  apiFetch.mockReset();
});

describe("Reportes › Derechos de petición con lo por confirmar", () => {
  it("con por confirmar: ahorro confirmado, tarjeta aparte y «+1 por confirmar» en la tasa", async () => {
    respuestaDp = reporte(633_111, 1);
    render(<DpPage />);
    const kpis = await screen.findByTestId("dp-kpis");
    expect(within(kpis).getByText("Ahorro confirmado")).toBeInTheDocument();
    expect(within(kpis).getByText("Ahorro por confirmar")).toBeInTheDocument();
    expect(within(kpis).getByText("1 DP favorable sin confirmar todavía")).toBeInTheDocument();
    expect(within(kpis).getByText(/\+1 por confirmar$/)).toBeInTheDocument();
    expect(kpis.textContent).not.toMatch(/fuente/);
  });

  it("sin por confirmar no hay tarjeta aparte ni «por confirmar»", async () => {
    respuestaDp = reporte(0, 0);
    render(<DpPage />);
    const kpis = await screen.findByTestId("dp-kpis");
    expect(within(kpis).queryByText("Ahorro por confirmar")).toBeNull();
    expect(kpis.textContent).not.toMatch(/por confirmar/);
  });
});

describe("Impacto de FLIT con lo por confirmar", () => {
  it("ahorro confirmado y lo pendiente aparte; los DP dicen «+N por confirmar»", async () => {
    respuestaImpacto = impacto(1);
    render(<ImpactoFlit />);
    const panel = await screen.findByTestId("impacto");
    expect(await within(panel).findByText("Ahorro confirmado")).toBeInTheDocument();
    expect(within(panel).getByText(/^\+ \$.* por confirmar$/)).toBeInTheDocument();
    expect(within(panel).getByText(/\+1 por confirmar$/)).toBeInTheDocument();
  });

  it("sin por confirmar no lo menciona", async () => {
    respuestaImpacto = impacto(0);
    render(<ImpactoFlit />);
    const panel = await screen.findByTestId("impacto");
    await within(panel).findByText("Ahorro confirmado");
    expect(panel.textContent).not.toMatch(/por confirmar/);
  });
});
