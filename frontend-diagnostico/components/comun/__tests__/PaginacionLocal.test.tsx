import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, within } from "@testing-library/react";
import { PaginadorLocal, usePaginacionLocal } from "@/components/comun/PaginacionLocal";

// Uso de ejemplo (HU #14807): una tabla que ya tiene todas sus filas en el cliente las pagina sin pedir nada al servidor.
//   const pg = usePaginacionLocal(filas, "diagnostico.<tabla>");
//   <tbody>{pg.visibles.map(...)}</tbody>
//   <PaginadorLocal paginacion={pg} nombre="Resoluciones" />
// El paginador es el del kit (PageNav + «Filas por página» 10/20/30/50) con el resumen «Pág. X de Y».

const h = vi.hoisted(() => ({ push: vi.fn(), replace: vi.fn() }));
vi.mock("next/navigation", () => ({ useRouter: () => ({ push: h.push, replace: h.replace, refresh: vi.fn() }), usePathname: () => "/" }));

const filas = (n: number) => Array.from({ length: n }, (_, i) => `Fila ${i + 1}`);

function Tabla({ datos, clave = "prueba.tabla" }: { datos: string[]; clave?: string }) {
  const pg = usePaginacionLocal(datos, clave);
  return (
    <>
      <ul aria-label="Filas">
        {pg.visibles.map((f) => (
          <li key={f}>{f}</li>
        ))}
      </ul>
      <PaginadorLocal paginacion={pg} nombre="Filas de prueba" />
    </>
  );
}

const visibles = () => within(screen.getByRole("list", { name: "Filas" })).queryAllByRole("listitem").map((li) => li.textContent);
const nav = () => screen.getByRole("navigation", { name: "Paginación de Filas de prueba" });

describe("usePaginacionLocal + PaginadorLocal — AC1: 10 filas por defecto, anterior/siguiente y «Pág. X de Y»", () => {
  it("con 25 filas muestra 10, «Pág. 1 de 3», anterior y siguiente, y el selector 10/20/30/50", () => {
    render(<Tabla datos={filas(25)} />);
    expect(visibles()).toEqual(filas(10));
    expect(within(nav()).getByText("Pág. 1 de 3")).toBeInTheDocument();
    expect(within(nav()).getByRole("button", { name: "Página anterior" })).toBeDisabled();
    expect(within(nav()).getByRole("button", { name: "Página siguiente" })).toBeEnabled();
    const select = screen.getByRole("combobox", { name: /Filas por página/ });
    expect(select).toHaveValue("10");
    expect(within(select).getAllByRole("option").map((o) => o.textContent)).toEqual(["10", "20", "30", "50"]);
  });

  it("con 10 filas o menos no pinta paginador: no hay nada que paginar", () => {
    render(<Tabla datos={filas(10)} />);
    expect(visibles()).toHaveLength(10);
    expect(screen.queryByRole("navigation")).toBeNull();
    expect(screen.queryByRole("combobox")).toBeNull();
  });

  it("sin filas no pinta paginador (el vacío de la tabla no cambia)", () => {
    render(<Tabla datos={[]} />);
    expect(visibles()).toEqual([]);
    expect(screen.queryByRole("navigation")).toBeNull();
  });
});

describe("usePaginacionLocal — AC3: cambiar de página cambia las filas sin navegar", () => {
  it("siguiente muestra las filas 11–20 y la última las 21–25, sin router.push ni router.replace", () => {
    render(<Tabla datos={filas(25)} />);
    fireEvent.click(within(nav()).getByRole("button", { name: "Página siguiente" }));
    expect(visibles()).toEqual(filas(20).slice(10));
    expect(within(nav()).getByText("Pág. 2 de 3")).toBeInTheDocument();
    fireEvent.click(within(nav()).getByRole("button", { name: "Última página" }));
    expect(visibles()).toEqual(filas(25).slice(20));
    expect(within(nav()).getByRole("button", { name: "Página siguiente" })).toBeDisabled();
    fireEvent.click(within(nav()).getByRole("button", { name: "Página anterior" }));
    expect(visibles()).toEqual(filas(20).slice(10));
    expect(h.push).not.toHaveBeenCalled();
    expect(h.replace).not.toHaveBeenCalled();
  });
});

