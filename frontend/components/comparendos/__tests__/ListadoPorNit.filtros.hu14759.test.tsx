// HU #14759 — filtros del listado por NIT: q, estado y organismo/secretaría como parámetros de servidor, chips,
// «Limpiar» y regreso a la página 1. La API es un doble.
import { describe, it, expect, vi, beforeEach } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";

const mocks = vi.hoisted(() => ({ comparendos: vi.fn(), resoluciones: vi.fn(), esOt: vi.fn() }));
vi.mock("@/lib/api/analytics", () => ({
  fetchComparendosDeNit: mocks.comparendos,
  fetchResolucionesDeNit: mocks.resoluciones,
}));
vi.mock("@/lib/auth/jwt", async (orig) => ({ ...(await orig<object>()), isOtUser: mocks.esOt }));

import { ListadoPorNit } from "@/components/comparendos/ListadoPorNit";
import { EstadoChip, tonoDeEstado } from "@/components/comparendos/EstadoChip";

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
const RESPUESTA = {
  moduleEnabled: true,
  nit: NIT,
  items: [COMPARENDO],
  total: 25,
  filterOptions: { statuses: ["En cobro coactivo", "Pagado"], offices: ["SDM Bogotá", "SDM Cali"] },
};
const ultima = () => mocks.comparendos.mock.calls.at(-1)![1];

beforeEach(() => {
  vi.clearAllMocks();
  sessionStorage.clear();
  mocks.esOt.mockReturnValue(false);
  mocks.comparendos.mockResolvedValue(RESPUESTA);
});

describe("ListadoPorNit filtros", () => {
  it("el texto viaja como q, aparece como chip y vuelve a la página 1", async () => {
    render(<ListadoPorNit listado="comparendos" nitId="n1" />);
    await screen.findByText("11001000000012345");
    fireEvent.click(screen.getByRole("button", { name: /Página 2|^2$/ }));
    await waitFor(() => expect(ultima().page).toBe(2));

    fireEvent.change(screen.getByRole("searchbox", { name: "Número o placa" }), { target: { value: "ABC123" } });
    await waitFor(() => expect(ultima()).toMatchObject({ q: "ABC123", page: 1 }));
    expect(within(screen.getByTestId("listado-nit-chips")).getByText("Búsqueda: «ABC123»")).toBeInTheDocument();
  });

  it("estado y organismo salen de filterOptions y se mandan como status y office", async () => {
    render(<ListadoPorNit listado="comparendos" nitId="n1" />);
    await screen.findByText("11001000000012345");

    fireEvent.click(screen.getByRole("button", { name: /\+ Filtro/ }));
    fireEvent.click(screen.getByRole("button", { name: "Estado legal" }));
    fireEvent.click(screen.getByRole("checkbox", { name: "Pagado" }));
    fireEvent.click(screen.getByRole("button", { name: /Aplicar/ }));
    await waitFor(() => expect(ultima()).toMatchObject({ status: ["Pagado"], page: 1 }));

    fireEvent.click(screen.getByRole("button", { name: /\+ Filtro/ }));
    fireEvent.click(screen.getByRole("button", { name: "Organismo" }));
    fireEvent.click(screen.getByRole("checkbox", { name: "SDM Cali" }));
    fireEvent.click(screen.getByRole("button", { name: /Aplicar/ }));
    await waitFor(() => expect(ultima()).toMatchObject({ status: ["Pagado"], office: ["SDM Cali"] }));
    expect(screen.getByText("Estado legal: Pagado")).toBeInTheDocument();
  });

  it("un organismo con coma viaja como un único office y dos estados como dos status", async () => {
    const ORG = "SECRETARIA DE MOVILIDAD DE BOGOTA, D.C.";
    mocks.comparendos.mockResolvedValue({
      ...RESPUESTA,
      filterOptions: { statuses: ["En cobro coactivo", "Pagado"], offices: [ORG, "SDM Cali"] },
    });
    render(<ListadoPorNit listado="comparendos" nitId="n1" />);
    await screen.findByText("11001000000012345");

    fireEvent.click(screen.getByRole("button", { name: /\+ Filtro/ }));
    fireEvent.click(screen.getByRole("button", { name: "Estado legal" }));
    fireEvent.click(screen.getByRole("checkbox", { name: "Pagado" }));
    fireEvent.click(screen.getByRole("checkbox", { name: "En cobro coactivo" }));
    fireEvent.click(screen.getByRole("button", { name: /Aplicar/ }));
    await waitFor(() => expect(ultima().status).toEqual(["Pagado", "En cobro coactivo"]));

    fireEvent.click(screen.getByRole("button", { name: /\+ Filtro/ }));
    fireEvent.click(screen.getByRole("button", { name: "Organismo" }));
    fireEvent.click(screen.getByRole("checkbox", { name: ORG }));
    fireEvent.click(screen.getByRole("button", { name: /Aplicar/ }));
    await waitFor(() => expect(ultima().office).toEqual([ORG]));
    expect(screen.getByText(`Organismo: ${ORG}`)).toBeInTheDocument();
  });

  it("«Limpiar» quita chips y filtros", async () => {
    mocks.resoluciones.mockResolvedValue({
      moduleEnabled: true,
      nit: NIT,
      items: [
        { id: "r1", number: "RES-1", date: "2026-04-10", type: null, sourceComparendoNumber: null, secretaria: null, sourceStatus: null, value: null },
      ],
      total: 1,
      filterOptions: { statuses: [], offices: [] },
    });
    render(<ListadoPorNit listado="resoluciones" nitId="n1" />);
    fireEvent.change(await screen.findByRole("searchbox", { name: "Número o comparendo de origen" }), {
      target: { value: "RES" },
    });
    await waitFor(() => expect(mocks.resoluciones.mock.calls.at(-1)![1]).toMatchObject({ q: "RES" }));

    fireEvent.click(await screen.findByRole("button", { name: "Limpiar" }));
    await waitFor(() => expect(mocks.resoluciones.mock.calls.at(-1)![1].q).toBeUndefined());
    expect(screen.queryByTestId("listado-nit-chips")).not.toBeInTheDocument();
  });

  it("el estado legal se pinta como chip y la infracción larga lleva title completo", async () => {
    render(<ListadoPorNit listado="comparendos" nitId="n1" />);
    const fila = (await screen.findByText("11001000000012345")).closest("tr")!;
    expect(within(fila).getByRole("status")).toHaveAttribute("data-tono", "danger");
    expect(within(fila).getByTitle("C02 - Estacionar en lugar prohibido")).toHaveClass("truncate");
  });
});

describe("EstadoChip", () => {
  it.each([
    ["Pagado", "success"],
    ["En cobro coactivo", "danger"],
    ["Pendiente de pago", "warning"],
    ["Prescrito", "neutral"],
    ["Algo desconocido", "neutral"],
  ])("%s -> %s", (estado, tono) => {
    expect(tonoDeEstado(estado)).toBe(tono);
  });

  it("sin estado muestra raya", () => {
    render(<EstadoChip estado={null} />);
    expect(screen.getByText("—")).toBeInTheDocument();
  });
});
