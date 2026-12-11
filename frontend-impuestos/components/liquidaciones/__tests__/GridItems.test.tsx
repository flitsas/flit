import { describe, expect, it, vi } from "vitest";
import { render, screen, within } from "@testing-library/react";
import { GridItems } from "@/components/liquidaciones/GridItems";
import { item } from "./fixtures";

// Uso de ejemplo: <GridItems liquidacionId="L" items={[...]} empresa={null} puedeRelanzar onRelanzar={fn} /> en el detalle
// del lote. C4: la columna «Capa · Error» muestra el chip RUNT o Impuestos y el texto amigable, nunca el mensaje crudo.

vi.mock("next/navigation", () => ({ useRouter: () => ({ push: vi.fn(), replace: vi.fn() }) }));

describe("GridItems — C4 capa y error en la tabla del lote", () => {
  it("ítem con captcha_blocked: «Impuestos» y el texto de captcha_blocked", () => {
    const it_ = item({ estado: "ERROR", capa: "IMPUESTO", errorCodigo: "captcha_blocked", errorClase: "REINTENTABLE", errorMensaje: "detalle crudo 403" });
    render(<GridItems liquidacionId="L" items={[it_ as never]} empresa={null} puedeRelanzar={false} onRelanzar={vi.fn()} />);
    const tabla = screen.getByRole("table", { name: "Placas del lote" });
    expect(within(tabla).getByRole("columnheader", { name: "Capa · Error" })).toBeInTheDocument();
    const fila = within(tabla).getAllByRole("row")[1];
    expect(within(fila).getByText("Impuestos")).toBeInTheDocument();
    expect(within(fila).getByText("El portal del departamento bloqueó el ingreso. Relánzala en unos minutos.")).toBeInTheDocument();
    expect(within(fila).queryByText(/detalle crudo/)).toBeNull();
  });

  it("ítem omitido por la regla del mismo día: el literal del motivo (errorMensaje del ítem)", () => {
    const it_ = item({ estado: "OMITIDA", resultadoStatus: null, totalAPagar: null, errorMensaje: "Omitida: esta placa ya quedó en paz y salvo hoy" });
    render(<GridItems liquidacionId="L" items={[it_ as never]} empresa={null} puedeRelanzar={false} onRelanzar={vi.fn()} />);
    const fila = screen.getAllByRole("row")[1];
    expect(within(fila).getByText("Omitida: esta placa ya quedó en paz y salvo hoy")).toBeInTheDocument();
  });

  it("ítem exitoso: la celda dice «Sin error»", () => {
    render(<GridItems liquidacionId="L" items={[item() as never]} empresa={null} puedeRelanzar={false} onRelanzar={vi.fn()} />);
    const fila = screen.getAllByRole("row")[1];
    expect(within(fila).getByText("Sin error")).toBeInTheDocument();
  });
});
