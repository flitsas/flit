import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, within } from "@testing-library/react";
import { InicioIruc } from "@/components/InicioIruc";
import { HistorialConsultas } from "@/components/consulta/HistorialConsultas";
import { crearConsultaDeMuestra } from "@/lib/consulta/muestra";
import type { DatosInicio } from "@/lib/inicio/api";
import { ProveedorUsuarioTablas } from "@/lib/tablas/UsuarioTablas";
import { olvidarColumnasEnMemoria } from "@/lib/tablas/useColumnasVisibles";

const descargas: string[] = [];
vi.mock("@/lib/exportar/csv", async (original) => ({
  ...(await original<typeof import("@/lib/exportar/csv")>()),
  descargarCsv: (_nombre: string, contenido: string) => {
    descargas.push(contenido);
  },
}));
vi.mock("next/navigation", () => ({ useRouter: () => ({ push: vi.fn() }) }));

const DATOS: DatosInicio = {
  hoy: "2026-12-03",
  habilitaciones: [{ id: "ficha-local", nombre: "Consulta de ficha local", total: 10, usado: 1 }],
  consultasDelMes: [
    { id: "1", fecha: "2026-12-03T15:42:00Z", servicioId: "ficha-local", servicio: "Consulta de ficha local", usuario: "Admin", origen: "web", resultado: "Exitosa" },
  ],
  consultasHoy: 1,
  fallidasDelMes: 0,
  gastoDelMes: 900,
};

const encabezados = () => screen.getAllByRole("columnheader").map((h) => h.textContent);
const panelColumnas = () => screen.getByRole("dialog", { name: "Elegir columnas visibles" });
const casilla = (nombre: string) => within(panelColumnas()).getByLabelText(nombre);
const abrir = (nombre: RegExp) => fireEvent.click(screen.getByRole("button", { name: nombre }));
const conUsuario = (ui: React.ReactNode, id = "u1") => <ProveedorUsuarioTablas usuarioId={id}>{ui}</ProveedorUsuarioTablas>;

beforeEach(() => {
  descargas.length = 0;
  olvidarColumnasEnMemoria();
});
afterEach(() => vi.clearAllMocks());

