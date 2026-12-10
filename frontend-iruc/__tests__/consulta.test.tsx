import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { ConsultaRapida } from "@/components/consulta/ConsultaRapida";
import { HistorialConsultas } from "@/components/consulta/HistorialConsultas";
import { crearConsultaDeMuestra, FALLO_DE_MUESTRA, historialDeMuestra } from "@/lib/consulta/muestra";
import type { ConsultaRepositorio } from "@/lib/consulta/repositorio";

function elegir(label: string, opcion: string) {
  fireEvent.focus(screen.getByRole("combobox", { name: label }));
  fireEvent.click(screen.getByRole("option", { name: opcion }));
}

function filasDeLaTabla() {
  return within(screen.getByRole("table")).getAllByRole("row").length - 1;
}

describe("ConsultaRapida (HU #14858)", () => {
  it("con el cupo agotado el botón queda deshabilitado y se explica", async () => {
    render(<ConsultaRapida repo={crearConsultaDeMuestra({ cupo: { total: 10, usado: 10 }, retardoMs: 0 })} />);
    expect(await screen.findByText("Cupo agotado")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Consultar" })).toBeDisabled();
  });

  it("una consulta exitosa descuenta del cupo y no repite el dato consultado", async () => {
    render(<ConsultaRapida repo={crearConsultaDeMuestra({ cupo: { total: 10, usado: 2 }, retardoMs: 0 })} />);
    await screen.findByTestId("cupo");
    elegir("Servicio", "Consulta de ficha técnica");
    fireEvent.change(screen.getByLabelText("Placa"), { target: { value: "ABC123" } });
    fireEvent.click(screen.getByRole("button", { name: "Consultar" }));
    expect(await screen.findByRole("heading", { name: "Resultado de la consulta" })).toBeInTheDocument();
    expect(screen.getByText("Estado licencia")).toBeInTheDocument();
    expect(screen.getByTestId("cupo")).toHaveTextContent("3 de 10");
    expect(screen.queryByText("ABC123")).not.toBeInTheDocument();
  });

  it("un fallo del proveedor se avisa y no descuenta el cupo", async () => {
    render(<ConsultaRapida repo={crearConsultaDeMuestra({ cupo: { total: 10, usado: 2 }, retardoMs: 0 })} />);
    await screen.findByTestId("cupo");
    elegir("Servicio", "Consulta de ficha técnica");
    fireEvent.change(screen.getByLabelText("Placa"), { target: { value: FALLO_DE_MUESTRA } });
    fireEvent.click(screen.getByRole("button", { name: "Consultar" }));
    expect(await screen.findByText("El proveedor no respondió")).toBeInTheDocument();
    expect(screen.getByTestId("cupo")).toHaveTextContent("2 de 10");
  });

  it("pide servicio y dato antes de consultar", async () => {
    const repo = crearConsultaDeMuestra({ retardoMs: 0 });
    const consultar = vi.spyOn(repo, "consultar");
    render(<ConsultaRapida repo={repo} />);
    await screen.findByTestId("cupo");
    fireEvent.click(screen.getByRole("button", { name: "Consultar" }));
    expect(await screen.findByText("Elige el servicio que vas a consultar.")).toBeInTheDocument();
    expect(consultar).not.toHaveBeenCalled();
  });

  it("sin servicios habilitados muestra el estado vacío", async () => {
    const base = crearConsultaDeMuestra({ retardoMs: 0 });
    render(<ConsultaRapida repo={{ ...base, servicios: async () => [] }} />);
    expect(await screen.findByText("No tienes servicios habilitados")).toBeInTheDocument();
  });

  it("muestra cargando y luego error con reintento", async () => {
    const base = crearConsultaDeMuestra({ retardoMs: 0 });
    const servicios = vi.fn().mockRejectedValueOnce(new Error("x")).mockImplementation(base.servicios);
    render(<ConsultaRapida repo={{ ...base, servicios }} />);
    expect(screen.getByTestId("ui-loading")).toBeInTheDocument();
    expect(await screen.findByText("No se pudo cargar la consulta.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /reintentar/i }));
    expect(await screen.findByTestId("cupo")).toBeInTheDocument();
  });
});

describe("HistorialConsultas (HU #14858)", () => {
  const repo = () => crearConsultaDeMuestra({ retardoMs: 0 });

  it("lista el historial con la acción Ver consulta, sin el dato en la tabla", async () => {
    render(<HistorialConsultas repo={repo()} />);
    await screen.findByRole("table");
    expect(filasDeLaTabla()).toBe(6);
    const encabezados = screen.getAllByRole("columnheader").map((h) => h.textContent);
    expect(encabezados).toEqual(["Fecha", "Servicio", "Quién consultó", "Desde", "Resultado", "Acciones"]);
    expect(screen.queryByText("DATO-DE-MUESTRA")).not.toBeInTheDocument();
    expect(screen.getAllByText("Exitosa").length).toBeGreaterThan(0);
  });

  it("Ver consulta abre el detalle con el dato consultado y su respuesta", async () => {
    render(<HistorialConsultas repo={repo()} />);
    await screen.findByRole("table");
    fireEvent.click(screen.getAllByRole("button", { name: /Acciones para la consulta de/ })[0]);
    fireEvent.click(screen.getByText("Ver consulta"));
    expect(await screen.findByText("DATO-DE-MUESTRA")).toBeInTheDocument();
    expect(screen.getByText("Consulta realizada")).toBeInTheDocument();
    expect(screen.getByText("Dato consultado")).toBeInTheDocument();
  });

  it("el filtro por resultado muestra solo ese resultado", async () => {
    render(<HistorialConsultas repo={repo()} />);
    await screen.findByRole("table");
    elegir("Resultado", "Fallida");
    await waitFor(() => expect(filasDeLaTabla()).toBe(2));
    expect(screen.queryByText("Exitosa")).not.toBeInTheDocument();
  });

  it("el filtro por servicio y por fecha acotan los resultados", async () => {
    render(<HistorialConsultas repo={repo()} />);
    await screen.findByRole("table");
    fireEvent.change(screen.getByLabelText("Desde"), { target: { value: "2026-11-30" } });
    await waitFor(() => expect(filasDeLaTabla()).toBe(3));
    elegir("Servicio", "Validación de documento");
    await waitFor(() => expect(filasDeLaTabla()).toBe(1));
    fireEvent.change(screen.getByLabelText("Hasta"), { target: { value: "2026-11-29" } });
    expect(await screen.findByText("No hay consultas para mostrar")).toBeInTheDocument();
  });

  it("sin coincidencias ofrece quitar los filtros", async () => {
    render(<HistorialConsultas repo={repo()} />);
    await screen.findByRole("table");
    fireEvent.change(screen.getByLabelText("Desde"), { target: { value: "2027-01-01" } });
    expect(await screen.findByText("Ninguna consulta coincide con los filtros elegidos.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Quitar filtros" }));
    await screen.findByRole("table");
  });

  it("sin consultas muestra el estado vacío sin acción de filtros", async () => {
    render(<HistorialConsultas repo={crearConsultaDeMuestra({ historial: [], retardoMs: 0 })} />);
    expect(await screen.findByText("Todavía no se ha hecho ninguna consulta.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Quitar filtros" })).not.toBeInTheDocument();
  });

  it("muestra cargando y luego error con reintento", async () => {
    const base = repo();
    const historial = vi.fn().mockRejectedValueOnce(new Error("x")).mockImplementation(base.historial);
    const r: ConsultaRepositorio = { ...base, historial };
    render(<HistorialConsultas repo={r} />);
    expect(screen.getByTestId("ui-loading")).toBeInTheDocument();
    expect(await screen.findByText("No se pudo cargar el historial.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /reintentar/i }));
    expect(await screen.findByRole("table")).toBeInTheDocument();
  });

  it("pagina con los tamaños 10/20/30/50", async () => {
    const muchas = Array.from({ length: 25 }, (_, i) => ({ ...historialDeMuestra()[0], id: `con-x${i}` }));
    render(<HistorialConsultas repo={crearConsultaDeMuestra({ historial: muchas, retardoMs: 0 })} />);
    await screen.findByRole("table");
    expect(filasDeLaTabla()).toBe(10);
    const select = screen.getByRole("combobox", { name: /filas por página/i });
    expect(within(select).getAllByRole("option").map((o) => o.textContent)).toEqual(["10", "20", "30", "50"]);
  });
});
