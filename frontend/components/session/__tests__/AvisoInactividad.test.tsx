import { act, cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { SESSION_EXPIRED_EVENT } from "@/lib/auth/session";

let ruta = "/tramites";
vi.mock("next/navigation", () => ({ usePathname: () => ruta }));
vi.mock("@/lib/api/client", () => ({ getToken: () => "tok" }));

const estado = vi.fn();
const cerrarSesionHub = vi.hoisted(() => vi.fn());
vi.mock("@/lib/auth/cerrar-sesion", () => ({ cerrarSesionHub }));
vi.mock("@/lib/session/idle-clock", async (orig) => {
  const real = await orig<typeof import("@/lib/session/idle-clock")>();
  return { ...real, fetchSessionStatus: () => estado() };
});

import { AvisoInactividad } from "../AvisoInactividad";

const SERVER_NOW = "2026-12-02T10:00:00.000Z";
function respuesta(idleSec: number, extra: Record<string, unknown> = {}) {
  return {
    serverNow: SERVER_NOW,
    lastActivityAt: new Date(Date.parse(SERVER_NOW) - idleSec * 1000).toISOString(),
    idleTimeoutSec: 3600,
    warnAfterSec: 3300,
    ...extra,
  };
}

/** El servidor sigue contando: cada consulta devuelve la inactividad inicial más lo que ya corrió. */
function servidorVivo(idleInicial: number, extra: Record<string, unknown> = {}) {
  const t0 = performance.now();
  estado.mockImplementation(async () => respuesta(idleInicial + (performance.now() - t0) / 1000, extra));
}

async function montar() {
  render(<AvisoInactividad />);
  await act(async () => {
    await Promise.resolve();
    await Promise.resolve();
  });
}
const avanzar = (ms: number) => act(async () => { await vi.advanceTimersByTimeAsync(ms); });

describe("AvisoInactividad (HU #14833)", () => {
  const expirada = vi.fn();
  beforeEach(() => {
    vi.useFakeTimers();
    estado.mockReset();
    expirada.mockReset();
    cerrarSesionHub.mockReset();
    window.addEventListener(SESSION_EXPIRED_EVENT, expirada);
    ruta = "/tramites";
  });
  afterEach(() => {
    window.removeEventListener(SESSION_EXPIRED_EVENT, expirada);
    cleanup();
    vi.useRealTimers();
  });

  it("muestra el aviso a los 55 min y no antes", async () => {
    servidorVivo(3290);
    await montar();
    expect(screen.queryByRole("dialog")).toBeNull();
    await avanzar(11_000);
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    expect(screen.getByText("Tu sesión se va a cerrar")).toBeInTheDocument();
    expect(
      screen.getByText(
        "Llevas 55 minutos sin usar la plataforma. En 5 minutos cerraremos tu sesión. Si vuelves a usarla antes, seguirá abierta.",
      ),
    ).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Aceptar" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /extender|continuar/i })).toBeNull();
  });

  it("a los 60 min cierra con motivo IDLE aunque el aviso siga visible", async () => {
    servidorVivo(3400);
    await montar();
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    await avanzar(205_000);
    expect(expirada).toHaveBeenCalledTimes(1);
    expect((expirada.mock.calls[0][0] as CustomEvent).detail.reason).toBe("IDLE");
    expect(cerrarSesionHub).toHaveBeenCalledTimes(1);
    expect(screen.queryByText("Tu sesión se va a cerrar")).toBeNull();
  });

  it("Aceptar solo oculta el aviso y el reloj sigue", async () => {
    servidorVivo(3400);
    await montar();
    fireEvent.click(screen.getByRole("button", { name: "Aceptar" }));
    expect(screen.queryByRole("dialog")).toBeNull();
    await avanzar(205_000);
    expect(expirada).toHaveBeenCalledTimes(1);
  });

  it("la X oculta el aviso y el reloj sigue", async () => {
    servidorVivo(3400);
    await montar();
    fireEvent.click(screen.getByRole("button", { name: "Cerrar" }));
    expect(screen.queryByRole("dialog")).toBeNull();
    await avanzar(205_000);
    expect(expirada).toHaveBeenCalledTimes(1);
  });

  it("un clic en el texto o en la cuenta no cierra el aviso ni reinicia el reloj", async () => {
    servidorVivo(3400);
    await montar();
    fireEvent.click(screen.getByText(/Llevas 55 minutos/));
    fireEvent.click(screen.getByTestId("cuenta-regresiva"));
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    await avanzar(205_000);
    expect(expirada).toHaveBeenCalledTimes(1);
  });

  it("cambiar la hora del equipo no mueve el aviso ni el cierre", async () => {
    servidorVivo(3000);
    await montar();
    vi.setSystemTime(new Date("2030-01-01T00:00:00Z"));
    await avanzar(100_000);
    expect(screen.queryByRole("dialog")).toBeNull();
    vi.setSystemTime(new Date("2020-01-01T00:00:00Z"));
    await avanzar(250_000);
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    expect(expirada).not.toHaveBeenCalled();
  });

  it("al volver a la pestaña recalcula y muestra el aviso", async () => {
    servidorVivo(100);
    await montar();
    expect(screen.queryByRole("dialog")).toBeNull();
    // Pestaña oculta: el estado llega ya con 56 min de inactividad.
    estado.mockResolvedValue(respuesta(3360));
    await act(async () => {
      document.dispatchEvent(new Event("visibilitychange"));
      await Promise.resolve();
      await Promise.resolve();
    });
    expect(screen.getByRole("dialog")).toBeInTheDocument();
  });

  it("legacy (lastActivityAt nulo): ni aviso ni cierre", async () => {
    estado.mockResolvedValue(respuesta(0, { lastActivityAt: null }));
    await montar();
    await avanzar(4_000_000);
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(expirada).not.toHaveBeenCalled();
  });

  it("usa los minutos de la configuración global", async () => {
    estado.mockResolvedValue(respuesta(1300, { warnAfterSec: 1200, idleTimeoutSec: 1500 }));
    await montar();
    expect(
      screen.getByText(
        "Llevas 20 minutos sin usar la plataforma. En 5 minutos cerraremos tu sesión. Si vuelves a usarla antes, seguirá abierta.",
      ),
    ).toBeInTheDocument();
  });

  it("la cuenta regresiva muestra lo que falta y baja cada segundo", async () => {
    estado.mockResolvedValue(respuesta(3300));
    await montar();
    const reloj = screen.getByTestId("cuenta-regresiva");
    expect(reloj).toHaveTextContent("5:00");
    expect(reloj).toHaveAttribute("aria-label", "Tiempo restante para el cierre: 5 minutos");
    await avanzar(1_000);
    expect(reloj).toHaveTextContent("4:59");
    expect(reloj).toHaveAttribute("aria-label", "Tiempo restante para el cierre: 4 minutos y 59 segundos");
  });

  it("no actúa en login", async () => {
    ruta = "/login";
    await montar();
    expect(estado).not.toHaveBeenCalled();
  });
});
