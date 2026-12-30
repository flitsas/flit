import { fireEvent, render, screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { PUBLIC_PRODUCTS } from "@/lib/products";
import { Landing } from "../Landing";

// El landing público: qué productos ofrece y con qué estado, en cada sitio donde los nombra (portada, tarjetas, sección
// propia, menús y pie). IRUC es un producto interno y no puede salir en ninguno.

const DISPONIBLES = ["Trámites", "Comparendos", "Diagnóstico", "Impuestos"];

function abrirMenus() {
  fireEvent.click(screen.getByRole("button", { name: "Productos" }));
  fireEvent.click(screen.getByRole("button", { name: "Abrir menú" }));
}

describe("Landing", () => {
  it("no nombra IRUC en ninguna parte, tampoco con los menús abiertos", () => {
    const { container } = render(<Landing loginUrl="/auth/login" />);
    abrirMenus();

    expect(container.innerHTML).not.toMatch(/iruc/i);
  });

  it.each(DISPONIBLES)("%s sale disponible en la portada, las tarjetas, su sección y los menús", (nombre) => {
    const { container } = render(<Landing loginUrl="/auth/login" />);
    abrirMenus();

    const portada = [...container.querySelectorAll<HTMLElement>("#inicio li")].find((li) => li.querySelector("p")?.textContent?.startsWith(nombre));
    const seccion = screen.getByRole("heading", { level: 2, name: nombre }).closest("section")!;
    const enlaces = [...container.querySelectorAll<HTMLElement>(`a[href="#${seccion.id}"]`)].filter((a) => !a.closest("footer"));
    // Tarjeta de «Productos», menú de escritorio y menú de celular.
    expect(enlaces).toHaveLength(3);
    for (const sitio of [portada!, seccion, ...enlaces]) {
      expect(within(sitio).getByText("Disponible")).toBeInTheDocument();
      expect(within(sitio).queryByText("Próximamente")).toBeNull();
    }
  });

  it("un producto disponible invita a entrar; uno que no ha llegado, a preguntar cuándo", () => {
    render(<Landing loginUrl="/auth/login" />);

    for (const nombre of DISPONIBLES) expect(screen.getByRole("link", { name: `Entrar a ${nombre}` })).toHaveAttribute("href", "/auth/login");
    const porLlegar = PUBLIC_PRODUCTS.filter((p) => p.status === "soon");
    expect(screen.queryAllByRole("link", { name: "Quiero saber cuándo llega" })).toHaveLength(porLlegar.length);
    for (const p of porLlegar) {
      const seccion = screen.getByRole("heading", { level: 2, name: p.name }).closest("section")!;
      expect(within(seccion).getByText("Próximamente")).toBeInTheDocument();
    }
  });

  it("las tarjetas de la portada no usan la tinta del panel como color de texto (en oscuro es el mismo color de la tarjeta)", () => {
    const { container } = render(<Landing loginUrl="/auth/login" />);

    const tarjetas = [...container.querySelectorAll('#inicio li[class*="--di-ingreso-tarjeta"]')];
    expect(tarjetas.length).toBeGreaterThan(0);
    for (const t of tarjetas) expect(t.className).not.toContain("text-[color:var(--di-ingreso-fondo)]");
  });
});
