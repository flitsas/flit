import { fireEvent, render, screen, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { ConsultaPersonalizada, type ConsultaPersonalizadaProps } from "@/components/reportes/ConsultaPersonalizada";
import { ReportesIruc } from "@/components/reportes/ReportesIruc";
import { ApiError } from "@/lib/api";
import type { FilaPersonalizada, SolicitudConsulta } from "@/lib/reportes/consulta-personalizada";
import { crearReportesDeMuestra } from "@/lib/reportes/muestra";

const FILAS: FilaPersonalizada[] = [
  { id: "c1", fecha: "2026-12-02T11:00:00+00:00", servicio: "Consulta de placa", resultado: "Exitosa", quienConsulto: "Cliente API", placa: "AAA123", compania: "Empresa Demo" },
  { id: "c2", fecha: "2026-12-03T11:00:00+00:00", servicio: "Consulta de ficha", resultado: "Fallida", quienConsulto: "Operador Demo", placa: null, compania: "Empresa Demo" },
];

/** Igual que el servidor: entrega solo los campos pedidos y pagina. */
function repoDe(filas: FilaPersonalizada[] = FILAS) {
  return {
    ejecutar: vi.fn(async ({ campos, pagina, tamano }: SolicitudConsulta) => ({
      total: filas.length,
      pagina,
      tamano,
      filas: filas.slice((pagina - 1) * tamano, pagina * tamano).map((f) => ({ id: f.id, ...Object.fromEntries(campos.map((c) => [c, f[c]])) })),
    })),
  };
}

const catalogo = { servicios: async () => [{ id: "PLACA", nombre: "Consulta de placa", campo: "placa" }] };
const empresas = { clientes: async () => [{ id: "t1", nombre: "Empresa Demo" }] };

function montar(props: Partial<ConsultaPersonalizadaProps> = {}) {
  const repo = repoDe();
  render(<ConsultaPersonalizada repo={repo} catalogo={catalogo} empresas={empresas} {...props} />);
  return repo;
}

const encabezados = () => screen.getAllByRole("columnheader").map((h) => h.textContent);
const elegir = (campo: string, opcion: string) => {
  fireEvent.focus(screen.getByRole("combobox", { name: campo }));
  fireEvent.click(screen.getByRole("combobox", { name: campo }));
  fireEvent.mouseDown(screen.getByRole("option", { name: opcion }));
  const sigue = screen.queryByRole("option", { name: opcion });
  if (sigue) fireEvent.click(sigue);
};

describe("Consulta personalizada: pestaña y resultado (HU #15166)", () => {
  it("Pestaña: va después de «Reporte detallado»", () => {
    render(<ReportesIruc repo={crearReportesDeMuestra(0)} />);
    expect(screen.getAllByRole("tab").map((t) => t.textContent)).toEqual([
      "Resumen",
      "Por compañía",
      "En vivo",
      "Reporte detallado",
      "Consulta personalizada",
    ]);
  });

  it("Resultado: muestra el cargador de FLIT y luego la tabla con cuántas consultas salieron", async () => {
    const repo = montar();
    expect(screen.getByRole("status", { name: "Consultando…" })).toBeInTheDocument();
    expect(await screen.findByText("Salieron 2 consultas.")).toBeInTheDocument();
    expect(encabezados()).toEqual(["Fecha", "Servicio", "Resultado", "Quién consultó", "Placa", "Compañía"]);

    elegir("Servicio", "Consulta de placa");
    elegir("Periodo", "Últimos 7 días");
    fireEvent.click(screen.getByRole("button", { name: "Buscar" }));
    await screen.findByText("Salieron 2 consultas.");
    expect(repo.ejecutar).toHaveBeenLastCalledWith(expect.objectContaining({ filtros: { periodo: "7dias", servicios: ["PLACA"] }, pagina: 1, tamano: 10 }));
  });

  it("Sin filas: la tabla lo dice con un estado vacío claro", async () => {
    montar({ repo: repoDe([]) });
    expect(await screen.findByText("No hay consultas para mostrar")).toBeInTheDocument();
    expect(screen.getByText("Salieron 0 consultas.")).toBeInTheDocument();
  });

  it("Error: ofrece «Reintentar» y conserva los filtros", async () => {
    const repo = repoDe();
    repo.ejecutar.mockRejectedValueOnce(new Error("x"));
    montar({ repo });
    fireEvent.change(screen.getByLabelText("Placas"), { target: { value: "AAA123" } });
    expect(await screen.findByText("No se pudo ejecutar la consulta.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /reintentar/i }));
    expect(await screen.findByText("Salieron 2 consultas.")).toBeInTheDocument();
    expect(screen.getByLabelText("Placas")).toHaveValue("AAA123");
  });

  it("un filtro mal escrito muestra el mensaje del servidor", async () => {
    const repo = repoDe();
    repo.ejecutar.mockRejectedValueOnce(new ApiError(400, "x", undefined, { placas: ["Placa no válida: ZZ."] }));
    montar({ repo });
    expect(await screen.findByText("Placa no válida: ZZ.")).toBeInTheDocument();
  });

  it("Cliente: no ve el filtro de empresa", async () => {
    montar();
    await screen.findByText("Salieron 2 consultas.");
    expect(screen.queryByRole("combobox", { name: "Empresa" })).not.toBeInTheDocument();
  });

  it("Super Admin: filtra por empresa", async () => {
    const repo = montar({ superAdmin: true });
    await screen.findByText("Salieron 2 consultas.");
    elegir("Empresa", "Empresa Demo");
    fireEvent.click(screen.getByRole("button", { name: "Buscar" }));
    await screen.findByText("Salieron 2 consultas.");
    expect(repo.ejecutar.mock.calls.at(-1)?.[0].filtros.tenantId).toBe("t1");
  });

  it("pagina en el servidor y busca solo en la página", async () => {
    const muchas = Array.from({ length: 14 }, (_, i) => ({ ...FILAS[0], id: `x${i}`, placa: `ABC${100 + i}` }));
    montar({ repo: repoDe(muchas) });
    await screen.findByText("Salieron 14 consultas.");
    fireEvent.change(screen.getByLabelText("Buscar en esta página"), { target: { value: "abc103" } });
    expect(within(screen.getByRole("table")).getByText("ABC103")).toBeInTheDocument();
    expect(within(screen.getByRole("table")).queryByText("ABC104")).not.toBeInTheDocument();
  });
});

describe("Consulta personalizada: datos a incluir (HU #15167)", () => {
  const COMPLETA = ["Fecha", "Servicio", "Resultado", "Quién consultó", "Placa", "Compañía"];
  async function abrir() {
    const repo = montar();
    await screen.findByRole("table");
    fireEvent.click(screen.getByRole("button", { name: /Datos a incluir/ }));
    return { repo, panel: screen.getByRole("dialog", { name: "Elegir columnas visibles" }) };
  }

  it("ofrece los campos en dos grupos y dice cuántos van", async () => {
    const { panel } = await abrir();
    expect(within(within(panel).getByRole("group", { name: "La consulta" })).getAllByRole("checkbox")).toHaveLength(3);
    expect(within(within(panel).getByRole("group", { name: "Quién y qué" })).getAllByRole("checkbox")).toHaveLength(3);
    expect(screen.getByRole("button", { name: "Datos a incluir (6 de 6)" })).toBeInTheDocument();
  });

  it("Desmarcar y marcar Placa: la tabla cambia al instante, sin volver a consultar", async () => {
    const { repo, panel } = await abrir();
    fireEvent.click(within(panel).getByLabelText("Placa"));
    expect(encabezados()).not.toContain("Placa");
    expect(screen.getByRole("button", { name: "Datos a incluir (5 de 6)" })).toBeInTheDocument();
    fireEvent.click(within(panel).getByLabelText("Placa"));
    expect(encabezados()).toEqual(COMPLETA);
    expect(repo.ejecutar).toHaveBeenCalledTimes(1);
  });

  it("Último campo: sigue marcado y avisa", async () => {
    const { panel } = await abrir();
    for (const c of COMPLETA.slice(1)) fireEvent.click(within(panel).getByLabelText(c));
    fireEvent.click(within(panel).getByLabelText("Fecha"));
    expect(within(panel).getByLabelText("Fecha")).toBeChecked();
    expect(within(panel).getByRole("status")).toHaveTextContent("Deje al menos una columna.");
    expect(encabezados()).toEqual(["Fecha"]);
  });

  it("Básica, Completa y ajuste suelto", async () => {
    const { panel } = await abrir();
    fireEvent.click(within(panel).getByRole("button", { name: "Básica" }));
    expect(encabezados()).toEqual(["Fecha", "Servicio", "Resultado"]);
    fireEvent.click(within(panel).getByRole("button", { name: "Completa" }));
    expect(encabezados()).toEqual(COMPLETA);
    fireEvent.click(within(panel).getByLabelText("Quién consultó"));
    expect(encabezados()).toEqual(COMPLETA.filter((c) => c !== "Quién consultó"));
  });
});
