// HU #14759 — KPIs destacados del encabezado: valor total (COP) y cantidad. La API es un doble.
import { describe, it, expect, vi, beforeEach } from "vitest";
import { fireEvent, render, screen } from "@testing-library/react";

const mocks = vi.hoisted(() => ({ comparendos: vi.fn(), resoluciones: vi.fn(), esOt: vi.fn() }));
vi.mock("@/lib/api/analytics", () => ({
  fetchComparendosDeNit: mocks.comparendos,
  fetchResolucionesDeNit: mocks.resoluciones,
}));
vi.mock("@/lib/auth/jwt", async (orig) => ({ ...(await orig<object>()), isOtUser: mocks.esOt }));

import { ListadoPorNit } from "@/components/comparendos/ListadoPorNit";

const NIT = { nitId: "n1", documentType: "NIT", nit: "900123456-8", businessName: "ALFA RENTING S.A.S." };
const base = { moduleEnabled: true, nit: NIT, items: [], total: 5, filterOptions: { statuses: ["Pagado"], offices: [] } };
const plano = (el: HTMLElement) => (el.textContent ?? "").replace(/\s/g, " ");

beforeEach(() => {
  vi.clearAllMocks();
  sessionStorage.clear();
  mocks.esOt.mockReturnValue(false);
});

describe("ListadoPorNit KPIs", () => {
  it("muestra el valor total en COP y la cantidad", async () => {
    mocks.comparendos.mockResolvedValue({ ...base, totalValue: 5436900 });
    render(<ListadoPorNit listado="comparendos" nitId="n1" />);
    const valor = await screen.findByTestId("listado-nit-valor-total");
    expect(plano(valor)).toContain("$ 5.436.900");
    expect(valor).toHaveAccessibleName(/Valor total: \$\s5\.436\.900/);
    expect(screen.getByTestId("listado-nit-total")).toHaveTextContent(/Comparendos\s*5/);
  });

  it("oculta el valor total si la respuesta no lo trae", async () => {
    mocks.resoluciones.mockResolvedValue(base);
    render(<ListadoPorNit listado="resoluciones" nitId="n1" />);
    expect(await screen.findByTestId("listado-nit-total")).toHaveTextContent(/Resoluciones\s*5/);
    expect(screen.queryByTestId("listado-nit-valor-total")).not.toBeInTheDocument();
  });

  it("con filtros activos ambos KPIs dicen «con filtros»", async () => {
    mocks.comparendos.mockResolvedValue({ ...base, totalValue: 1000 });
    render(<ListadoPorNit listado="comparendos" nitId="n1" />);
    const buscador = await screen.findByPlaceholderText("Número o placa");
    fireEvent.change(buscador, { target: { value: "ABC" } });
    expect(await screen.findByTestId("listado-nit-valor-total")).toHaveTextContent("con filtros");
    expect(screen.getByTestId("listado-nit-total")).toHaveTextContent("con filtros");
  });
});
