import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, within } from "@testing-library/react";
import { ReporteDetallado } from "@/components/reportes/ReporteDetallado";
import { ReportesIruc } from "@/components/reportes/ReportesIruc";
import { crearConsultaDeMuestra } from "@/lib/consulta/muestra";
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
const reportes = (alcance?: "todas" | "mi-compania") => (
  <ProveedorUsuarioTablas usuarioId="u1">
    <ReportesIruc repo={crearReportesDeMuestra(0)} alcance={alcance} />
  </ProveedorUsuarioTablas>
);
async function irADetallado(alcance?: "todas" | "mi-compania") {
  render(
    <ProveedorUsuarioTablas usuarioId="u1">
      <ReporteDetallado repo={crearConsultaDeMuestra({ retardoMs: 0 })} superAdmin={alcance !== "mi-compania"} />
    </ProveedorUsuarioTablas>,
  );
  await screen.findByRole("table");
}

beforeEach(() => {
  hojas.length = 0;
  olvidarColumnasEnMemoria();
});

describe("Reporte detallado: columnas visibles (HU #15193)", () => {
  it("Ocultar: la columna se quita de la tabla y del Excel", async () => {
    await irADetallado();
    expect(encabezados()).toEqual(["Fecha", "Servicio", "Resultado", "Quién consultó", "Placa", "Desde", "Valor cobrado", "Compañía"]);
    abrir();
    fireEvent.click(casilla("Desde"));
    expect(encabezados()).toEqual(["Fecha", "Servicio", "Resultado", "Quién consultó", "Placa", "Valor cobrado", "Compañía"]);
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    expect(hojas[0].columns.map((c) => c.header)).toEqual(["Fecha", "Servicio", "Resultado", "Quién consultó", "Placa", "Valor cobrado", "Compañía"]);
    expect(hojas[0].rows.every((f) => f.length === 7)).toBe(true);
  });

  it("sin cambios el Excel trae todas las columnas de siempre", async () => {
    await irADetallado("mi-compania");
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    expect(hojas[0].columns.map((c) => c.header)).toEqual(["Fecha", "Servicio", "Resultado", "Quién consultó", "Placa", "Desde"]);
  });

  it("Última columna: sigue visible y avisa «Deje al menos una columna.»", async () => {
    await irADetallado("mi-compania");
    abrir();
    for (const c of ["Fecha", "Servicio", "Resultado", "Quién consultó", "Desde"]) fireEvent.click(casilla(c));
    fireEvent.click(casilla("Placa"));
    expect(encabezados()).toEqual(["Placa"]);
    expect(within(panel()).getByRole("status")).toHaveTextContent("Deje al menos una columna.");
  });
});

describe("Reporte detallado: orden de la pantalla", () => {
  it("filtros, totales y una barra sobre la tabla con búsqueda, conteo, columnas y Excel", async () => {
    await irADetallado();
    // Sin subtítulo repetido (ya están «Reportes» y la pestaña), pero la región conserva su nombre.
    expect(screen.queryByRole("heading", { name: "Reporte detallado" })).not.toBeInTheDocument();
    expect(screen.getByRole("region", { name: "Reporte detallado" })).toBeInTheDocument();
    const enOrden = [
      screen.getByRole("button", { name: "Buscar" }),
      screen.getByText("Tasa de éxito"),
      screen.getByLabelText("Buscar en la tabla"),
      screen.getByText(/^\d[\d.]* consultas?$/),
      screen.getByRole("button", { name: /^Columnas visibles/ }),
      screen.getByRole("button", { name: "Descargar Excel" }),
      screen.getByRole("table"),
    ];
    enOrden.slice(1).forEach((el, i) => expect(enOrden[i].compareDocumentPosition(el) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy());
  });
});

describe("Resumen y Por compañía: columnas visibles (HU #15193)", () => {
  it("Resumen: oculta y muestra columnas de la gráfica y del Excel", async () => {
    render(reportes());
    const barras = await screen.findByTestId("barras-servicio");
    expect(barras).toHaveTextContent(/exitosas · .* fallidas? · ingreso/);
    abrir();
    fireEvent.click(casilla("Ingreso"));
    expect(screen.getByTestId("barras-servicio")).not.toHaveTextContent("ingreso");
    fireEvent.click(screen.getAllByRole("button", { name: "Descargar Excel" })[0]);
    expect(hojas[0].columns.map((c) => c.header)).toEqual(["Servicio", "Consultas", "Exitosas", "Fallidas"]);
    fireEvent.click(casilla("Ingreso"));
    expect(screen.getByTestId("barras-servicio")).toHaveTextContent("ingreso");
  });

  it("Por compañía: tiene su propio selector, con Margen para quien ve todas", async () => {
    render(reportes());
    fireEvent.click(await screen.findByRole("tab", { name: "Por compañía" }));
    await screen.findByTestId("barras-compania");
    abrir();
    expect(screen.getByRole("button", { name: "Columnas visibles (5 de 5)" })).toBeInTheDocument();
    fireEvent.click(casilla("Margen"));
    expect(screen.getByTestId("barras-compania")).not.toHaveTextContent("margen");
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    expect(hojas[0].columns.map((c) => c.header)).toEqual(["Compañía", "Consultas", "Exitosas", "Fallidas", "Ingreso"]);
  });

  it("Última columna: sigue visible y avisa", async () => {
    render(reportes());
    await screen.findByTestId("barras-servicio");
    abrir();
    for (const c of ["Consultas", "Exitosas", "Fallidas"]) fireEvent.click(casilla(c));
    fireEvent.click(casilla("Ingreso"));
    expect(within(panel()).getByRole("status")).toHaveTextContent("Deje al menos una columna.");
    expect(casilla("Ingreso")).toBeChecked();
  });

  it("Margen para el cliente: no se ofrece en el selector ni en el Excel", async () => {
    render(reportes("mi-compania"));
    fireEvent.click(await screen.findByRole("tab", { name: "Por compañía" }));
    await screen.findByTestId("barras-compania");
    abrir();
    expect(screen.getByRole("button", { name: "Columnas visibles (4 de 4)" })).toBeInTheDocument();
    expect(within(panel()).queryByLabelText("Margen")).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    expect(hojas[0].columns.map((c) => c.header)).not.toContain("Margen");
  });
});
