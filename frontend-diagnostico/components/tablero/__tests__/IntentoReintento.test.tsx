import { describe, expect, it } from "vitest";
import { render, screen, within } from "@testing-library/react";
import { GrillaSemaforos } from "@/components/tablero/GrillaSemaforos";
import { celda, grilla, vehiculo } from "@/lib/tablero/__tests__/datos";
import { fusionarCeldas } from "@/lib/tablero/fusionarCeldas";
import type { CeldaGrilla, Grilla } from "@/lib/tablero/api";

// El número de intento no se pinta en la grilla aunque la API mande `intento` e `intentos_max` (spec tabla de diagnósticos).
// La fusión incremental sigue limpiando esos campos al cerrar la celda.

const pintar = (g: Grilla) => render(<GrillaSemaforos grilla={g} puedeReprocesar={false} />);

const celdaDe = (container: HTMLElement, id: string) => {
  const td = container.querySelector<HTMLElement>(`[data-celda="${id}"]`);
  if (!td) throw new Error(`No se pintó la celda ${id}`);
  return td;
};

const unaCelda = (c: CeldaGrilla, version = 12) => grilla({ version, vehiculos: [vehiculo(1, [c])] });

describe("la grilla oculta el número de intento", () => {
  it("PENDIENTE con intento 2 de 3 no muestra «Intento 2/3» ni data-intento", () => {
    const { container } = pintar(unaCelda(celda(1, "RUNT", "PENDIENTE", { intento: 2, intentos_max: 3 })));
    const td = celdaDe(container, "celda-1-runt");
    expect(within(td).queryByText(/^Intento /)).not.toBeInTheDocument();
    expect(td.querySelector("[data-intento]")).toBeNull();
    expect(within(td).getByRole("link")).not.toHaveAccessibleName(/reintento/);
  });

  it("EN_CURSO con intento 1 de 2 tampoco lo anuncia", () => {
    const { container } = pintar(unaCelda(celda(1, "RUNT", "EN_CURSO", { intento: 1, intentos_max: 2 })));
    const td = celdaDe(container, "celda-1-runt");
    expect(within(td).queryByText(/^Intento /)).not.toBeInTheDocument();
    expect(within(td).getByRole("link")).not.toHaveAccessibleName(/reintento/);
  });
});

describe("la celda en error definitivo no muestra intento", () => {
  it("ERROR sin campos de reintento: no hay rótulo ni mención en el nombre accesible", () => {
    const { container } = pintar(unaCelda(celda(1, "RUNT", "ERROR", { tipo_error: "TIMEOUT" })));
    const td = celdaDe(container, "celda-1-runt");
    expect(within(td).queryByText(/^Intento /)).not.toBeInTheDocument();
    expect(within(td).getByRole("link")).not.toHaveAccessibleName(/reintento/);
  });

  it("ERROR que (por un backend anterior) trae intento: tampoco lo muestra", () => {
    const { container } = pintar(unaCelda(celda(1, "RUNT", "ERROR", { tipo_error: "TIMEOUT", intento: 3, intentos_max: 3 })));
    const td = celdaDe(container, "celda-1-runt");
    expect(within(td).queryByText(/^Intento /)).not.toBeInTheDocument();
    expect(td.querySelector("[data-intento]")).toBeNull();
    expect(within(td).getByRole("link")).not.toHaveAccessibleName(/reintento/);
  });

  it("COMPLETADO, NA y PENDIENTE nunca reintentada: sin rótulo", () => {
    pintar(
      grilla({
        vehiculos: [
          vehiculo(1, [
            celda(1, "RUNT", "COMPLETADO"),
            celda(1, "IMPUESTO_DEPARTAMENTAL", "NA", { motivo_na: "SERVICIO_PUBLICO" }),
            celda(1, "SIMIT_PROPIETARIO", "PENDIENTE"),
          ]),
        ],
      }),
    );
    expect(screen.queryByText(/^Intento /)).not.toBeInTheDocument();
  });
});

describe("de reintento a ERROR por la fusión incremental, sin rótulo residual", () => {
  it("fusionarCeldas: la celda nueva sin intento limpia el intento anterior", () => {
    const antes = unaCelda(celda(1, "RUNT", "EN_CURSO", { intento: 2, intentos_max: 3, version: 1 }), 12);
    const delta = unaCelda(celda(1, "RUNT", "ERROR", { tipo_error: "TIMEOUT", version: 2 }), 13);
    const fusionada = fusionarCeldas(antes, delta).vehiculos[0].celdas[0];
    expect(fusionada.estado).toBe("ERROR");
    expect(fusionada.intento).toBeUndefined();
    expect(fusionada.intentos_max).toBeUndefined();
  });

  it("la grilla re-pintada tras el delta sigue sin «Intento 2/3»", () => {
    const antes = unaCelda(celda(1, "RUNT", "EN_CURSO", { intento: 2, intentos_max: 3, version: 1 }), 12);
    const { container, rerender } = pintar(antes);
    expect(within(celdaDe(container, "celda-1-runt")).queryByText(/^Intento /)).not.toBeInTheDocument();
    const delta = unaCelda(celda(1, "RUNT", "COMPLETADO", { version: 2 }), 13);
    rerender(<GrillaSemaforos grilla={fusionarCeldas(antes, delta)} puedeReprocesar={false} />);
    expect(within(celdaDe(container, "celda-1-runt")).queryByText(/^Intento /)).not.toBeInTheDocument();
  });
});
