import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { GridLiquidaciones } from "@/components/liquidaciones/GridLiquidaciones";
import { TablaPlacas } from "@/components/liquidaciones/TablaPlacas";
import { fetchPorRuta } from "./fixtures";

// Uso de ejemplo: /liquidaciones?situacion=COACTIVO&departamento=25. Correcciones de la revisión de los indicadores por
// situación (impuestos.v1 1.6.0): lista de departamentos del último resumen (M-2), resumen refrescado tras «Liquidar
// ahora» / «Reprocesar selección» y por compañía (M-3), tablist con tabpanel y foco itinerante (M-4), casillas
// deshabilitadas en SIN_COBERTURA y NO_APLICA (M-7). Datos con placeholders (Ley 1581).

const replace = vi.fn();
let busqueda = new URLSearchParams();
vi.mock("next/navigation", () => ({
  usePathname: () => "/liquidaciones",
  useRouter: () => ({ replace, push: vi.fn(), refresh: vi.fn() }),
  useSearchParams: () => busqueda,
}));

const PLACAS = /^GET \/api\/v1\/impuestos\/liquidaciones\/placas(\?|$)/;
const RESUMEN = /^GET \/api\/v1\/impuestos\/liquidaciones\/placas\/resumen(\?|$)/;

function fila(placa: string, parcial: Record<string, unknown> = {}) {
  return {
    placa,
    origen: "LOTE",
    ultimaEjecucion: "2026-12-10T14:00:00Z",
    estado: "EXITOSO",
    resultadoStatus: "con_deuda",
    parcial: false,
    capa: null,
    errorCodigo: null,
    errorClase: null,
    total: 884000,
    ejecuciones: 1,
    departamento: { codigo: "25", nombre: "Cundinamarca" },
    liquidacionId: "L1",
    itemId: `I-${placa}`,
    situacion: "CON_DEUDA",
    situacionTotal: 884000,
    ultimaFallida: false,
    ...parcial,
  };
}

const pagina = (items: unknown[]) => ({ items, total: items.length, page: 1, pageSize: 20 });

const RESUMEN_BASE = {
  conDeuda: { placas: 174, total: 346149333, sinValor: 121 },
  coactivo: { placas: 8 },
  alDia: { placas: 2291 },
  sinObligacion: { placas: 3 },
  sinInformacion: { placas: 373 },
  noAplica: { placas: 1117 },
  departamentos: [
    { codigo: "25", nombre: "CUNDINAMARCA", placas: 1756 },
    { codigo: "11", nombre: "BOGOTA D.C.", placas: 12 },
  ],
};

type Regla = Parameters<typeof fetchPorRuta>[0][number];

