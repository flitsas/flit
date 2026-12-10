import { describe, expect, it, vi } from "vitest";
import { render, screen } from "@testing-library/react";
import { InicioIruc } from "@/components/InicioIruc";
import type { DatosInicio } from "@/lib/inicio/api";

vi.mock("next/navigation", () => ({ useRouter: () => ({ push: vi.fn() }) }));

const DATOS: DatosInicio = {
  hoy: "2026-12-03",
  habilitaciones: [
    { id: "ficha-local", nombre: "Consulta de ficha local", total: 10, usado: 1 },
    { id: "estado-cuenta", nombre: "Estado de cuenta", total: 10, usado: 0 },
  ],
  consultasDelMes: [
    { id: "1", fecha: "2026-12-03T15:42:00Z", servicioId: "ficha-local", servicio: "Consulta de ficha local", usuario: "Admin de compañía", origen: "web", resultado: "Exitosa" },
    { id: "2", fecha: "2026-12-02T21:05:00Z", servicioId: "estado-cuenta", servicio: "Estado de cuenta", usuario: "Admin de compañía", origen: "web", resultado: "Fallida" },
  ],
  consultasHoy: 1,
  fallidasDelMes: 1,
  gastoDelMes: 900,
};

describe("InicioIruc", () => {
  it("muestra el título y el cupo real del ciclo", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(DATOS)} />);
    expect(await screen.findByRole("heading", { level: 1, name: "Inicio de IRUC" })).toBeInTheDocument();
    expect(screen.getByText("1 de 20")).toBeInTheDocument();
    expect(screen.getByText("Quedan 19 consultas del ciclo")).toBeInTheDocument();
  });

  it("lista los servicios disponibles y las últimas consultas", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(DATOS)} />);
    expect(await screen.findByText("Servicios disponibles")).toBeInTheDocument();
    expect(screen.getAllByText("Consulta de ficha local").length).toBeGreaterThan(0);
    expect(screen.getByText("No descontada")).toBeInTheDocument();
  });

  it("avisa cuando al cupo le queda poco", async () => {
    const casi = { ...DATOS, habilitaciones: [{ id: "ficha-local", nombre: "Consulta de ficha local", total: 10, usado: 9 }] };
    render(<InicioIruc cargar={() => Promise.resolve(casi)} />);
    expect(await screen.findByText(/Te quedan 1 de 10 consultas del ciclo/)).toBeInTheDocument();
  });

  it("muestra el error si no carga", async () => {
    render(<InicioIruc cargar={() => Promise.reject(new Error("caído"))} />);
    expect(await screen.findByText("No se pudo cargar el inicio.")).toBeInTheDocument();
  });
});
