import { cleanup, fireEvent, render } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

let ruta = "/tramites";
vi.mock("next/navigation", () => ({ usePathname: () => ruta }));
vi.mock("@/lib/api/client", () => ({ getToken: () => "tok" }));
const sendHeartbeat = vi.fn().mockResolvedValue("ok");
vi.mock("@/lib/session/send-heartbeat", () => ({ sendHeartbeat: () => sendHeartbeat() }));

import { ActividadSesion, debeLatir } from "../ActividadSesion";

describe("ActividadSesion", () => {
  beforeEach(() => {
    window.localStorage.clear();
    sendHeartbeat.mockClear();
    ruta = "/tramites";
  });
  afterEach(cleanup);

  it("un clic cuenta y envía un latido", async () => {
    render(<ActividadSesion />);
    fireEvent.click(document.body);
    await Promise.resolve();
    expect(sendHeartbeat).toHaveBeenCalledTimes(1);
  });

  it("una tecla cuenta", async () => {
    render(<ActividadSesion />);
    fireEvent.keyDown(document.body, { key: "a" });
    await Promise.resolve();
    expect(sendHeartbeat).toHaveBeenCalledTimes(1);
  });

  it("el movimiento del mouse no cuenta", async () => {
    render(<ActividadSesion />);
    fireEvent.mouseMove(document.body);
    fireEvent.mouseOver(document.body);
    await Promise.resolve();
    expect(sendHeartbeat).not.toHaveBeenCalled();
  });

  it("un clic o una tecla en la ventana de sesión cerrada no envía latido", async () => {
    const { getByRole } = render(
      <>
        <ActividadSesion />
        <div role="dialog">
          <button type="button" aria-label="Cerrar">
            ×
          </button>
          <button type="button" data-session-ended="">
            Iniciar sesión
          </button>
        </div>
      </>,
    );
    fireEvent.click(getByRole("button", { name: "Iniciar sesión" }));
    fireEvent.click(getByRole("button", { name: "Cerrar" }));
    fireEvent.keyDown(getByRole("button", { name: "Iniciar sesión" }), { key: "Escape" });
    await Promise.resolve();
    expect(sendHeartbeat).not.toHaveBeenCalled();
  });

  it("un clic dentro del aviso de inactividad no envía latido", async () => {
    const { getByText } = render(
      <>
        <ActividadSesion />
        <div role="dialog">
          <p data-idle-aviso="">Llevas un rato sin usar la plataforma</p>
        </div>
      </>,
    );
    fireEvent.click(getByText(/Llevas un rato/));
    await Promise.resolve();
    expect(sendHeartbeat).not.toHaveBeenCalled();
  });

  it("un clic dentro de un elemento que detiene la propagación también cuenta", async () => {
    const { getByTestId } = render(
      <>
        <ActividadSesion />
        <div data-testid="aviso" onClick={(e) => e.stopPropagation()} />
      </>,
    );
    fireEvent.click(getByTestId("aviso"));
    await Promise.resolve();
    expect(sendHeartbeat).toHaveBeenCalledTimes(1);
  });

  it("el cambio de ruta cuenta; la carga inicial no", async () => {
    const { rerender } = render(<ActividadSesion />);
    await Promise.resolve();
    expect(sendHeartbeat).not.toHaveBeenCalled();
    ruta = "/admin/companies";
    rerender(<ActividadSesion />);
    await Promise.resolve();
    expect(sendHeartbeat).toHaveBeenCalledTimes(1);
  });

  it("no late en login ni portales por token", () => {
    expect(debeLatir("/login")).toBe(false);
    expect(debeLatir("/portal/abc")).toBe(false);
    expect(debeLatir("/tramites/1")).toBe(true);
    expect(debeLatir("/admin/x")).toBe(true);
  });
});
