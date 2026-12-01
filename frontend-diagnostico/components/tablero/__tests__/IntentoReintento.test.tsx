import { describe, expect, it } from "vitest";
import { render, screen, within } from "@testing-library/react";
import { GrillaSemaforos } from "@/components/tablero/GrillaSemaforos";
import { celda, grilla, vehiculo } from "@/lib/tablero/__tests__/datos";
import { fusionarCeldas } from "@/lib/tablero/fusionarCeldas";
import type { CeldaGrilla, Grilla } from "@/lib/tablero/api";

// Uso de ejemplo: una celda de GET /diagnosticos/{id}/grilla con { estado: "PENDIENTE", intento: 2, intentos_max: 3 } se pinta
// con el rótulo visible «Intento 2/3» bajo el semáforo y el nombre accesible «…, en reintento: intento 2 de 3» (HU #14809).
// En ERROR, COMPLETADO o NA no hay rótulo; y una celda que pasa de reintento a ERROR por la fusión incremental lo pierde.

const pintar = (g: Grilla) => render(<GrillaSemaforos grilla={g} puedeReprocesar={false} />);

const celdaDe = (container: HTMLElement, id: string) => {
  const td = container.querySelector<HTMLElement>(`[data-celda="${id}"]`);
  if (!td) throw new Error(`No se pintó la celda ${id}`);
  return td;
};

const unaCelda = (c: CeldaGrilla, version = 12) => grilla({ version, vehiculos: [vehiculo(1, [c])] });

describe("HU #14809 AC1 — la celda en reintento muestra «Intento n/N»", () => {
  it("PENDIENTE con intento 2 de 3: rótulo visible «Intento 2/3» en la celda", () => {
    const { container } = pintar(unaCelda(celda(1, "RUNT", "PENDIENTE", { intento: 2, intentos_max: 3 })));
    const td = celdaDe(container, "celda-1-runt");
    expect(within(td).getByText("Intento 2/3")).toBeInTheDocument();
  });

  it("EN_CURSO con intento 1: usa el máximo configurado, no un 3 fijo («Intento 1/2»)", () => {
    const { container } = pintar(unaCelda(celda(1, "RUNT", "EN_CURSO", { intento: 1, intentos_max: 2 })));
    const td = celdaDe(container, "celda-1-runt");
    expect(within(td).getByText("Intento 1/2")).toBeInTheDocument();
    expect(within(td).queryByText(/\/3/)).not.toBeInTheDocument();
  });

  it("el nombre accesible del semáforo incluye «en reintento: intento 2 de 3»", () => {
    const { container } = pintar(unaCelda(celda(1, "RUNT", "PENDIENTE", { intento: 2, intentos_max: 3 })));
    const td = celdaDe(container, "celda-1-runt");
    const enlace = within(td).getByRole("link");
    expect(enlace).toHaveAccessibleName(/Sin ejecutar, en reintento: intento 2 de 3/);
  });

  it("el rótulo visible no se anuncia dos veces (va en el nombre del enlace, el texto está oculto a lectores)", () => {
    const { container } = pintar(unaCelda(celda(1, "RUNT", "PENDIENTE", { intento: 2, intentos_max: 3 })));
    const rotulo = within(celdaDe(container, "celda-1-runt")).getByText("Intento 2/3");
    expect(rotulo.closest("[aria-hidden='true']")).not.toBeNull();
  });
});

describe("HU #14809 AC2 — la celda en error definitivo no muestra intento", () => {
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

describe("HU #14809 — de reintento a ERROR por la fusión incremental, sin rótulo residual", () => {
  it("fusionarCeldas: la celda nueva sin intento limpia el intento anterior", () => {
    const antes = unaCelda(celda(1, "RUNT", "EN_CURSO", { intento: 2, intentos_max: 3, version: 1 }), 12);
    const delta = unaCelda(celda(1, "RUNT", "ERROR", { tipo_error: "TIMEOUT", version: 2 }), 13);
    const fusionada = fusionarCeldas(antes, delta).vehiculos[0].celdas[0];
    expect(fusionada.estado).toBe("ERROR");
    expect(fusionada.intento).toBeUndefined();
    expect(fusionada.intentos_max).toBeUndefined();
  });

  it("la grilla re-pintada tras el delta ya no muestra «Intento 2/3»", () => {
    const antes = unaCelda(celda(1, "RUNT", "EN_CURSO", { intento: 2, intentos_max: 3, version: 1 }), 12);
    const { container, rerender } = pintar(antes);
    expect(within(celdaDe(container, "celda-1-runt")).getByText("Intento 2/3")).toBeInTheDocument();
    const delta = unaCelda(celda(1, "RUNT", "COMPLETADO", { version: 2 }), 13);
    rerender(<GrillaSemaforos grilla={fusionarCeldas(antes, delta)} puedeReprocesar={false} />);
    expect(within(celdaDe(container, "celda-1-runt")).queryByText(/^Intento /)).not.toBeInTheDocument();
  });
});
