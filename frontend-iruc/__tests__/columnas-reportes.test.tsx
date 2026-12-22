import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, within } from "@testing-library/react";
import { PorCompania } from "@/components/reportes/PorCompania";
import { ReportesIruc } from "@/components/reportes/ReportesIruc";
import { crearReportesDeMuestra } from "@/lib/reportes/muestra";
import { ProveedorUsuarioTablas } from "@/lib/tablas/UsuarioTablas";
import { olvidarColumnasEnMemoria } from "@/lib/tablas/useColumnasVisibles";
import type { XlsxSheet } from "@/lib/exportar/xlsx";

const hojas: XlsxSheet[] = [];
vi.mock("@/lib/exportar/xlsx", async (original) => ({
  ...(await original<typeof import("@/lib/exportar/xlsx")>()),
  buildXlsx: (hoja: XlsxSheet) => {
    hojas.push(hoja);
    return new Uint8Array(new ArrayBuffer(0));
  },
}));
vi.mock("@/lib/exportar/descarga", async (original) => ({ ...(await original<typeof import("@/lib/exportar/descarga")>()), descargarArchivo: () => undefined }));

const panel = () => screen.getByRole("dialog", { name: "Elegir columnas visibles" });
const casilla = (n: string) => within(panel()).getByLabelText(n);
const abrir = () => fireEvent.click(screen.getByRole("button", { name: /Columnas visibles/ }));
const encabezados = () => screen.getAllByRole("columnheader").map((h) => h.textContent);
async function verTabla() {
  render(
    <ProveedorUsuarioTablas usuarioId="u1">
      <PorCompania repo={crearReportesDeMuestra(0)} />
    </ProveedorUsuarioTablas>,
  );
  await screen.findByRole("table");
}

beforeEach(() => {
  hojas.length = 0;
  olvidarColumnasEnMemoria();
});

describe("Por compañía: columnas visibles (HU #15193)", () => {
  it("muestra todas las columnas, con Margen para quien ve todas las compañías", async () => {
    await verTabla();
    expect(encabezados()).toEqual(["Compañía", "Consultas", "Exitosas", "Fallidas", "Ingreso", "Margen"]);
    expect(screen.getByRole("button", { name: "Columnas visibles (5 de 5)" })).toBeInTheDocument();
  });

  it("Ocultar: la columna se quita de la tabla y del Excel", async () => {
    await verTabla();
    abrir();
    fireEvent.click(casilla("Margen"));
    expect(encabezados()).toEqual(["Compañía", "Consultas", "Exitosas", "Fallidas", "Ingreso"]);
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    expect(hojas[0].columns.map((c) => c.header)).toEqual(["Compañía", "Consultas", "Exitosas", "Fallidas", "Ingreso"]);
    expect(hojas[0].rows).toHaveLength(3);
    expect(hojas[0].rows.every((f) => f.length === 5)).toBe(true);
    fireEvent.click(casilla("Margen"));
    expect(encabezados()).toContain("Margen");
  });

  it("sin cambios el Excel trae todas las columnas", async () => {
    await verTabla();
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    expect(hojas[0].columns.map((c) => c.header)).toEqual(["Compañía", "Consultas", "Exitosas", "Fallidas", "Ingreso", "Margen"]);
  });

  it("Última columna: sigue visible y avisa «Deje al menos una columna.»", async () => {
    await verTabla();
    abrir();
    for (const c of ["Consultas", "Exitosas", "Fallidas", "Margen"]) fireEvent.click(casilla(c));
    fireEvent.click(casilla("Ingreso"));
    expect(within(panel()).getByRole("status")).toHaveTextContent("Deje al menos una columna.");
    expect(casilla("Ingreso")).toBeChecked();
  });
});

describe("Reportes: «Por compañía» solo para el Super Admin", () => {
  it("el cliente no ve la pestaña", () => {
    render(<ReportesIruc repo={crearReportesDeMuestra(0)} alcance="mi-compania" verDinero consultas={{ repo: { ejecutar: async () => ({ total: 0, pagina: 1, tamano: 10, filas: [] }) } }} />);
    expect(screen.queryByRole("tab", { name: "Por compañía" })).not.toBeInTheDocument();
  });
});
