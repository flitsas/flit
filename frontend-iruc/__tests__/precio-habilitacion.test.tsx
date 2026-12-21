import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { FormularioHabilitacion } from "@/components/habilitaciones/FormularioHabilitacion";
import type { HabilitacionesRepositorio } from "@/lib/habilitaciones/repositorio";
import type { PreciosCliente } from "@/lib/habilitaciones/tipos";

vi.mock("next/navigation", () => ({ useRouter: () => ({ push: vi.fn() }) }));

const CLIENTE = "11111111-1111-4111-8111-111111111111";

function elegir(label: string, opcion: string) {
  fireEvent.focus(screen.getByRole("combobox", { name: label }));
  fireEvent.click(screen.getByRole("option", { name: opcion }));
}

function repoCon(precios: PreciosCliente) {
  const repo: HabilitacionesRepositorio = {
    listar: async () => [],
    listarPropias: async () => [],
    clientes: async () => [{ id: CLIENTE, nombre: "Empresa Demo S.A.S" }],
    servicios: async () => [{ codigo: "srv-001", nombre: "Consulta de ficha local", activo: true }],
    crear: vi.fn(async () => {
      throw new Error("no debe guardar en estas pruebas");
    }),
    recargar: async () => {
      throw new Error("no aplica");
    },
    destinatarios: async () => [],
    cambiarEstado: async () => undefined,
    agregarEcontrato: async () => {
      throw new Error("no aplica");
    },
    descargarEcontrato: async () => new ArrayBuffer(0),
    preciosDe: vi.fn(async () => precios),
  };
  return repo;
}

describe("precio al habilitar (precio pactado y costo)", () => {
  it("prellena el precio pactado del cliente y advierte si queda por debajo del costo", async () => {
    const repo = repoCon({ pactado: 800, costoBase: 1000 });
    render(<FormularioHabilitacion repo={repo} />);
    await screen.findByRole("combobox", { name: "Compañía" });
    elegir("Compañía", "Empresa Demo S.A.S");
    elegir("Servicio", "Consulta de ficha local");

    await waitFor(() => expect(screen.getByLabelText("Precio por consulta (pesos)")).toHaveValue("800"));
    expect(screen.getByText("Precio pactado con este cliente.")).toBeInTheDocument();
    expect(screen.getByText("Precio por debajo del costo")).toBeInTheDocument();
    expect(repo.preciosDe).toHaveBeenCalledWith(CLIENTE, "srv-001");
  });

  it("sin precio pactado, avisa que el precio que escriba quedará como pactado", async () => {
    const repo = repoCon({ pactado: null, costoBase: 500 });
    render(<FormularioHabilitacion repo={repo} />);
    await screen.findByRole("combobox", { name: "Compañía" });
    elegir("Compañía", "Empresa Demo S.A.S");
    elegir("Servicio", "Consulta de ficha local");

    await waitFor(() => expect(screen.getByText(/Aún no hay precio pactado/)).toBeInTheDocument());
    expect(screen.getByLabelText("Precio por consulta (pesos)")).toHaveValue("");
    expect(screen.queryByText("Precio por debajo del costo")).not.toBeInTheDocument();
  });
});
