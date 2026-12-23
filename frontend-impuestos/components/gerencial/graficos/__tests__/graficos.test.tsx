import { describe, expect, it } from "vitest";
import { fireEvent, render, screen, within } from "@testing-library/react";
import { COLORES, GraficoBarras, GraficoBarrasLinea, GraficoDonut, GraficoLinea } from "@/components/gerencial/graficos";

// Uso de ejemplo: <GraficoBarras titulo="Puente financiero" etiquetas={["Presupuesto", "Pagado"]} series={[{ nombre: "Monto",
// color: COLORES.azul, valores: [100e6, 60e6] }]} />. Montos en pesos; el gráfico los muestra en millones («Millones COP»),
// el SVG es decorativo y «Ver datos» abre la tabla alternativa. Un null es «Sin dato», nunca $0.

const M = 1_000_000;

function abrirDatos(titulo: string) {
  const figura = screen.getByRole("figure", { name: titulo });
  fireEvent.click(within(figura).getByText("Ver datos"));
  return within(figura).getByRole("table");
}

const celdas = (tabla: HTMLElement) => within(tabla).getAllByRole("row").map((r) => [...r.querySelectorAll("th, td")].map((c) => c.textContent));

describe("GraficoBarras", () => {
  it("una serie con color por barra: figura con título, unidad «Millones COP», SVG decorativo y tabla en millones", () => {
    const { container } = render(
      <GraficoBarras
        titulo="Del presupuesto al pago real"
        etiquetas={["Presupuesto", "Pagado", "Pendiente"]}
        series={[{ nombre: "Monto", valores: [100 * M, 62.46 * M, null] }]}
        coloresPorBarra={[COLORES.gris, COLORES.azul, COLORES.naranja]}
        lectura={<>Lectura clave de prueba</>}
      />,
    );
    const figura = screen.getByRole("figure", { name: "Del presupuesto al pago real" });
    expect(within(figura).getByText("Millones COP")).toBeInTheDocument();
    expect(container.querySelector("svg")).toHaveAttribute("aria-hidden", "true");
    expect(container.querySelectorAll("svg rect[data-parte='barra']")).toHaveLength(2);
    expect(within(figura).getByText("Lectura clave de prueba")).toBeInTheDocument();
    expect(celdas(abrirDatos("Del presupuesto al pago real"))).toEqual([
      ["Categoría", "Monto"],
      ["Presupuesto", "$100,0 M"],
      ["Pagado", "$62,5 M"],
      ["Pendiente", "Sin dato"],
    ]);
  });

  it("apiladas: la leyenda nombra cada serie y la tabla trae una columna por serie", () => {
    const { container } = render(
      <GraficoBarras
        titulo="Descuento por departamento"
        modo="apilado"
        etiquetas={["Antioquia", "Meta"]}
        series={[
          { nombre: "Descuento capturado", color: COLORES.verde, valores: [3 * M, 1 * M] },
          { nombre: "Descuento disponible", color: COLORES.azul, valores: [2 * M, 0] },
        ]}
      />,
    );
    const leyenda = screen.getByRole("list", { name: "Leyenda" });
    expect(within(leyenda).getAllByRole("listitem").map((li) => li.textContent)).toEqual(["Descuento capturado", "Descuento disponible"]);
    expect(container.querySelector("svg")?.getAttribute("data-modo")).toBe("apilado");
    expect(celdas(abrirDatos("Descuento por departamento"))[1]).toEqual(["Antioquia", "$3,0 M", "$2,0 M"]);
  });

  it("sin datos: «Sin datos para graficar» y sin SVG", () => {
    const { container } = render(<GraficoBarras titulo="Vacío" etiquetas={[]} series={[{ nombre: "Monto", valores: [] }]} />);
    expect(screen.getByText("Sin datos para graficar")).toBeInTheDocument();
    expect(container.querySelector("svg")).toBeNull();
  });
});