describe("Historial: columnas visibles (HU #15191)", () => {
  const repo = () => crearConsultaDeMuestra({ retardoMs: 0 });

  it("Ocultar: «Servicio» desaparece al instante, el contador baja en uno y volver a marcarla la devuelve", async () => {
    render(conUsuario(<HistorialConsultas repo={repo()} />));
    await screen.findByRole("table");
    expect(screen.getByRole("button", { name: "Columnas visibles (5 de 5)" })).toBeInTheDocument();
    abrir(/Columnas visibles/);
    fireEvent.click(casilla("Servicio"));
    expect(encabezados()).toEqual(["Fecha", "Quién consultó", "Desde", "Resultado", "Acciones"]);
    expect(screen.getByRole("button", { name: "Columnas visibles (4 de 5)" })).toBeInTheDocument();
    fireEvent.click(casilla("Servicio"));
    expect(encabezados()).toEqual(["Fecha", "Servicio", "Quién consultó", "Desde", "Resultado", "Acciones"]);
  });

  it("se recuerda al volver a abrir la pantalla, por usuario", async () => {
    const a = render(conUsuario(<HistorialConsultas repo={repo()} />));
    await screen.findByRole("table");
    abrir(/Columnas visibles/);
    fireEvent.click(casilla("Desde"));
    a.unmount();
    render(conUsuario(<HistorialConsultas repo={repo()} />));
    await screen.findByRole("table");
    expect(encabezados()).toEqual(["Fecha", "Servicio", "Quién consultó", "Resultado", "Acciones"]);
    a.unmount();
    render(conUsuario(<HistorialConsultas repo={repo()} />, "u2"));
    await screen.findAllByRole("table");
    expect(screen.getAllByRole("columnheader").map((h) => h.textContent)).toContain("Desde");
  });

  it("Última columna: sigue visible y avisa «Deje al menos una columna.»", async () => {
    render(conUsuario(<HistorialConsultas repo={repo()} />));
    await screen.findByRole("table");
    abrir(/Columnas visibles/);
    for (const c of ["Fecha", "Servicio", "Quién consultó", "Desde"]) fireEvent.click(casilla(c));
    fireEvent.click(casilla("Resultado"));
    expect(encabezados()).toEqual(["Resultado", "Acciones"]);
    expect(within(panelColumnas()).getByRole("status")).toHaveTextContent("Deje al menos una columna.");
  });

  it("la columna Acciones no es ocultable y sigue disponible", async () => {
    render(conUsuario(<HistorialConsultas repo={repo()} />));
    await screen.findByRole("table");
    abrir(/Columnas visibles/);
    expect(within(panelColumnas()).queryByLabelText("Acciones")).not.toBeInTheDocument();
  });

  it("Exportar: el archivo trae solo las columnas visibles", async () => {
    render(conUsuario(<HistorialConsultas repo={repo()} />));
    await screen.findByRole("table");
    abrir(/Columnas visibles/);
    fireEvent.click(casilla("Servicio"));
    fireEvent.click(casilla("Desde"));
    fireEvent.click(screen.getByRole("button", { name: "Exportar CSV" }));
    expect(descargas).toHaveLength(1);
    expect(descargas[0].split("\r\n")[0]).toBe("Fecha;Quién consultó;Resultado");
  });

  it("sin cambios, el CSV conserva las cinco columnas de siempre", async () => {
    render(conUsuario(<HistorialConsultas repo={repo()} />));
    await screen.findByRole("table");
    fireEvent.click(screen.getByRole("button", { name: "Exportar CSV" }));
    expect(descargas[0].split("\r\n")[0]).toBe("Fecha;Servicio;Quién consultó;Desde;Resultado");
  });

  it("al ocultar una columna filtrada se quita su filtro (no quedan filtros invisibles)", async () => {
    render(conUsuario(<HistorialConsultas repo={repo()} />));
    await screen.findByRole("table");
    fireEvent.click(screen.getByRole("button", { name: "Filtrar Quién consultó" }));
    fireEvent.change(within(screen.getByRole("dialog", { name: "Filtro de Quién consultó" })).getByRole("textbox"), { target: { value: "zzz-no-existe" } });
    fireEvent.click(screen.getByRole("button", { name: "Aplicar" }));
    expect(await screen.findByText("Ninguna consulta coincide con los filtros elegidos.")).toBeInTheDocument();
    abrir(/Columnas visibles/);
    fireEvent.click(casilla("Quién consultó"));
    expect(await screen.findByRole("table")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Filtrar Quién consultó/ })).not.toBeInTheDocument();
  });
});

describe("Inicio: columnas visibles (HU #15191)", () => {
  it("Última columna: queda una sola y sigue visible con el aviso", async () => {
    render(conUsuario(<InicioIruc cargar={() => Promise.resolve(DATOS)} />));
    await screen.findByRole("table");
    expect(encabezados()).toEqual(["Fecha", "Servicio", "Consultado por", "Resultado", "Cobro"]);
    abrir(/Columnas visibles \(5 de 5\)/);
    for (const c of ["Fecha", "Servicio", "Consultado por", "Resultado"]) fireEvent.click(casilla(c));
    fireEvent.click(casilla("Cobro"));
    expect(encabezados()).toEqual(["Cobro"]);
    expect(within(panelColumnas()).getByRole("status")).toHaveTextContent("Deje al menos una columna.");
  });

  it("oculta y vuelve a mostrar una columna; el Super Admin también elige «Compañía»", async () => {
    render(conUsuario(<InicioIruc superAdmin cargar={() => Promise.resolve(DATOS)} companias={() => Promise.resolve([])} />));
    await screen.findByRole("table");
    abrir(/Columnas visibles \(6 de 6\)/);
    fireEvent.click(casilla("Compañía"));
    expect(encabezados()).not.toContain("Compañía");
    fireEvent.click(casilla("Compañía"));
    expect(encabezados()).toContain("Compañía");
  });
});
