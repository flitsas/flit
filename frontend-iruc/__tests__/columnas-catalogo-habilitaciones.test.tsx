import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, within } from "@testing-library/react";
import { ListadoCatalogo } from "@/components/catalogo/ListadoCatalogo";
import { ListadoHabilitaciones } from "@/components/habilitaciones/ListadoHabilitaciones";
import { crearCatalogoDeMuestra, semillaDeMuestra } from "@/lib/catalogo/muestra";
import type { HabilitacionesRepositorio } from "@/lib/habilitaciones/repositorio";
import type { Habilitacion } from "@/lib/habilitaciones/tipos";
import { ProveedorUsuarioTablas } from "@/lib/tablas/UsuarioTablas";

vi.mock("next/navigation", () => ({ useRouter: () => ({ push: vi.fn() }) }));

const HAB: Habilitacion = {
  id: "h1",
  tenantId: "t1",
  cliente: "Transportes Norte",
  servicioCodigo: "ficha-local",
  servicioNombre: "Consulta de ficha local",
  precio: 900,
  moneda: "COP",
  cupoTotal: 10,
  consumido: 2,
  restante: 8,
  porcentaje: 20,
  estado: "Activa",
  saldoAFavor: 0,
  inicio: "2026-12-01",
  fin: null,
  campoConsulta: "placa",
  claveConsulta: "placa",
  camposRespuesta: [],
};
const repoHab = (): HabilitacionesRepositorio => ({ listar: () => Promise.resolve([HAB]) }) as unknown as HabilitacionesRepositorio;

const encabezados = () => screen.getAllByRole("columnheader").map((h) => h.textContent);
const panel = () => screen.getByRole("dialog", { name: "Elegir columnas visibles" });
const casilla = (n: string) => within(panel()).getByLabelText(n);
const abrir = () => fireEvent.click(screen.getByRole("button", { name: /Columnas visibles/ }));
const conUsuario = (ui: React.ReactNode, id = "u1") => <ProveedorUsuarioTablas usuarioId={id}>{ui}</ProveedorUsuarioTablas>;
const catalogo = () => <ListadoCatalogo repo={crearCatalogoDeMuestra(semillaDeMuestra(), 0)} />;

describe("Catálogo: columnas visibles (HU #15192)", () => {
  it("Ocultar en Catálogo: desmarcar una columna la quita de la tabla", async () => {
    render(conUsuario(catalogo()));
    await screen.findByRole("table");
    expect(encabezados()).toEqual(["Servicio", "Categoría", "Proveedor", "Estado", "Acciones"]);
    abrir();
    fireEvent.click(casilla("Proveedor"));
    expect(encabezados()).toEqual(["Servicio", "Categoría", "Estado", "Acciones"]);
    expect(screen.getByRole("button", { name: "Columnas visibles (3 de 4)" })).toBeInTheDocument();
  });

  it("Última columna y Acciones fijas: queda una de datos con el aviso y «Acciones» sigue en la fila", async () => {
    render(conUsuario(catalogo()));
    await screen.findByRole("table");
    abrir();
    for (const c of ["Categoría", "Proveedor", "Estado"]) fireEvent.click(casilla(c));
    fireEvent.click(casilla("Servicio"));
    expect(encabezados()).toEqual(["Servicio", "Acciones"]);
    expect(within(panel()).getByRole("status")).toHaveTextContent("Deje al menos una columna.");
    expect(within(panel()).queryByLabelText("Acciones")).not.toBeInTheDocument();
    expect(screen.getAllByRole("button", { name: /^Acciones para / }).length).toBeGreaterThan(0);
  });
});

describe("Clientes habilitados: columnas visibles (HU #15192)", () => {
  it("Ocultar «Estado» la quita de la tabla y vuelve al marcarla", async () => {
    render(conUsuario(<ListadoHabilitaciones repo={repoHab()} />));
    await screen.findByRole("table");
    abrir();
    fireEvent.click(casilla("Estado"));
    expect(encabezados()).toEqual(["Cliente", "Servicio", "Cupo", "Precio y valor", "Vence", "Econtrato", "Acciones"]);
    fireEvent.click(casilla("Estado"));
    expect(encabezados()).toContain("Estado");
  });

  it("cada tabla conserva su propia elección (Catálogo no cambia Clientes habilitados)", async () => {
    const a = render(conUsuario(catalogo()));
    await screen.findByRole("table");
    abrir();
    fireEvent.click(casilla("Proveedor"));
    a.unmount();
    render(conUsuario(<ListadoHabilitaciones repo={repoHab()} />));
    await screen.findByRole("table");
    expect(encabezados()).toEqual(["Cliente", "Servicio", "Estado", "Cupo", "Precio y valor", "Vence", "Econtrato", "Acciones"]);
  });

  it("Última columna: sigue visible con el aviso y el botón «Acciones» se mantiene", async () => {
    render(conUsuario(<ListadoHabilitaciones repo={repoHab()} />));
    await screen.findByRole("table");
    abrir();
    for (const c of ["Cliente", "Servicio", "Estado", "Cupo", "Precio y valor"]) fireEvent.click(casilla(c));
    fireEvent.click(casilla("Econtrato"));
    fireEvent.click(casilla("Vence"));
    expect(encabezados()).toEqual(["Vence", "Acciones"]);
    expect(within(panel()).getByRole("status")).toHaveTextContent("Deje al menos una columna.");
    expect(screen.getByRole("button", { name: /^Acciones para / })).toBeInTheDocument();
  });
});
