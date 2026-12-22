// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen } from "@testing-library/react";
import { createElement, useState } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { SelectorColumnas, type SelectorColumnasProps } from "../SelectorColumnas";

// Uso: <SelectorColumnas columnas={…} visibles={…} onCambio={…} contador grupos atajos />
const COLUMNAS = ["a", "b", "c", "d", "e", "f"].map((k) => ({ clave: k, texto: `Col ${k}` }));

function Envoltura(props: Partial<SelectorColumnasProps> & { inicial: string[]; espia?: (v: string[]) => void }) {
  const { inicial, espia, ...resto } = props;
  const [v, setV] = useState(inicial);
  return createElement(SelectorColumnas, {
    columnas: COLUMNAS,
    visibles: v,
    onCambio: (n: string[]) => {
      espia?.(n);
      setV(n);
    },
    ...resto,
  });
}
const abrir = () => fireEvent.click(screen.getByRole("button", { expanded: false }));

afterEach(cleanup);

describe("SelectorColumnas", () => {
  it("mismo comportamiento que en Comparendos: oculta y muestra columnas respetando el orden", () => {
    const espia = vi.fn();
    render(createElement(Envoltura, { inicial: ["a", "b", "c"], espia }));
    abrir();
    fireEvent.click(screen.getByLabelText("Col b"));
    expect(espia).toHaveBeenLastCalledWith(["a", "c"]);
    fireEvent.click(screen.getByLabelText("Col b"));
    expect(espia).toHaveBeenLastCalledWith(["a", "b", "c"]);
    expect(screen.getByRole("button", { name: "Columnas: elegir columnas visibles" })).toBeTruthy();
  });

  it("mínimo una columna: no la quita, sigue marcada y avisa", () => {
    const espia = vi.fn();
    render(createElement(Envoltura, { inicial: ["a"], espia }));
    abrir();
    const casilla = screen.getByLabelText("Col a") as HTMLInputElement;
    fireEvent.click(casilla);
    expect(espia).not.toHaveBeenCalled();
    expect(casilla.checked).toBe(true);
    expect(screen.getByRole("status").textContent).toBe("Deje al menos una columna.");
  });

  it("el mensaje de mínimo es configurable", () => {
    render(createElement(Envoltura, { inicial: ["a"], mensajeMinimo: "Mínimo una." }));
    abrir();
    fireEvent.click(screen.getByLabelText("Col a"));
    expect(screen.getByRole("status").textContent).toBe("Mínimo una.");
  });

  it("contador: 4 visibles de 6", () => {
    render(createElement(Envoltura, { inicial: ["a", "b", "c", "d"], contador: true }));
    expect(screen.getByRole("button").textContent).toBe("Columnas visibles (4 de 6)");
  });

  it("grupos y atajos: agrupa los campos y el atajo aplica el conjunto de una vez", () => {
    const espia = vi.fn();
    render(
      createElement(Envoltura, {
        inicial: ["a"],
        espia,
        grupos: [
          { titulo: "Básicos", claves: ["a", "b"] },
          { titulo: "Extra", claves: ["c", "d"] },
        ],
        atajos: [
          { texto: "Básica", claves: ["a", "b"] },
          { texto: "Completa", claves: ["a", "b", "c", "d", "e", "f"] },
        ],
      }),
    );
    abrir();
    expect(screen.getByRole("group", { name: "Básicos" }).textContent).toContain("Col b");
    expect(screen.getByRole("group", { name: "Extra" }).textContent).toContain("Col d");
    fireEvent.click(screen.getByRole("button", { name: "Completa" }));
    expect(espia).toHaveBeenLastCalledWith(["a", "b", "c", "d", "e", "f"]);
    fireEvent.click(screen.getByRole("button", { name: "Básica" }));
    expect(espia).toHaveBeenLastCalledWith(["a", "b"]);
  });

  it("teclado: Escape cierra y el foco vuelve al botón; aria-expanded refleja el estado", () => {
    render(createElement(Envoltura, { inicial: ["a", "b"] }));
    const boton = screen.getByRole("button");
    expect(boton.getAttribute("aria-expanded")).toBe("false");
    fireEvent.click(boton);
    expect(boton.getAttribute("aria-expanded")).toBe("true");
    expect(screen.getByRole("dialog")).toBeTruthy();
    (screen.getByLabelText("Col a") as HTMLElement).focus();
    act(() => {
      fireEvent.keyDown(document, { key: "Escape" });
    });
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(document.activeElement).toBe(boton);
  });

  it("clic fuera cierra el panel", () => {
    render(createElement(Envoltura, { inicial: ["a", "b"] }));
    abrir();
    fireEvent.mouseDown(document.body);
    expect(screen.queryByRole("dialog")).toBeNull();
  });
});
