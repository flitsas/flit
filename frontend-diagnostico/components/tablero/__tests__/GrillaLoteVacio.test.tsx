import { describe, expect, it, vi } from "vitest";
import { act, fireEvent, render, screen, within } from "@testing-library/react";
import { GrillaLote, type GrillaLoteProps } from "@/components/tablero/GrillaLote";
import { REGION_VIVA_RETARDO_MS } from "@flit/ui/useRegionViva";
import { celda, grilla, vehiculo } from "@/lib/tablero/__tests__/datos";

// Uso de ejemplo: <GrillaLote grilla={grilla} filtro={filtro} onQuitarFiltro={() => setFiltro(null)} … /> en el tablero.
// HU #14562 · m-12 (auditoría de UI): si la tarjeta-filtro o la búsqueda dejan la grilla sin filas, se anuncia el vacío
// «Ningún vehículo coincide» con «Limpiar filtros» (HU #14584 §6.6 unifica el texto), en vez de una tabla sin filas.

const pintar = (props: Partial<GrillaLoteProps> = {}) =>
  render(
    <GrillaLote
      grilla={grilla({ estado: "COMPLETADO" })}
      filtro={null}
      puedeReprocesar={false}
      onReprocesada={vi.fn()}
      onErrorReproceso={vi.fn()}
      tituloAccionVehiculo="Reporte"
      {...props}
    />,
  );

const esperarRegion = () =>
  act(async () => {
    await new Promise((r) => setTimeout(r, REGION_VIVA_RETARDO_MS + 10));
  });

describe("GrillaLote — HU #14562 m-12: vacío por filtro", () => {
  it("una búsqueda sin resultados muestra «Ningún vehículo coincide» y «Limpiar filtros» limpia la búsqueda", async () => {
    pintar();
    fireEvent.change(screen.getByLabelText("Buscar por placa o VIN"), { target: { value: "ZZZ999" } });
    await esperarRegion();
    expect(screen.getByRole("status")).toHaveTextContent("Ningún vehículo coincide");
    expect(screen.queryByRole("table", { name: /semáforo de consultas/i })).toBeNull();
    fireEvent.click(screen.getAllByRole("button", { name: "Limpiar filtros" }).at(-1)!);
    expect(screen.getByLabelText("Buscar por placa o VIN")).toHaveValue("");
    // CR-3 (spec-ui §6.6): el «Limpiar filtros» del vacío lleva el foco al buscador, como el de la barra.
    expect(screen.getByLabelText("Buscar por placa o VIN")).toHaveFocus();
    expect(screen.getByRole("table", { name: /semáforo de consultas/i })).toBeInTheDocument();
  });

  it("una tarjeta-filtro sin vehículos muestra el vacío y «Limpiar filtros» avisa a quien la controla", async () => {
    const onQuitarFiltro = vi.fn();
    pintar({ filtro: "con_deuda", grilla: grilla({ estado: "COMPLETADO", vehiculos: [] }), onQuitarFiltro });
    await esperarRegion();
    expect(screen.getByRole("status")).toHaveTextContent("Ningún vehículo coincide");
    fireEvent.click(screen.getAllByRole("button", { name: "Limpiar filtros" }).at(-1)!);
    expect(onQuitarFiltro).toHaveBeenCalledTimes(1);
  });

  it("sin filtro ni búsqueda la grilla se pinta normal, sin el vacío", () => {
    pintar();
    expect(screen.getByRole("table", { name: /semáforo de consultas/i })).toBeInTheDocument();
    expect(screen.queryByText("Ningún vehículo coincide")).toBeNull();
  });
});

describe("GrillaLote — HU #14584 A6.9: texto de ayuda al pie", () => {
  it("dice cómo abrir el detalle, cómo ver la fecha del dato y dónde quedan dictamen y auditoría", () => {
    pintar();
    expect(
      screen.getByText(
        "Clic en un estado: abre el detalle de esa consulta en otra pestaña · Pasa el puntero o enfoca un estado para ver la fecha del dato · Dictamen y auditoría: en «Acciones».",
      ),
    ).toBeInTheDocument();
  });
});

// Corrección de la épica #14776 (auditoría UI #14807): cambiar un filtro vuelve a la página 1 en vez de quedarse en la 4.
describe("GrillaLote — HU #14807: un filtro nuevo vuelve a la página 1", () => {
  it("en la última página, escribir en la búsqueda abre la grilla en «Pág. 1»", () => {
    const muchos = Array.from({ length: 35 }, (_, i) => vehiculo(i + 1, [celda(i + 1, "RUNT", "COMPLETADO")]));
    pintar({ grilla: grilla({ estado: "COMPLETADO", vehiculos: muchos }) });
    const nav = () => screen.getByRole("navigation", { name: "Paginación de Semáforo de consultas del lote" });
    fireEvent.click(within(nav()).getByRole("button", { name: "Última página" }));
    expect(within(nav()).getByText("Pág. 4 de 4")).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText("Buscar por placa o VIN"), { target: { value: "TST0" } });
    expect(within(nav()).getByText("Pág. 1 de 4")).toBeInTheDocument();
  });
});
