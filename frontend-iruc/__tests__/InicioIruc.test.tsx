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
    {
      id: "1",
      fecha: "2026-12-03T15:42:00Z",
      servicioId: "ficha-local",
      servicio: "Consulta de ficha local",
      usuario: "Admin de compañía",
      origen: "web",
      resultado: "Exitosa",
    },
    {
      id: "2",
      fecha: "2026-12-02T21:05:00Z",
      servicioId: "estado-cuenta",
      servicio: "Estado de cuenta",
      usuario: "Admin de compañía",
      origen: "web",
      resultado: "Fallida",
    },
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
    // 1 consulta cobrada en 3 días del mes: al ritmo actual, 19 consultas alcanzan unos 57 días.
    expect(screen.getByText("Quedan 19 · te alcanza unos 57 días")).toBeInTheDocument();
  });

  it("lista los servicios disponibles y las últimas consultas", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(DATOS)} />);
    expect(await screen.findByText("Servicios disponibles")).toBeInTheDocument();
    expect(screen.getAllByText("Consulta de ficha local").length).toBeGreaterThan(0);
    expect(screen.getByText("No descontada")).toBeInTheDocument();
  });

  it("avisa cuando al cupo le queda poco", async () => {
    const casi = {
      ...DATOS,
      habilitaciones: [{ id: "ficha-local", nombre: "Consulta de ficha local", total: 10, usado: 9 }],
    };
    render(<InicioIruc cargar={() => Promise.resolve(casi)} />);
    expect(await screen.findByText("Te quedan 1 consulta del ciclo")).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Para atender" })).toBeInTheDocument();
  });

  it("muestra el error si no carga", async () => {
    render(<InicioIruc cargar={() => Promise.reject(new Error("caído"))} />);
    expect(await screen.findByText("No se pudo cargar el inicio.")).toBeInTheDocument();
  });

  it("al Super Admin le muestra la columna Compañía con el nombre de cada consulta", async () => {
    const conCompania = {
      ...DATOS,
      consultasDelMes: [{ ...DATOS.consultasDelMes[0], compania: "Transportes Norte" }],
      habilitaciones: [{ ...DATOS.habilitaciones[0], cliente: "Transportes Norte" }],
    };
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(conCompania)} companias={() => Promise.resolve([{ id: "t-1", nombre: "Transportes Norte" }])} />);
    expect(await screen.findByRole("columnheader", { name: "Compañía" })).toBeInTheDocument();
    expect(screen.getAllByText(/Transportes Norte/).length).toBeGreaterThan(0);
  });

  it("muestra el nombre oficial de la compañía aunque las filas guarden nombres distintos", async () => {
    // Misma compañía (t-1): la consulta guarda un nombre viejo y la habilitación otro. Se muestra el de Identidad.
    const mezclado = {
      ...DATOS,
      consultasDelMes: [{ ...DATOS.consultasDelMes[0], companiaId: "t-1", compania: "Empresa Demo S.A.S" }],
      habilitaciones: [{ ...DATOS.habilitaciones[0], companiaId: "t-1", cliente: "Empresa Demo FLIT" }],
    };
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(mezclado)} companias={() => Promise.resolve([{ id: "t-1", nombre: "Empresa Demo FLIT" }])} />);
    expect(await screen.findByRole("columnheader", { name: "Compañía" })).toBeInTheDocument();
    expect(screen.queryByText("Empresa Demo S.A.S")).not.toBeInTheDocument();
    expect(screen.getAllByText(/Empresa Demo FLIT/).length).toBeGreaterThan(0);
  });

  it("al usuario de una compañía no le muestra la columna Compañía ni consulta las compañías", async () => {
    const listar = vi.fn(() => Promise.resolve([{ id: "t-1", nombre: "Transportes Norte" }]));
    render(<InicioIruc cargar={() => Promise.resolve(DATOS)} companias={listar} />);
    expect(await screen.findByText("Servicios disponibles")).toBeInTheDocument();
    expect(screen.queryByRole("columnheader", { name: "Compañía" })).not.toBeInTheDocument();
    expect(listar).not.toHaveBeenCalled();
  });
});