function simular(reglas: Regla[], resumen: () => Response | Promise<Response> = () => Response.json(RESUMEN_BASE), filas: unknown[] = [fila("ABC123")]) {
  const fetchMock = fetchPorRuta([...reglas, [RESUMEN, resumen], [PLACAS, () => Response.json(pagina(filas))]]);
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

const pedidos = (fetchMock: ReturnType<typeof fetchPorRuta>, ruta: string) =>
  fetchMock.mock.calls
    .filter(([, i]) => ((i as RequestInit | undefined)?.method ?? "GET") === "GET")
    .map(([u]) => new URL(String(u), "http://app"))
    .filter((u) => u.pathname === `/api/v1/impuestos/liquidaciones/${ruta}`);

const tabsDe = () => within(screen.getByRole("tablist", { name: "Situación de las placas" })).getAllByRole("tab");

beforeEach(() => {
  replace.mockReset();
  busqueda = new URLSearchParams();
});
afterEach(() => vi.unstubAllGlobals());

describe("M-2 — selector de departamento con la lista del último resumen", () => {
  it("al cambiar de departamento la lista y sus cifras salen del resumen nuevo, no se retiene la anterior", async () => {
    let n = 0;
    const segundo = { ...RESUMEN_BASE, departamentos: [{ codigo: "25", nombre: "CUNDINAMARCA", placas: 1800 }, { codigo: "11", nombre: "BOGOTA D.C.", placas: 12 }, { codigo: "05", nombre: "ANTIOQUIA", placas: 4 }] };
    simular([], () => Response.json(n++ === 0 ? RESUMEN_BASE : segundo));
    busqueda = new URLSearchParams("departamento=25");
    const { rerender } = render(<GridLiquidaciones puedeCrear={false} bloqueo={null} />);
    const selector = await screen.findByRole("combobox", { name: "Departamento" });
    await within(selector).findByRole("option", { name: "Cundinamarca (1.756)" });
    busqueda = new URLSearchParams("departamento=11");
    rerender(<GridLiquidaciones puedeCrear={false} bloqueo={null} />);
    await within(selector).findByRole("option", { name: "Cundinamarca (1.800)" });
    expect(within(selector).getAllByRole("option").map((o) => o.textContent)).toEqual(["Todos", "Cundinamarca (1.800)", "Bogotá D.C. (12)", "Antioquia (4)"]);
  });

  it("un ?departamento de la URL que no está en la lista se añade como opción", async () => {
    simular([]);
    busqueda = new URLSearchParams("departamento=99");
    render(<GridLiquidaciones puedeCrear={false} bloqueo={null} />);
    const selector = await screen.findByRole("combobox", { name: "Departamento" });
    await within(selector).findByRole("option", { name: "Cundinamarca (1.756)" });
    expect(within(selector).getAllByRole("option").map((o) => o.getAttribute("value"))).toEqual(["", "25", "11", "99"]);
    expect(selector).toHaveValue("99");
  });
});

describe("M-3 — el resumen se refresca tras liquidar o reprocesar y por compañía", () => {
  it("«Liquidar ahora» vuelve a pedir el resumen", async () => {
    const fetchMock = simular([[/^POST \/api\/v1\/impuestos\/liquidaciones\/placas\/ABC123\/liquidar/, () => Response.json({ liquidacionId: "L2", itemId: "I2" }, { status: 201 })]]);
    render(<GridLiquidaciones puedeCrear={false} bloqueo={null} puedeLiquidar />);
    await screen.findByRole("tab", { name: "Con impuesto pendiente 174" });
    fireEvent.click(await screen.findByRole("button", { name: "Liquidar ahora ABC123" }));
    expect(await screen.findByText("Liquidación iniciada")).toBeInTheDocument();
    await waitFor(() => expect(pedidos(fetchMock, "placas/resumen")).toHaveLength(2));
  });

  it("«Reprocesar selección» vuelve a pedir el resumen", async () => {
    const fetchMock = simular([[/^POST \/api\/v1\/impuestos\/liquidaciones\/reprocesos/, () => Response.json({ aceptadas: 1, rechazadas: [] })]]);
    render(<GridLiquidaciones puedeCrear={false} bloqueo={null} puedeLiquidar />);
    await screen.findByRole("tab", { name: "Con impuesto pendiente 174" });
    fireEvent.click(await screen.findByRole("checkbox", { name: "Seleccionar ABC123" }));
    fireEvent.click(screen.getByRole("button", { name: "Reprocesar selección" }));
    expect(await screen.findByText("1 placa enviada a reproceso")).toBeInTheDocument();
    await waitFor(() => expect(pedidos(fetchMock, "placas/resumen")).toHaveLength(2));
  });

  it("al cambiar de compañía los indicadores vuelven a «cargando»", async () => {
    let n = 0;
    simular([], () => (n++ === 0 ? Response.json(RESUMEN_BASE) : new Promise<Response>(() => {})));
    const { rerender } = render(<TablaPlacas origen="todas" empresa="e-1" puedeLiquidar={false} />);
    await screen.findByRole("tab", { name: "Con impuesto pendiente 174" });
    rerender(<TablaPlacas origen="todas" empresa="e-2" puedeLiquidar={false} />);
    const lista = screen.getByRole("tablist", { name: "Situación de las placas" });
    expect(lista).toHaveAttribute("aria-busy", "true");
    expect(within(lista).getByRole("tab", { name: "Con impuesto pendiente —" })).toBeInTheDocument();
  });
});

describe("M-4 — tablist con tabpanel y foco itinerante", () => {
  it("la grilla va en un tabpanel etiquetado por la pestaña activa; cada tab lo controla", async () => {
    busqueda = new URLSearchParams("situacion=COACTIVO");
    simular([]);
    render(<GridLiquidaciones puedeCrear={false} bloqueo={null} />);
    const coactivo = await screen.findByRole("tab", { name: "En cobro coactivo 8" });
    // Hay otro tabpanel fuera (pestañas «Tipo de liquidación»): se toma el que controla la tarjeta.
    const panel = document.getElementById(coactivo.getAttribute("aria-controls") ?? "") as HTMLElement;
    expect(panel).toHaveAttribute("role", "tabpanel");
    expect(await within(panel).findByRole("table", { name: "Placas" })).toBeInTheDocument();
    expect(coactivo.id).toBeTruthy();
    expect(panel).toHaveAttribute("aria-labelledby", coactivo.id);
    for (const t of tabsDe()) expect(t).toHaveAttribute("aria-controls", panel.id);
  });

  it("sin pestaña activa el tabpanel se etiqueta con el tablist", async () => {
    simular([]);
    render(<GridLiquidaciones puedeCrear={false} bloqueo={null} />);
    await screen.findByRole("tab", { name: "Con impuesto pendiente 174" });
    const lista = screen.getByRole("tablist", { name: "Situación de las placas" });
    expect(lista.id).toBeTruthy();
    expect(screen.getByRole("tabpanel", { name: "Situación de las placas" })).toHaveAttribute("aria-labelledby", lista.id);
  });

  it("el tabIndex=0 sigue al foco movido con flechas, Inicio y Fin; al salir y volver cae en la activa", async () => {
    busqueda = new URLSearchParams("situacion=AL_DIA");
    simular([]);
    render(<GridLiquidaciones puedeCrear={false} bloqueo={null} />);
    await screen.findByRole("tab", { name: "Al día 2.291" });
    const tabs = tabsDe();
    const indices = () => tabsDe().map((t) => t.getAttribute("tabindex"));
    expect(indices()).toEqual(["-1", "-1", "0", "-1"]);
    act(() => tabs[2].focus());
    fireEvent.keyDown(tabs[2], { key: "ArrowRight" });
    expect(document.activeElement).toBe(tabs[3]);
    expect(indices()).toEqual(["-1", "-1", "-1", "0"]);
    fireEvent.keyDown(tabs[3], { key: "Home" });
    expect(document.activeElement).toBe(tabs[0]);
    expect(indices()).toEqual(["0", "-1", "-1", "-1"]);
    fireEvent.keyDown(tabs[0], { key: "End" });
    expect(indices()).toEqual(["-1", "-1", "-1", "0"]);
    act(() => screen.getByRole("combobox", { name: "Departamento" }).focus());
    expect(indices()).toEqual(["-1", "-1", "0", "-1"]);
  });

  it("sin activa, al salir y volver la parada de Tab es la primera", async () => {
    simular([]);
    render(<GridLiquidaciones puedeCrear={false} bloqueo={null} />);
    await screen.findByRole("tab", { name: "Con impuesto pendiente 174" });
    const tabs = tabsDe();
    act(() => tabs[0].focus());
    fireEvent.keyDown(tabs[0], { key: "ArrowLeft" });
    expect(document.activeElement).toBe(tabs[3]);
    act(() => screen.getByRole("combobox", { name: "Departamento" }).focus());
    expect(tabsDe().map((t) => t.getAttribute("tabindex"))).toEqual(["0", "-1", "-1", "-1"]);
  });

  it("el enlace de servicio público lleva aria-pressed según esté activo", async () => {
    simular([]);
    const { unmount } = render(<GridLiquidaciones puedeCrear={false} bloqueo={null} />);
    expect(await screen.findByRole("button", { name: "1.117 vehículos de servicio público: no pagan este impuesto" })).toHaveAttribute("aria-pressed", "false");
    unmount();
    busqueda = new URLSearchParams("situacion=NO_APLICA");
    render(<GridLiquidaciones puedeCrear={false} bloqueo={null} />);
    expect(await screen.findByRole("button", { name: "Ver los particulares" })).toHaveAttribute("aria-pressed", "true");
  });
});

describe("M-7 — casillas de reproceso en SIN_COBERTURA y NO_APLICA", () => {
  it("quedan deshabilitadas con el motivo en el nombre accesible; las demás se pueden marcar", async () => {
    simular([], undefined, [
      fila("AAA111", { situacion: "SIN_COBERTURA", situacionTotal: null }),
      fila("BBB222", { situacion: "NO_APLICA", situacionTotal: null }),
      fila("CCC333", { situacion: "SIN_INFORMACION", situacionTotal: null }),
    ]);
    render(<GridLiquidaciones puedeCrear={false} bloqueo={null} puedeLiquidar />);
    await screen.findByRole("table", { name: "Placas" });
    expect(screen.getByRole("checkbox", { name: "No se puede reprocesar AAA111: Departamento sin consulta automática" })).toBeDisabled();
    expect(screen.getByRole("checkbox", { name: "No se puede reprocesar BBB222: Servicio público: no aplica" })).toBeDisabled();
    expect(screen.queryByRole("checkbox", { name: "Seleccionar AAA111" })).toBeNull();
    const ccc = screen.getByRole("checkbox", { name: "Seleccionar CCC333" });
    expect(ccc).toBeEnabled();
    fireEvent.click(ccc);
    expect(screen.getByRole("button", { name: "Reprocesar selección" })).toBeEnabled();
  });
});
