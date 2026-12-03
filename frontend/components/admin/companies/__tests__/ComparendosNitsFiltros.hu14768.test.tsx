// HU #14768 — filtros de la tabla de NITs: búsqueda (buscar) y estado (activo) hacia GET .../comparendos/nits.
import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { ToastProvider } from "@/components/admin/Toast";
import { ComparendosNitsSection } from "../comparendos/ComparendosNitsSection";
import { listComparendosNits } from "@/lib/api/admin-comparendos";

vi.mock("@/lib/api/admin-comparendos", async (importOriginal) => ({
  ...(await importOriginal<typeof import("@/lib/api/admin-comparendos")>()),
  listComparendosNits: vi.fn(),
}));

const NIT = {
  id: "n1",
  tipoDocumento: "NIT",
  numeroBase: "900123456",
  digitoVerificacion: "8",
  numero: "900123456-8",
  nombreTitular: "ALFA RENTING S.A.S.",
  activo: true,
  creadoEn: "2026-11-01T10:00:00Z",
  comparendosActivos: 0,
  consultaContratoApi: false,
  consultaAutomatica: true,
};
const ultima = () => vi.mocked(listComparendosNits).mock.calls.at(-1)![1];

beforeEach(() => {
  vi.clearAllMocks();
  sessionStorage.clear();
  vi.mocked(listComparendosNits).mockResolvedValue([NIT]);
});

describe("ComparendosNitsSection filtros", () => {
  it("la búsqueda y el estado se mandan al servidor", async () => {
    render(
      <ToastProvider>
        <ComparendosNitsSection tenantId="t1" />
      </ToastProvider>,
    );
    await screen.findByText("ALFA RENTING S.A.S.");
    expect(ultima()).toEqual({});

    fireEvent.change(screen.getByRole("searchbox", { name: /Buscar documento/ }), { target: { value: "alfa" } });
    await waitFor(() => expect(ultima()).toMatchObject({ buscar: "alfa" }));

    fireEvent.click(screen.getByRole("button", { name: /\+ Filtro/ }));
    fireEvent.click(screen.getByRole("button", { name: "Estado" }));
    fireEvent.click(screen.getByRole("checkbox", { name: "Inactivo" }));
    fireEvent.click(screen.getByRole("button", { name: /Aplicar/ }));
    await waitFor(() => expect(ultima()).toEqual({ buscar: "alfa", activo: false }));
  });

  it("sin resultados con filtro muestra el mensaje de filtros y no el de alta", async () => {
    render(
      <ToastProvider>
        <ComparendosNitsSection tenantId="t1" />
      </ToastProvider>,
    );
    await screen.findByText("ALFA RENTING S.A.S.");
    vi.mocked(listComparendosNits).mockResolvedValue([]);
    fireEvent.change(screen.getByRole("searchbox", { name: /Buscar documento/ }), { target: { value: "zzz" } });
    expect(await screen.findByText("Ningún documento coincide con los filtros.")).toBeInTheDocument();
  });
});
