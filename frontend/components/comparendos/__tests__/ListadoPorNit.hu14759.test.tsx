// HU #14759 (Feature #14758, Épica #12553) — listados de comparendos y resoluciones por NIT en Trámites.
// Uso de ejemplo: NIT ALFA RENTING (900123456-8) con 5 comparendos → encabezado «Total comparendos: 5».
import { describe, it, expect, vi, beforeEach } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";

const mocks = vi.hoisted(() => ({ comparendos: vi.fn(), resoluciones: vi.fn(), esOt: vi.fn() }));
vi.mock("@/lib/api/analytics", () => ({
  fetchComparendosDeNit: mocks.comparendos,
  fetchResolucionesDeNit: mocks.resoluciones,
}));
vi.mock("@/lib/auth/jwt", async (orig) => ({ ...(await orig<object>()), isOtUser: mocks.esOt }));

import { ListadoPorNit } from "@/components/comparendos/ListadoPorNit";
import { ApiError } from "@/lib/api/types";

const NIT = { nitId: "n1", documentType: "NIT", nit: "900123456-8", businessName: "ALFA RENTING S.A.S." };
const COMPARENDO = {
  id: "c1",
  number: "11001000000012345",
  imposedOn: "2026-03-05T00:00:00",
  plate: "ABC123",
  infractionCode: "C02",
  infractionDescription: "Estacionar en lugar prohibido",
  transitOffice: "SDM Bogotá",
  legalStatus: "En cobro coactivo",
  value: 1250000,
};
const RESOLUCION = {
  id: "r1",
  number: "RES-889",
  date: "2026-04-10",
  type: "Sanción",
  sourceComparendoNumber: "11001000000099999",
  secretaria: "Secretaría de Movilidad",
  sourceStatus: "En firme",
  value: 500000,
};

beforeEach(() => {
  vi.clearAllMocks();
  sessionStorage.clear();
  mocks.esOt.mockReturnValue(false);
});

