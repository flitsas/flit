// HU #15299 §3.6 — aviso antes de perder cambios: recarga, enlaces de la página o del dock y botones que navegan.
// Uso de ejemplo: const { pedirSalida, modal } = useAvisoSalida({ pendientes: 2, guardando: false });
import { fireEvent, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { hasUnsavedWork } from "@/lib/auth/unsaved-work";
import { useAvisoSalida } from "../useAvisoSalida";

const nav = vi.hoisted(() => ({ push: vi.fn() }));
vi.mock("next/navigation", () => ({ useRouter: () => nav }));

const volver = vi.fn();
const alEnlace = vi.fn((e: { preventDefault: () => void }) => e.preventDefault());

function Pantalla({ pendientes = 0, guardando = false }: { pendientes?: number; guardando?: boolean }) {
  const { pedirSalida, modal } = useAvisoSalida({ pendientes, guardando });
  return (
    <>
      <button onClick={() => pedirSalida(volver)}>Volver</button>
      <a href="/otra" onClick={alEnlace}>
        Otra
      </a>
      <a href="/otra" target="_blank" rel="noreferrer" onClick={alEnlace}>
        Pestaña nueva
      </a>
      <a href="?q=1" onClick={alEnlace}>
        Misma ruta
      </a>
      {modal}
    </>
  );
}

const recargar = () => {
  const e = new Event("beforeunload", { cancelable: true });
  window.dispatchEvent(e);
  return e.defaultPrevented;
};
const enlace = (name: string) => screen.getByRole("link", { name, hidden: true });
const dialogo = () => screen.queryByRole("dialog");

beforeEach(() => vi.clearAllMocks());

describe("useAvisoSalida", () => {
  it("sin cambios no pregunta en ninguna salida", async () => {
    render(<Pantalla />);
    await userEvent.click(screen.getByText("Volver"));
    expect(volver).toHaveBeenCalledTimes(1);
    await userEvent.click(enlace("Otra"));
    expect(alEnlace).toHaveBeenCalledTimes(1);
    expect(dialogo()).not.toBeInTheDocument();
    expect(recargar()).toBe(false);
    expect(hasUnsavedWork()).toBe(false);
  });

  it("con cambios detiene la recarga y cuenta como trabajo sin guardar en el corte de sesión", () => {
    render(<Pantalla pendientes={1} />);
    expect(recargar()).toBe(true);
    expect(hasUnsavedWork()).toBe(true);
  });

  it("un botón que navega pregunta; Seguir editando devuelve el foco; Descartar y salir navega", async () => {
    render(<Pantalla pendientes={3} />);
    await userEvent.click(screen.getByText("Volver"));
    expect(screen.getByRole("dialog", { name: "Tienes cambios sin guardar" })).toHaveTextContent(
      "Si sales se pierden 3 cambios.",
    );
    expect(screen.getByRole("button", { name: "Seguir editando" })).toHaveFocus();
    await userEvent.click(screen.getByRole("button", { name: "Seguir editando" }));
    expect(volver).not.toHaveBeenCalled();
    expect(screen.getByText("Volver")).toHaveFocus();
    await userEvent.click(screen.getByText("Volver"));
    await userEvent.click(screen.getByRole("button", { name: "Descartar y salir" }));
    expect(volver).toHaveBeenCalledTimes(1);
    expect(dialogo()).not.toBeInTheDocument();
  });

  it("un enlace se detiene antes de su onClick y, al aceptar, se repite el mismo clic sin volver a preguntar", async () => {
    render(<Pantalla pendientes={1} />);
    await userEvent.click(enlace("Otra"));
    expect(alEnlace).not.toHaveBeenCalled();
    expect(dialogo()).toHaveTextContent("Si sales se pierde 1 cambio.");
    await userEvent.click(screen.getByRole("button", { name: "Descartar y salir" }));
    expect(alEnlace).toHaveBeenCalledTimes(1);
    expect(dialogo()).not.toBeInTheDocument();
    expect(recargar()).toBe(false);
  });

  it("si el enlace ya no está al aceptar, navega a su ruta", async () => {
    const suelto = document.createElement("a");
    suelto.href = "/menu?x=1";
    document.body.append(suelto);
    render(<Pantalla pendientes={1} />);
    fireEvent.click(suelto);
    suelto.remove();
    await userEvent.click(screen.getByRole("button", { name: "Descartar y salir" }));
    expect(nav.push).toHaveBeenCalledWith("/menu?x=1");
  });

  it("no detiene pestaña nueva, clic con tecla modificadora ni enlaces a la misma ruta", () => {
    render(<Pantalla pendientes={1} />);
    fireEvent.click(enlace("Pestaña nueva"));
    fireEvent.click(enlace("Otra"), { ctrlKey: true });
    fireEvent.click(enlace("Misma ruta"));
    expect(alEnlace).toHaveBeenCalledTimes(3);
    expect(dialogo()).not.toBeInTheDocument();
  });

  it("al desmontarse deja de interceptar enlaces, recargas y el corte de sesión", () => {
    const { unmount } = render(<Pantalla pendientes={1} />);
    expect(recargar()).toBe(true);
    unmount();
    expect(recargar()).toBe(false);
    expect(hasUnsavedWork()).toBe(false);
    const suelto = document.createElement("a");
    suelto.href = "/otra";
    const pulsado = vi.fn((e: Event) => e.preventDefault());
    suelto.addEventListener("click", pulsado);
    document.body.append(suelto);
    fireEvent.click(suelto);
    suelto.remove();
    expect(pulsado).toHaveBeenCalledTimes(1);
  });

  it("mientras guarda avisa; si termina bien se cierra solo y no reaparece", async () => {
    const { rerender } = render(<Pantalla pendientes={1} guardando />);
    await userEvent.click(screen.getByText("Volver"));
    expect(screen.getByRole("dialog", { name: "Aún se están guardando los cambios" })).toHaveTextContent(
      "Si sales ahora no verás si se guardaron.",
    );
    expect(screen.getByRole("button", { name: "Quedarme" })).toHaveFocus();
    rerender(<Pantalla />);
    expect(dialogo()).not.toBeInTheDocument();
    rerender(<Pantalla pendientes={1} />);
    expect(dialogo()).not.toBeInTheDocument();
    expect(volver).not.toHaveBeenCalled();
  });

  it("si el guardado falla con el aviso abierto, pasa al caso de cambios sin guardar", async () => {
    const { rerender } = render(<Pantalla pendientes={2} guardando />);
    await userEvent.click(screen.getByText("Volver"));
    rerender(<Pantalla pendientes={2} />);
    expect(dialogo()).toHaveTextContent("Si sales se pierden 2 cambios.");
    expect(screen.getByRole("button", { name: "Seguir editando" })).toHaveFocus();
    await userEvent.click(screen.getByRole("button", { name: "Descartar y salir" }));
    expect(volver).toHaveBeenCalledTimes(1);
  });
});
