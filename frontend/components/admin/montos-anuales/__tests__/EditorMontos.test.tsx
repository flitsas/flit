// HU #15300 §4.2 — tope de cambios por guardado. Con dos campos: teclear 501 en jsdom tarda minutos.
// Uso de ejemplo: <EditorMontos maximoCambios={500} … />
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { expect, it, vi } from "vitest";
import { MAX_CAMBIOS_TARIFAS_SOAT } from "@/lib/api/admin-plataforma-tarifas-soat";
import { ToastProvider } from "@/components/admin/Toast";
import { EditorMontos, type ColumnaMontos } from "../EditorMontos";
import type { FilaMonto } from "../useMontosEditables";

const filasDe = (nombres: string[]): FilaMonto[] =>
  nombres.map((nombre) => ({ clave: nombre, nombre, guardado: null, rowVersion: null, editable: true }));
const leer = async () => ["A", "B"];
const COLUMNAS: (ColumnaMontos<FilaMonto> | "valor")[] = [
  { id: "nombre", encabezado: "Nombre", filtro: "texto", texto: (f) => f.nombre },
  "valor",
];
const nada = () => {};

it("con más cambios que el máximo no envía nada, dice cuántos hay y conserva lo escrito", async () => {
  const user = userEvent.setup({ delay: null });
  const guardar = vi.fn(leer);
  render(
    <ToastProvider>
      <EditorMontos
        leer={leer}
        guardar={guardar}
        filasDe={filasDe}
        columnas={COLUMNAS}
        minimo={1}
        maximoCambios={1}
        clavePaginacion="pruebas.editor-montos"
        minWidth={500}
        textos={{
          ariaLabel: "Prueba",
          leyenda: "",
          exito: "Guardado.",
          errorLectura: () => ({ texto: "" }),
          errorGuardado: () => ({ texto: "" }),
        }}
        aviso={() => null}
        vacio={() => ({ mensaje: "" })}
        visible
        onEstado={nada}
        onReleerAnios={nada}
        onEnfocarTitulo={nada}
      />
    </ToastProvider>,
  );
  await user.type(await screen.findByLabelText("Valor de A, en pesos"), "1");
  await user.type(screen.getByLabelText("Valor de B, en pesos"), "2");
  await user.click(screen.getByRole("button", { name: "Guardar" }));
  expect(screen.getByRole("alert")).toHaveTextContent("Guarda máximo 1 cambios a la vez. Tienes 2.");
  expect(guardar).not.toHaveBeenCalled();
  expect(screen.getByLabelText("Valor de A, en pesos")).toHaveValue("1");

  await user.click(screen.getByRole("button", { name: "Deshacer el cambio de A" }));
  await user.click(screen.getByRole("button", { name: "Guardar" }));
  expect(guardar).toHaveBeenCalledTimes(1);
});

it("el máximo de las tarifas SOAT es el del contrato", () => {
  expect(MAX_CAMBIOS_TARIFAS_SOAT).toBe(500);
});
