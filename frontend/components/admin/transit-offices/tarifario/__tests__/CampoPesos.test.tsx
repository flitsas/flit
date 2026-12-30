// HU #15296 — foco y selección del campo de pesos y porcentaje. La selección nativa del navegador se comprueba aparte.
// Uso de ejemplo: <CampoPesos id="v" etiqueta="Valor" valor="310000" onChange={…} onError={…} />
import { useState } from "react";
import { act, createEvent, fireEvent, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { CampoPesos, CampoPorcentaje } from "../CampoPesos";

function Prueba({ inicial, porcentaje, soloLectura, onError = () => undefined }: {
  inicial: string;
  porcentaje?: boolean;
  soloLectura?: boolean;
  onError?: (mensaje: string) => void;
}) {
  const [valor, setValor] = useState(inicial);
  const Campo = porcentaje ? CampoPorcentaje : CampoPesos;
  return <Campo id="v" etiqueta="Valor" valor={valor} onChange={setValor} onError={onError} soloLectura={soloLectura} />;
}
const campo = () => screen.getByLabelText<HTMLInputElement>("Valor");
const seleccion = () => [campo().selectionStart, campo().selectionEnd];

describe("D1 — al recibir el foco se selecciona todo", () => {
  it.each([
    ["Tab", () => userEvent.tab()],
    ["clic", () => userEvent.click(campo())],
    ["clic en la etiqueta", () => userEvent.click(screen.getByText("Valor"))],
    ["código", async () => act(() => campo().focus())],
  ])("con %s se ve el texto sin formato, seleccionado, y lo escrito lo reemplaza", async (_via, enfocar) => {
    render(<Prueba inicial="310000" />);
    expect(campo()).toHaveValue("310.000");
    await enfocar();
    expect(campo()).toHaveFocus();
    expect(campo()).toHaveValue("310000");
    expect(seleccion()).toEqual([0, 6]);
    await userEvent.keyboard("320000");
    expect(campo()).toHaveValue("320000");
    await userEvent.tab();
    expect(campo()).toHaveValue("320.000");
  });

  it("vale también para el porcentaje", async () => {
    render(<Prueba inicial="1,5" porcentaje />);
    await userEvent.click(campo());
    expect(seleccion()).toEqual([0, 3]);
    await userEvent.keyboard("2,5");
    expect(campo()).toHaveValue("2,5");
  });

  it("un texto que no se entiende también se selecciona entero, sin cambiarlo", async () => {
    render(<Prueba inicial="279000,50" />);
    act(() => campo().focus());
    expect(campo()).toHaveValue("279000,50");
    expect(seleccion()).toEqual([0, 9]);
  });

  it("con el foco puesto, pulsar o volver a enfocar por código no toca la selección", async () => {
    render(<Prueba inicial="310000" />);
    act(() => campo().focus());
    campo().setSelectionRange(2, 2);
    const pulsar = createEvent.mouseDown(campo());
    fireEvent(campo(), pulsar);
    expect(pulsar.defaultPrevented).toBe(false);
    act(() => campo().focus());
    expect(seleccion()).toEqual([2, 2]);
    await userEvent.keyboard("9");
    expect(campo()).toHaveValue("3190000");
  });

  it("con todo seleccionado, pulsar quita la selección: si no, arrastrar movería el texto en vez de seleccionar", () => {
    render(<Prueba inicial="310000" />);
    act(() => campo().focus());
    fireEvent.mouseDown(campo(), { shiftKey: true });
    expect(seleccion()).toEqual([0, 6]);
    fireEvent.mouseDown(campo());
    expect(campo().selectionStart).toBe(campo().selectionEnd);
  });

  it("solo el botón principal evita que el navegador coloque el cursor", () => {
    render(<Prueba inicial="310000" />);
    const derecho = createEvent.mouseDown(campo(), { button: 2 });
    fireEvent(campo(), derecho);
    expect(derecho.defaultPrevented).toBe(false);
    expect(campo()).not.toHaveFocus();
  });

  it("al volver a la ventana conserva el cursor y lo que se estaba escribiendo", () => {
    const onError = vi.fn();
    render(<Prueba inicial="310000" onError={onError} />);
    act(() => campo().focus());
    campo().setSelectionRange(2, 2);
    // Al cambiar de ventana el campo recibe blur, pero sigue siendo el elemento activo.
    fireEvent.blur(campo());
    expect(campo()).toHaveValue("310000");
    fireEvent.focus(campo());
    expect(seleccion()).toEqual([2, 2]);
    expect(onError).not.toHaveBeenCalled();
  });

  it("en solo lectura no selecciona ni evita el clic", () => {
    render(<Prueba inicial="310000" soloLectura />);
    const pulsar = createEvent.mouseDown(campo());
    fireEvent(campo(), pulsar);
    expect(pulsar.defaultPrevented).toBe(false);
    act(() => campo().focus());
    expect(campo().selectionStart).toBe(campo().selectionEnd);
  });
});
