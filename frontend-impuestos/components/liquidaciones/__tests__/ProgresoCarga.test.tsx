import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/react";
import { DetalleLote } from "@/components/liquidaciones/DetalleLote";
import { fetchPorRuta, item, lote } from "./fixtures";

// Uso de ejemplo: /liquidaciones/L?trabajo=T-1 tras confirmar una carga masiva (A5). Mientras el trabajo esté PENDIENTE o
// PROCESANDO, el detalle del lote muestra «Cargando placas: 12.000 de 35.000» y sondea el trabajo; en ERROR, el mensaje en
// español y «Reintentar carga»; en LISTA, el lote como siempre.

const push = vi.fn();
let busqueda = new URLSearchParams("trabajo=T-1");
vi.mock("next/navigation", () => ({
  usePathname: () => "/liquidaciones/L",
  useRouter: () => ({ replace: vi.fn(), push, refresh: vi.fn() }),
  useSearchParams: () => busqueda,
  notFound: () => {
    throw new Error("NEXT_NOT_FOUND");
  },
}));

const TRABAJO = /^GET \/api\/v1\/impuestos\/liquidaciones\/masiva\/trabajos\/T-1/;
const ITEMS = /^GET \/api\/v1\/impuestos\/liquidaciones\/L\/items/;
const LOTE = /^GET \/api\/v1\/impuestos\/liquidaciones\/L(\?|$)/;

function montar(trabajo: Record<string, unknown>) {
  const fetchMock = fetchPorRuta([
    [TRABAJO, () => Response.json({ id: "T-1", liquidacionId: "L", procesadas: 0, total: 35000, ...trabajo })],
    [ITEMS, () => Response.json({ items: [item({ liquidacionId: "L" })], total: 1, page: 1, pageSize: 10 })],
    [LOTE, () => Response.json(lote({ id: "L" }))],
  ]);
  vi.stubGlobal("fetch", fetchMock);
  render(<DetalleLote liquidacionId="L" puedeCerrar puedeRelanzar esSuperAdmin={false} />);
  return fetchMock;
}

beforeEach(() => {
  push.mockReset();
  busqueda = new URLSearchParams("trabajo=T-1");
});
afterEach(() => vi.unstubAllGlobals());

describe("DetalleLote — A5 carga asíncrona", () => {
  it("PROCESANDO: barra «Cargando placas» con el avance y sin pedir el lote todavía", async () => {
    const fetchMock = montar({ estado: "PROCESANDO", procesadas: 12000 });
    const barra = await screen.findByRole("progressbar", { name: "Cargando placas" });
    expect(barra).toHaveAttribute("aria-valuenow", "12000");
    expect(barra).toHaveAttribute("aria-valuemax", "35000");
    expect(screen.getByText("Cargando placas: 12.000 de 35.000")).toBeInTheDocument();
    expect(fetchMock.mock.calls.some(([u]) => LOTE.test(`GET ${new URL(String(u), "http://app").pathname}`))).toBe(false);
  });

  it("ERROR: el mensaje en español y «Reintentar carga», que vuelve a la carga masiva", async () => {
    montar({ estado: "ERROR", mensajeAmigable: "No se pudo leer el archivo. Revísalo y vuelve a cargarlo." });
    expect(await screen.findByText("No se pudo leer el archivo. Revísalo y vuelve a cargarlo.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Reintentar carga" }));
    expect(push).toHaveBeenCalledWith("/liquidaciones/masiva");
  });

  it("LISTA: el detalle del lote de siempre", async () => {
    montar({ estado: "LISTA", procesadas: 35000 });
    expect(await screen.findByRole("table", { name: "Placas del lote" })).toBeInTheDocument();
  });

  it("sin ?trabajo no consulta ningún trabajo", async () => {
    busqueda = new URLSearchParams();
    const fetchMock = montar({ estado: "PROCESANDO" });
    await screen.findByRole("table", { name: "Placas del lote" });
    expect(fetchMock.mock.calls.some(([u]) => String(u).includes("/trabajos/"))).toBe(false);
  });
});
