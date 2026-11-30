import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, cleanup, fireEvent, render, screen } from "@testing-library/react";
import { formatoFecha } from "@/lib/format/date";
import Resoluciones from "@/app/(app)/resoluciones/page";

// HU #14759: la página de resoluciones por NIT. La API está simulada: nada sale a la red.
let qs = "";
const replace = vi.fn();
const push = vi.fn();
vi.mock("next/navigation", () => ({
  useSearchParams: () => new URLSearchParams(qs),
  useRouter: () => ({ replace, push }),
}));
vi.mock("@/components/ComparendosShell", () => ({
  useSesion: () => ({
    sesion: { usuario: { id: "u1", esSuperAdmin: false }, permisos: ["comparendos.bandeja.ver"], empresa: { id: "e1", nombre: "Empresa", capacidades: {} } },
    cargando: false,
    error: null,
  }),
}));
const apiFetch = vi.fn();
vi.mock("@/lib/api", async (original) => ({
  ...(await original<typeof import("@/lib/api")>()),
  apiFetch: (...a: unknown[]) => apiFetch(...a),
}));

const NIT_ID = "0b1c2d3e-0000-4000-8000-000000000001";
const fila = {
  id: "r1",
  numero: "9485",
  fechaResolucion: "2016-08-07",
  tipo: "1",
  valorTotal: 922115,
  numeroComparendo: "05001000000000000701",
  comparendoId: "c1",
  nit: "900123456",
  secretaria: "Tránsito de Medellín",
  estadoFuente: "Cobro coactivo",
};
const pagina = (items: unknown[], total = items.length) => ({ items, total, paginaActual: 1, tamanoPagina: 10 });
const montar = async () => {
  await act(async () => {
    render(<Resoluciones />);
  });
};

beforeEach(() => {
  qs = "";
  apiFetch.mockResolvedValue(pagina([fila]));
});
afterEach(() => {
  cleanup();
  apiFetch.mockReset();
  replace.mockReset();
  push.mockReset();
});

describe("página de resoluciones por NIT", () => {
  it("HU14759 AC1 con ?nit= pide las resoluciones de ese NIT y muestra número, fecha, comparendo de origen y valor", async () => {
    qs = `nit=${NIT_ID}`;
    await montar();
    expect(apiFetch).toHaveBeenCalledWith("/comparendos/resoluciones", expect.objectContaining({ query: expect.objectContaining({ nit: NIT_ID, pagina: 1, tamano: 10 }) }));
    expect(await screen.findByText("9485")).toBeInTheDocument();
    expect(screen.getByText(formatoFecha("2016-08-07"))).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /05001000000000000701/ })).toBeInTheDocument();
    expect(screen.getByText(/922\.115/)).toBeInTheDocument();
    expect(screen.getByTestId("filtro-nit")).toHaveTextContent("NIT: 900123456-8");
  });

  it("HU14759 AC1 el comparendo de origen abre su detalle y «Quitar filtro» deja la URL sin ?nit=", async () => {
    qs = `nit=${NIT_ID}`;
    await montar();
    fireEvent.click(await screen.findByRole("button", { name: /05001000000000000701/ }));
    expect(push).toHaveBeenCalledWith(expect.stringMatching(/^\/comparendos\/c1/));
    fireEvent.click(screen.getByRole("button", { name: "Quitar filtro" }));
    expect(replace).toHaveBeenCalledWith("/resoluciones", { scroll: false });
  });

  it("HU14759 AC2 muestra el estado de carga mientras la API responde", async () => {
    apiFetch.mockReturnValue(new Promise(() => {}));
    await montar();
    expect(document.querySelector('[aria-busy="true"], [role="status"]')).not.toBeNull();
    expect(screen.queryByText("9485")).toBeNull();
  });

  it("HU14759 AC2 ante un fallo muestra el error con Reintentar, que vuelve a pedir la lista", async () => {
    apiFetch.mockRejectedValueOnce(new Error("Fallo del servidor"));
    await montar();
    expect(await screen.findByText("Fallo del servidor")).toBeInTheDocument();
    await act(async () => fireEvent.click(screen.getByRole("button", { name: /reintentar/i })));
    expect(apiFetch).toHaveBeenCalledTimes(2);
    expect(await screen.findByText("9485")).toBeInTheDocument();
  });

  it("HU14759 sin resoluciones y con ?nit= en Guid el chip dice «NIT seleccionado» y no muestra el Guid", async () => {
    qs = `nit=${NIT_ID}`;
    apiFetch.mockResolvedValue(pagina([]));
    await montar();
    await screen.findAllByText("No hay resoluciones para este NIT");
    expect(screen.getByTestId("filtro-nit")).toHaveTextContent("NIT seleccionado");
    expect(screen.getByTestId("filtro-nit")).not.toHaveTextContent(NIT_ID);
  });

  it("HU14759 AC2 sin datos para el NIT muestra el mensaje vacío", async () => {
    qs = `nit=${NIT_ID}`;
    apiFetch.mockResolvedValue(pagina([]));
    await montar();
    expect((await screen.findAllByText("No hay resoluciones para este NIT")).length).toBeGreaterThan(0);
  });

  it("HU14759 AC3 sin ?nit= pide las de todos los NIT (sin parámetro nit) y no muestra el filtro", async () => {
    await montar();
    expect(await screen.findByText("9485")).toBeInTheDocument();
    const query = apiFetch.mock.calls[0][1].query;
    expect(query.nit).toBeUndefined();
    expect(screen.queryByTestId("filtro-nit")).toBeNull();
  });

  it("HU14759 AC3 sin datos ni NIT el mensaje vacío es «No hay resoluciones»", async () => {
    apiFetch.mockResolvedValue(pagina([]));
    await montar();
    expect((await screen.findAllByText("No hay resoluciones")).length).toBeGreaterThan(0);
  });
});