describe("ListadoPorNit", () => {
  it("HU14759 AC1 comparendos: número, fecha, placa, infracción, organismo, estado legal y valor; total de la tarjeta", async () => {
    mocks.comparendos.mockResolvedValue({ moduleEnabled: true, nit: NIT, items: [COMPARENDO], total: 5, page: 1, pageSize: 10 });
    render(<ListadoPorNit listado="comparendos" nitId="n1" />);

    const fila = (await screen.findByText("11001000000012345")).closest("tr")!;
    for (const t of ["05/03/2026", "ABC123", "C02 - Estacionar en lugar prohibido", "SDM Bogotá", "En cobro coactivo"]) {
      expect(within(fila).getByText(t)).toBeInTheDocument();
    }
    expect((within(fila).getByText(/1\.250\.000/).textContent ?? "").replace(/\s/g, " ")).toBe("$ 1.250.000");
    expect(screen.getByTestId("listado-nit-encabezado")).toHaveTextContent(/Total comparendos\s*5/);
    expect(screen.getByRole("columnheader", { name: "Estado legal" })).toBeInTheDocument();
  });

  it("HU14759 AC2 resoluciones: número, fecha, comparendo de origen, secretaría, estado y valor; total de la tarjeta", async () => {
    mocks.resoluciones.mockResolvedValue({ moduleEnabled: true, nit: NIT, items: [RESOLUCION], total: 2, page: 1, pageSize: 10 });
    render(<ListadoPorNit listado="resoluciones" nitId="n1" />);

    const fila = (await screen.findByText("RES-889")).closest("tr")!;
    for (const t of ["10/04/2026", "11001000000099999", "Secretaría de Movilidad", "En firme"]) {
      expect(within(fila).getByText(t)).toBeInTheDocument();
    }
    expect(screen.getByRole("columnheader", { name: "Comparendo de origen" })).toBeInTheDocument();
    expect(screen.getByTestId("listado-nit-encabezado")).toHaveTextContent(/Total resoluciones\s*2/);
  });

  it("HU14759 AC3 encabezado con razón social, NIT con DV y volver al dashboard", async () => {
    mocks.comparendos.mockResolvedValue({ moduleEnabled: true, nit: NIT, items: [COMPARENDO], total: 1 });
    render(<ListadoPorNit listado="comparendos" nitId="n1" />);

    const enc = await screen.findByTestId("listado-nit-encabezado");
    expect(enc).toHaveTextContent("ALFA RENTING S.A.S.");
    expect(screen.getByRole("heading", { name: "ALFA RENTING S.A.S." })).toBeInTheDocument();
    expect(screen.getByTestId("listado-nit-documento")).toHaveTextContent("NIT 900123456-8");
    expect(screen.getByTestId("listado-nit-total")).toHaveAccessibleName("Total de comparendos: 1");
    expect(screen.getByRole("link", { name: "Volver al inicio" })).toHaveAttribute("href", "/");
  });

  it("pestañas para pasar de comparendos a resoluciones del mismo NIT y regreso con la empresa elegida", async () => {
    mocks.comparendos.mockResolvedValue({ moduleEnabled: true, nit: NIT, items: [COMPARENDO], total: 1 });
    render(<ListadoPorNit listado="comparendos" nitId="n1" tenantId="t-1" />);
    await screen.findByTestId("listado-nit-encabezado");

    const nav = screen.getByRole("navigation", { name: "Listados del documento" });
    expect(within(nav).getByRole("link", { name: "Comparendos" })).toHaveAttribute("aria-current", "page");
    expect(within(nav).getByRole("link", { name: "Resoluciones" })).toHaveAttribute(
      "href",
      "/inicio/comparendos-nit/n1/resoluciones?tenantId=t-1",
    );
    expect(screen.getByRole("link", { name: "Volver al inicio" })).toHaveAttribute("href", "/?tenantId=t-1");
  });

  it("HU14759 AC4 cargando, error con reintento y vacío", async () => {
    mocks.comparendos.mockReturnValueOnce(new Promise(() => {}));
    const { unmount } = render(<ListadoPorNit listado="comparendos" nitId="n1" />);
    expect(screen.queryByRole("table")).not.toBeInTheDocument();
    unmount();

    mocks.comparendos.mockRejectedValueOnce(new ApiError(503, "x"));
    mocks.comparendos.mockResolvedValueOnce({ moduleEnabled: true, nit: NIT, items: [], total: 0 });
    render(<ListadoPorNit listado="comparendos" nitId="n1" />);
    expect(await screen.findByRole("alert")).toHaveTextContent(/Comparendos no está disponible/);
    fireEvent.click(screen.getByRole("button", { name: /Reintentar/ }));
    expect(await screen.findByText("Este documento no tiene comparendos.")).toBeInTheDocument();
    expect(mocks.comparendos).toHaveBeenCalledTimes(3);
  });

  it("HU14759 AC5 usuario de organismo de tránsito: sin datos y sin llamar a la API", () => {
    mocks.esOt.mockReturnValue(true);
    render(<ListadoPorNit listado="resoluciones" nitId="n1" />);

    expect(screen.getByRole("alert")).toHaveTextContent("Tu cuenta no tiene acceso a este listado.");
    expect(mocks.resoluciones).not.toHaveBeenCalled();
  });

  it("HU14759 AC5 empresa sin el producto: mensaje claro y sin filas", async () => {
    mocks.comparendos.mockResolvedValue({ moduleEnabled: false, items: [], total: 0 });
    render(<ListadoPorNit listado="comparendos" nitId="n1" />);

    expect(await screen.findByText("Comparendos aún no está disponible para tu cuenta.")).toBeInTheDocument();
    expect(screen.queryByRole("table")).not.toBeInTheDocument();
  });

  it("HU14759 AC5 NIT ajeno (404): mensaje claro", async () => {
    mocks.comparendos.mockRejectedValue(new ApiError(404, "x"));
    render(<ListadoPorNit listado="comparendos" nitId="otro" />);

    expect(await screen.findByText(/No encontramos este documento/)).toBeInTheDocument();
  });

  it("HU14759 AC1 SuperAdmin: manda tenantId y pagina de 10 en 10 desde el servidor", async () => {
    mocks.comparendos.mockResolvedValue({ moduleEnabled: true, nit: NIT, items: [COMPARENDO], total: 25 });
    render(<ListadoPorNit listado="comparendos" nitId="n1" tenantId="t-1" />);

    await screen.findByText("11001000000012345");
    expect(mocks.comparendos).toHaveBeenCalledWith("n1", { tenantId: "t-1", page: 1, pageSize: 10 }, expect.anything());
    fireEvent.click(screen.getByRole("button", { name: /Página 2|^2$/ }));
    await waitFor(() =>
      expect(mocks.comparendos).toHaveBeenLastCalledWith("n1", { tenantId: "t-1", page: 2, pageSize: 10 }, expect.anything()),
    );
  });
});
