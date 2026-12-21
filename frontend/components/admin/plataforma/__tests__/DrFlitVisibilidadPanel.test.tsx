import { beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { ApiError } from "@/lib/api/types";
import { DrFlitVisibilidadPanel } from "../DrFlitVisibilidadPanel";

// Se simula `apiFetch` (no las funciones del módulo): así la prueba fija la ruta y la forma por producto del contrato §2
// (`GET/PUT /api/v1/admin/plataforma/dr-flit/productos`). El mock anterior imitaba la forma global y daba falso verde.
const apiFetch = vi.fn();
vi.mock("@/lib/api/client", () => ({ apiFetch: (...args: unknown[]) => apiFetch(...args) }));

const RUTA = "/api/v1/admin/plataforma/dr-flit/productos";

type Item = { producto: string; uiEnabled: boolean; rowVersion: number | null; updatedAt: string | null; updatedBy: string | null };
const item = (producto: string, uiEnabled: boolean, rowVersion: number | null): Item => ({
  producto,
  uiEnabled,
  rowVersion,
  updatedAt: null,
  updatedBy: null,
});

/** Responde GET con la lista y cada PUT con lo que diga `put`. */
function servidor(lista: () => Item[], put: (producto: string, body: { uiEnabled: boolean; rowVersion: number | null }) => Item | Error) {
  apiFetch.mockImplementation(async (path: string, init?: { method?: string; body?: { uiEnabled: boolean; rowVersion: number | null } }) => {
    if (path === RUTA && (!init?.method || init.method === "GET")) return lista();
    if (init?.method === "PUT" && path.startsWith(`${RUTA}/`)) {
      const r = put(decodeURIComponent(path.slice(RUTA.length + 1)), init.body!);
      if (r instanceof Error) throw r;
      return r;
    }
    throw new Error(`ruta inesperada ${init?.method ?? "GET"} ${path}`);
  });
}

const interruptor = (nombre: string) => screen.getByRole("switch", { name: `Mostrar DR. FLIT en ${nombre}` });

describe("DrFlitVisibilidadPanel — un interruptor por producto (HU #14925)", () => {
  beforeEach(() => {
    apiFetch.mockReset();
  });

  it("carga GET …/productos y pinta un interruptor por producto, en el orden de la suite", async () => {
    servidor(
      () => [item("plataforma", false, 1), item("comparendos", true, 3), item("tramites", true, 2)],
      () => new Error("sin PUT"),
    );
    render(<DrFlitVisibilidadPanel />);
    expect(screen.getByTestId("dr-flit-settings-loading")).toBeInTheDocument();
    await waitFor(() => expect(screen.getByTestId("dr-flit-settings-ready")).toBeInTheDocument());

    expect(apiFetch).toHaveBeenCalledWith(RUTA, expect.anything());
    const nombres = screen.getAllByRole("switch").map((s) => s.getAttribute("aria-label"));
    expect(nombres).toEqual([
      "Mostrar DR. FLIT en Trámites",
      "Mostrar DR. FLIT en Comparendos",
      "Mostrar DR. FLIT en Inicio (Hub)",
    ]);
    expect(interruptor("Trámites")).toHaveAttribute("aria-checked", "true");
    expect(interruptor("Inicio (Hub)")).toHaveAttribute("aria-checked", "false");
  });

  it("al cambiar un producto hace PUT …/productos/{producto} con su rowVersion y solo cambia esa fila", async () => {
    servidor(
      () => [item("tramites", true, 2), item("comparendos", false, 7)],
      (producto, body) => item(producto, body.uiEnabled, (body.rowVersion ?? 0) + 1),
    );
    render(<DrFlitVisibilidadPanel />);
    await waitFor(() => screen.getByTestId("dr-flit-settings-ready"));

    await userEvent.click(interruptor("Comparendos"));
    await waitFor(() => expect(interruptor("Comparendos")).toHaveAttribute("aria-checked", "true"));
    const puts = apiFetch.mock.calls.filter(([, init]) => init?.method === "PUT");
    expect(puts).toHaveLength(1);
    expect(puts[0][0]).toBe(`${RUTA}/comparendos`);
    expect(puts[0][1].body).toEqual({ uiEnabled: true, rowVersion: 7 });
    expect(interruptor("Trámites")).toHaveAttribute("aria-checked", "true");
  });

  it("tras un 409 muestra el aviso en esa fila, trae su valor actual y el siguiente cambio usa la versión nueva", async () => {
    let llamadasGet = 0;
    let putN = 0;
    servidor(
      () => {
        llamadasGet += 1;
        return llamadasGet === 1
          ? [item("tramites", false, 1), item("flotas", false, 4)]
          : [item("tramites", false, 1), item("flotas", true, 9)];
      },
      (producto, body) => {
        putN += 1;
        return putN === 1 ? new ApiError(409, "conflicto") : item(producto, body.uiEnabled, (body.rowVersion ?? 0) + 1);
      },
    );
    render(<DrFlitVisibilidadPanel />);
    await waitFor(() => screen.getByTestId("dr-flit-settings-ready"));

    await userEvent.click(interruptor("Flotas"));
    await waitFor(() => expect(interruptor("Flotas")).toHaveAttribute("aria-checked", "true"));
    const fila = screen.getByTestId("dr-flit-producto-flotas");
    expect(within(fila).getByText("No se pudo guardar Flotas")).toBeInTheDocument();
    expect(within(screen.getByTestId("dr-flit-producto-tramites")).queryByText(/No se pudo guardar/)).toBeNull();

    await userEvent.click(interruptor("Flotas"));
    await waitFor(() => expect(putN).toBe(2));
    const puts = apiFetch.mock.calls.filter(([, init]) => init?.method === "PUT");
    expect(puts[1][1].body).toEqual({ uiEnabled: false, rowVersion: 9 });
    await waitFor(() => expect(within(fila).queryByText("No se pudo guardar Flotas")).toBeNull());
  });

  it("un producto sin fila llega apagado con rowVersion null, se marca «Sin configurar» y el PUT con null la crea", async () => {
    servidor(
      () => [item("tramites", true, 4), item("iruc", false, null)],
      (producto, body) => item(producto, body.uiEnabled, 1),
    );
    render(<DrFlitVisibilidadPanel />);
    await waitFor(() => screen.getByTestId("dr-flit-settings-ready"));

    const fila = screen.getByTestId("dr-flit-producto-iruc");
    expect(within(fila).getByText(/Sin configurar/)).toBeInTheDocument();
    expect(within(screen.getByTestId("dr-flit-producto-tramites")).queryByText(/Sin configurar/)).toBeNull();
    expect(interruptor("IRUC")).toHaveAttribute("aria-checked", "false");

    await userEvent.click(interruptor("IRUC"));
    await waitFor(() => expect(interruptor("IRUC")).toHaveAttribute("aria-checked", "true"));
    const puts = apiFetch.mock.calls.filter(([, init]) => init?.method === "PUT");
    expect(puts[0][0]).toBe(`${RUTA}/iruc`);
    expect(puts[0][1].body).toEqual({ uiEnabled: true, rowVersion: null });
    expect(within(fila).queryByText(/Sin configurar/)).toBeNull();
  });

  it("un PUT con otro error (500) deja el interruptor como estaba, avisa en la fila y no vuelve a pedir la lista", async () => {
    servidor(() => [item("hub", false, 1), item("plataforma", false, 2)], () => new ApiError(500, "caída"));
    render(<DrFlitVisibilidadPanel />);
    await waitFor(() => screen.getByTestId("dr-flit-settings-ready"));

    await userEvent.click(interruptor("Inicio (Hub)"));
    const fila = screen.getByTestId("dr-flit-producto-plataforma");
    await waitFor(() => expect(within(fila).getByText("No se pudo guardar Inicio (Hub)")).toBeInTheDocument());
    expect(interruptor("Inicio (Hub)")).toHaveAttribute("aria-checked", "false");
    expect(interruptor("Inicio (Hub)")).toBeEnabled();
    expect(apiFetch.mock.calls.filter(([, init]) => !init?.method || init.method === "GET")).toHaveLength(1);
  });

  it("mientras una fila guarda, las demás siguen usables", async () => {
    let soltar: (v: Item) => void = () => {};
    apiFetch.mockImplementation(async (path: string, init?: { method?: string }) => {
      if (init?.method === "PUT") return new Promise<Item>((r) => (soltar = r));
      return [item("tramites", false, 1), item("iruc", false, 1)];
    });
    render(<DrFlitVisibilidadPanel />);
    await waitFor(() => screen.getByTestId("dr-flit-settings-ready"));

    await userEvent.click(interruptor("Trámites"));
    expect(interruptor("Trámites")).toBeDisabled();
    expect(interruptor("IRUC")).toBeEnabled();
    soltar(item("tramites", true, 2));
    await waitFor(() => expect(interruptor("Trámites")).toBeEnabled());
  });

  it("si la carga falla muestra el error con Reintentar y, al reintentar, abre la lista", async () => {
    apiFetch.mockRejectedValueOnce(new Error("fail"));
    render(<DrFlitVisibilidadPanel />);
    await waitFor(() => expect(screen.getByText("No se pudo cargar la configuración")).toBeInTheDocument());
    servidor(() => [item("tramites", true, 1)], () => new Error("sin PUT"));
    await userEvent.click(screen.getByRole("button", { name: "Reintentar" }));
    await waitFor(() => expect(screen.getByTestId("dr-flit-settings-ready")).toBeInTheDocument());
  });
});
