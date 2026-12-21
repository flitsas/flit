import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/react";
import { FormularioHabilitacion } from "@/components/habilitaciones/FormularioHabilitacion";
import { habilitaciones, type HabilitacionesRepositorio } from "@/lib/habilitaciones/repositorio";
import type { Habilitacion } from "@/lib/habilitaciones/tipos";

const push = vi.fn();
vi.mock("next/navigation", () => ({ useRouter: () => ({ push }) }));

const CLIENTE = "11111111-1111-4111-8111-111111111111";

function elegir(label: string, opcion: string) {
  fireEvent.focus(screen.getByRole("combobox", { name: label }));
  fireEvent.click(screen.getByRole("option", { name: opcion }));
}

describe("guardar una habilitación", () => {
  it("guarda, avisa «Habilitación guardada.» y vuelve al listado", async () => {
    const repo = {
      ...habilitaciones,
      listar: async () => [],
      clientes: async () => [{ id: CLIENTE, nombre: "Empresa Demo S.A.S" }],
      servicios: async () => [{ codigo: "srv-001", nombre: "Consulta de ficha local", activo: true }],
      preciosDe: async () => ({ pactado: null, costoBase: null }),
      crear: vi.fn(async () => ({}) as Habilitacion),
    } satisfies HabilitacionesRepositorio;
    render(<FormularioHabilitacion repo={repo} />);
    await screen.findByRole("combobox", { name: "Compañía" });
    expect(screen.getAllByRole("group")).toHaveLength(4);

    elegir("Compañía", "Empresa Demo S.A.S");
    elegir("Servicio", "Consulta de ficha local");
    fireEvent.change(screen.getByLabelText("Consultas que incluye"), { target: { value: "100" } });
    fireEvent.change(screen.getByLabelText("Precio por consulta (pesos)"), { target: { value: "900" } });
    fireEvent.click(screen.getByRole("button", { name: "Habilitar al cliente" }));

    expect(await screen.findByText("Habilitación guardada.")).toBeInTheDocument();
    expect(repo.crear).toHaveBeenCalledTimes(1);
    expect(push).toHaveBeenCalledWith("/habilitaciones");
  });
});
