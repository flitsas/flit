// HU #14765 (Feature #14763, Épica #12553) — en el listado de Trámites cada comparendo abre su detalle en Comparendos
// (pestaña nueva) si el usuario tiene acceso a la suite; si no, el número es texto.
import { describe, it, expect, vi, beforeEach } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";

const mocks = vi.hoisted(() => ({ comparendos: vi.fn(), resoluciones: vi.fn(), esOt: vi.fn(), apps: vi.fn() }));
vi.mock("@/lib/api/analytics", () => ({ fetchComparendosDeNit: mocks.comparendos, fetchResolucionesDeNit: mocks.resoluciones }));
vi.mock("@/lib/api/platform", () => ({ listMyApps: mocks.apps }));
vi.mock("@/lib/auth/jwt", async (orig) => ({ ...(await orig<object>()), isOtUser: mocks.esOt }));

import { ListadoPorNit } from "@/components/comparendos/ListadoPorNit";

const NIT = { nitId: "n1", documentType: "NIT", nit: "900123456-8", businessName: "ALFA" };
const COMPARENDO = { id: "c1", number: "11001000000012345", imposedOn: null, plate: "ABC123", infractionCode: null, infractionDescription: null, transitOffice: null, legalStatus: null, value: 1 };
const RESOLUCION = { id: "r1", number: "RES-1", date: null, type: null, sourceComparendoNumber: "999", secretaria: null, sourceStatus: null, value: 1 };
const APP = { code: "comparendos", name: "Comparendos", icon: "x", url: "https://comp.flit.test/", current: false };

beforeEach(() => {
  vi.clearAllMocks();
  sessionStorage.clear();
  mocks.esOt.mockReturnValue(false);
  mocks.comparendos.mockResolvedValue({ moduleEnabled: true, nit: NIT, items: [COMPARENDO], total: 1, page: 1, pageSize: 10 });
  mocks.resoluciones.mockResolvedValue({ moduleEnabled: true, nit: NIT, items: [RESOLUCION], total: 1, page: 1, pageSize: 10 });
});

describe("ListadoPorNit — detalle en Comparendos (HU #14765)", () => {
  it("con acceso: el número enlaza al detalle en pestaña nueva", async () => {
    mocks.apps.mockResolvedValue([APP]);
    render(<ListadoPorNit listado="comparendos" nitId="n1" />);

    const enlace = await screen.findByRole("link", { name: "Ver el comparendo 11001000000012345 en Comparendos (pestaña nueva)" });
    expect(enlace).toHaveAttribute("href", "https://comp.flit.test/comparendos/c1");
    expect(enlace).toHaveAttribute("target", "_blank");
    expect(enlace).toHaveAttribute("rel", "noopener noreferrer");
    expect(mocks.apps).toHaveBeenCalledTimes(1);
  });

  it.each([
    ["comingSoon", () => mocks.apps.mockResolvedValue([{ ...APP, comingSoon: true }])],
    ["sin Comparendos", () => mocks.apps.mockResolvedValue([])],
    ["me/apps falla", () => mocks.apps.mockRejectedValue(new Error("x"))],
  ])("%s: el número es texto sin enlace", async (_n, preparar) => {
    preparar();
    render(<ListadoPorNit listado="comparendos" nitId="n1" />);

    expect(await screen.findByText("11001000000012345")).toBeInTheDocument();
    await waitFor(() => expect(mocks.apps).toHaveBeenCalled());
    expect(screen.queryByRole("link", { name: /Ver el comparendo/ })).not.toBeInTheDocument();
  });

  it("resoluciones: el comparendo de origen sigue siendo texto (el contrato no trae su id)", async () => {
    mocks.apps.mockResolvedValue([APP]);
    render(<ListadoPorNit listado="resoluciones" nitId="n1" />);

    expect(await screen.findByText("999")).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /Ver el comparendo/ })).not.toBeInTheDocument();
  });
});