describe("GraficoLinea", () => {
  it("dos series acumuladas: una polilínea por serie, leyenda y tabla por mes", () => {
    const { container } = render(
      <GraficoLinea
        titulo="Liquidado pleno vs pagado acumulado"
        etiquetas={["Ene", "Feb"]}
        series={[
          { nombre: "Liquidado pleno acumulado", color: COLORES.tinta, valores: [10 * M, 20 * M] },
          { nombre: "Pagado acumulado", color: COLORES.azul, valores: [4 * M, 12 * M] },
        ]}
      />,
    );
    expect(container.querySelectorAll("svg polyline")).toHaveLength(2);
    expect(celdas(abrirDatos("Liquidado pleno vs pagado acumulado"))).toEqual([
      ["Mes", "Liquidado pleno acumulado", "Pagado acumulado"],
      ["Ene", "$10,0 M", "$4,0 M"],
      ["Feb", "$20,0 M", "$12,0 M"],
    ]);
  });
});

describe("GraficoDonut", () => {
  it("segmentos con vehículos y porcentaje de 1 decimal; el total en el centro; los de 0 no pintan arco", () => {
    const { container } = render(
      <GraficoDonut
        titulo="Estado de la flota"
        segmentos={[
          { nombre: "Pagada con descuento", color: COLORES.verde, valor: 2 },
          { nombre: "Pendiente", color: COLORES.amarillo, valor: 1 },
          { nombre: "Sin liquidar", color: COLORES.gris, valor: 0 },
        ]}
      />,
    );
    const figura = screen.getByRole("figure", { name: "Estado de la flota" });
    expect(within(figura).getByText("Vehículos")).toBeInTheDocument();
    expect(container.querySelectorAll("svg circle[data-parte='segmento']")).toHaveLength(2);
    expect(within(screen.getByRole("list", { name: "Leyenda" })).getByText("Pagada con descuento · 2 (66,7 %)")).toBeInTheDocument();
    expect(celdas(abrirDatos("Estado de la flota"))[1]).toEqual(["Pagada con descuento", "2", "66,7 %"]);
  });
});

describe("GraficoBarrasLinea", () => {
  it("doble eje: barras en millones y la línea con su propia unidad; ambas en la tabla", () => {
    const { container } = render(
      <GraficoBarrasLinea
        titulo="Combustión vs híbridos vs eléctricos"
        etiquetas={["Combustión", "Eléctrico"]}
        barras={{ nombre: "Total liquidado", valores: [30 * M, 2 * M], colores: [COLORES.tinta, COLORES.verde] }}
        linea={{ nombre: "Promedio por vehículo", valores: [3.1 * M, 1.46 * M], color: COLORES.turquesa, unidad: "millones" }}
      />,
    );
    expect(container.querySelectorAll("svg rect[data-parte='barra']")).toHaveLength(2);
    expect(container.querySelectorAll("svg polyline")).toHaveLength(1);
    expect(container.querySelector("[data-eje='derecho']")).not.toBeNull();
    expect(celdas(abrirDatos("Combustión vs híbridos vs eléctricos"))).toEqual([
      ["Categoría", "Total liquidado", "Promedio por vehículo"],
      ["Combustión", "$30,0 M", "$3,1 M"],
      ["Eléctrico", "$2,0 M", "$1,5 M"],
    ]);
  });

  it("línea en vehículos: la tabla muestra enteros", () => {
    render(
      <GraficoBarrasLinea
        titulo="Por servicio"
        etiquetas={["Particular"]}
        barras={{ nombre: "Total liquidado", valores: [8 * M] }}
        linea={{ nombre: "Vehículos", valores: [1200], color: COLORES.verde, unidad: "vehiculos" }}
      />,
    );
    expect(celdas(abrirDatos("Por servicio"))[1]).toEqual(["Particular", "$8,0 M", "1.200"]);
  });
});
