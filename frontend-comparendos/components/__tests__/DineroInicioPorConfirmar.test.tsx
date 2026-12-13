import { afterEach, describe, expect, it } from "vitest";
import { cleanup, render, screen, within } from "@testing-library/react";
import { DineroInicio } from "@/components/inicio/DineroInicio";
import type { RespuestaDineroInicio } from "@/lib/reportes";

// Frente 2 (HU #15035): el Inicio dice «Ahorro confirmado» y suma lo por confirmar aparte, solo si hay.
const datos = (ahorroPorConfirmar?: number): RespuestaDineroInicio =>
  ({
    alcance: { empresa: null, nit: null, desde: "2026-11-01", hasta: "2026-11-30" },
    dinero: {
      hoy: "2026-12-13",
      exigible: { cantidad: 1, valor: 100 },
      noExigible: { cantidad: 0, valor: 0 },
      descuento: { d50: { cantidad: 0, valor: 0, ahorroEstimado: 0 }, d25: { cantidad: 0, valor: 0, ahorroEstimado: 0 } },
      pagado: { cantidad: 0, total: 0, cc: 0, pc: 0, bc: 0 },
      frentes: {},
      ahorroLogrado: 604_054,
      ahorroPorConfirmar,
      dpPorConfirmar: ahorroPorConfirmar ? 1 : 0,
    },
  }) as unknown as RespuestaDineroInicio;

afterEach(cleanup);

describe("DineroInicio · ahorro confirmado y por confirmar", () => {
  it("con por confirmar: la cifra es lo confirmado y el pie suma lo pendiente", () => {
    render(<DineroInicio datos={datos(633_111)} />);
    const kpis = screen.getByTestId("kpis-dinero");
    expect(within(kpis).getByText("Ahorro confirmado")).toBeInTheDocument();
    expect(within(kpis).getByText(/^\+ \$.*633.* por confirmar · Derechos de petición favorables/)).toBeInTheDocument();
  });

  it("sin por confirmar no aparece la línea", () => {
    render(<DineroInicio datos={datos(0)} />);
    expect(screen.queryByText(/por confirmar/)).toBeNull();
    expect(screen.getByText("Ahorro confirmado")).toBeInTheDocument();
  });
});