describe("usePaginacionLocal — tamaño de página 10/20/30/50", () => {
  it.each([20, 30, 50])("elegir %i muestra ese número de filas y vuelve a la página 1", (tamano) => {
    render(<Tabla datos={filas(120)} />);
    fireEvent.click(within(nav()).getByRole("button", { name: "Página siguiente" }));
    fireEvent.change(screen.getByRole("combobox", { name: /Filas por página/ }), { target: { value: String(tamano) } });
    expect(visibles()).toEqual(filas(tamano));
    expect(within(nav()).getByText(`Pág. 1 de ${Math.ceil(120 / tamano)}`)).toBeInTheDocument();
  });

  it("con 15 filas y 50 por página el paginador sigue para poder volver a 10", () => {
    render(<Tabla datos={filas(15)} />);
    fireEvent.change(screen.getByRole("combobox", { name: /Filas por página/ }), { target: { value: "50" } });
    expect(visibles()).toHaveLength(15);
    expect(within(nav()).getByText("Pág. 1 de 1")).toBeInTheDocument();
    fireEvent.change(screen.getByRole("combobox", { name: /Filas por página/ }), { target: { value: "10" } });
    expect(visibles()).toHaveLength(10);
  });
});

describe("usePaginacionLocal — página acotada cuando las filas cambian", () => {
  it("si un filtro deja menos filas, la página actual se acota a la última que existe", () => {
    const { rerender } = render(<Tabla datos={filas(35)} />);
    fireEvent.click(within(nav()).getByRole("button", { name: "Última página" }));
    expect(within(nav()).getByText("Pág. 4 de 4")).toBeInTheDocument();
    rerender(<Tabla datos={filas(15)} />);
    expect(visibles()).toEqual(filas(15).slice(10));
    expect(within(nav()).getByText("Pág. 2 de 2")).toBeInTheDocument();
    // Desde la página acotada, «anterior» lleva a la 1.
    fireEvent.click(within(nav()).getByRole("button", { name: "Página anterior" }));
    expect(visibles()).toEqual(filas(10));
  });
});

describe("PaginadorLocal — accesibilidad", () => {
  it("navegación con nombre propio, selector con etiqueta visible y resumen anunciado", () => {
    render(<Tabla datos={filas(25)} />);
    expect(nav()).toBeInTheDocument();
    const select = screen.getByRole("combobox", { name: "Filas por página de Filas de prueba" });
    expect(select.closest("label")).toHaveTextContent("Filas por página");
    expect(within(nav()).getByRole("status")).toHaveTextContent("Pág. 1 de 3");
  });
});

// Corrección de la épica #14776 (auditoría UI #14807): un filtro nuevo vuelve a la página 1; un cambio de filas sin cambio de
// filtro (un sondeo) solo acota.
function TablaFiltrada({ datos, filtro }: { datos: string[]; filtro: string }) {
  const pg = usePaginacionLocal(datos, "prueba.filtrada", filtro);
  return (
    <>
      <ul aria-label="Filas">
        {pg.visibles.map((f) => (
          <li key={f}>{f}</li>
        ))}
      </ul>
      <PaginadorLocal paginacion={pg} nombre="Filas de prueba" />
    </>
  );
}

describe("usePaginacionLocal — reinicio: cambiar el filtro vuelve a la página 1", () => {
  it("en la página 3, un filtro nuevo abre en «Pág. 1»; las mismas filas con el mismo filtro no mueven la página", () => {
    const { rerender } = render(<TablaFiltrada datos={filas(35)} filtro="" />);
    fireEvent.click(within(nav()).getByRole("button", { name: "Página siguiente" }));
    fireEvent.click(within(nav()).getByRole("button", { name: "Página siguiente" }));
    expect(within(nav()).getByText("Pág. 3 de 4")).toBeInTheDocument();
    rerender(<TablaFiltrada datos={[...filas(35)]} filtro="" />);
    expect(within(nav()).getByText("Pág. 3 de 4")).toBeInTheDocument();
    rerender(<TablaFiltrada datos={filas(30)} filtro="Fila" />);
    expect(within(nav()).getByText("Pág. 1 de 3")).toBeInTheDocument();
    expect(visibles()).toEqual(filas(10));
  });
});
