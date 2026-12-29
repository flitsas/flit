import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import Bandeja from "@/app/(app)/bandeja/page";
import { ToastProvider } from "@/components/Toast";

// S4.4: la barra de lo seleccionado. API simulada; datos inventados.
const push = vi.fn();
vi.mock("next/navigation", () => ({ useSearchParams: () => new URLSearchParams(), useRouter: () => ({ replace: vi.fn(), push }) }));
vi.mock("@/components/ComparendosShell", () => ({
  useSesion: () => ({ sesion: { usuario: { id: "u1", esSuperAdmin: false }, permisos: ["comparendos.bandeja.ver", "comparendos.dp.generar", "comparendos.avisos.enviar"], empresa: { id: "e1", nombre: "Empresa", capacidades: { derechosPeticion: true } } }, cargando: false, error: null }),
}));
const apiFetch = vi.fn();
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: (...a: unknown[]) => apiFetch(...a) }));

const fila = (n: number) => ({ id: `c${n}`, numero: `N${n}`, placa: `KTR10${n}`, estadoLegal: "Caducado", ventanaDescuento: "SinDescuento", estadoProceso: "SinProcesar", activo: true, pagado: false });
const barra = () => screen.queryByRole("group", { name: "Con los comparendos seleccionados" });

beforeEach(async () => {
  push.mockReset();
  apiFetch.mockImplementation((ruta: string) => {
    if (ruta === "/comparendos") return Promise.resolve({ items: [fila(1), fila(2), fila(3)], total: 3 });
    if (ruta === "/comparendos/contadores") return Promise.resolve({ estadosLegales: {}, proximosAVencer: 0, sinContraventor: 0, rechazadosOt: 0 });
    return Promise.resolve([]);
  });
  await act(async () => { render(<ToastProvider><Bandeja /></ToastProvider>); });
});
afterEach(cleanup);

describe("barra de lo seleccionado", () => {
  it("aparece al marcar el primero, se queda fija arriba y lleva las acciones", () => {
    expect(barra()).toBeNull();
    fireEvent.click(screen.getByRole("checkbox", { name: "Seleccionar N1" }));
    expect(within(barra()!).getByRole("status")).toHaveTextContent("1 seleccionado");
    expect(barra()).toHaveClass("sticky", "top-0");
    expect(within(barra()!).getByRole("button", { name: "Armar la carta" })).toBeInTheDocument();
    expect(within(barra()!).getByRole("button", { name: "Enviar aviso" })).toBeInTheDocument();
  });

  it("«Toda la página» marca los que faltan y se va; «Quitar selección» los suelta", () => {
    fireEvent.click(screen.getByRole("checkbox", { name: "Seleccionar N1" }));
    fireEvent.click(within(barra()!).getByRole("button", { name: "Toda la página" }));
    expect(within(barra()!).getByRole("status")).toHaveTextContent("3 seleccionados");
    expect(within(barra()!).queryByRole("button", { name: "Toda la página" })).toBeNull();
    fireEvent.click(within(barra()!).getByRole("button", { name: "Quitar selección" }));
    expect(barra()).toBeNull();
  });

  it("tocar al lado de la casilla la marca una sola vez y no abre el comparendo", () => {
    fireEvent.click(screen.getByRole("checkbox", { name: "Seleccionar N2" }).closest("label")!);
    expect(within(barra()!).getByRole("status")).toHaveTextContent("1 seleccionado");
    expect(push).not.toHaveBeenCalled();
  });
});
