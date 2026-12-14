import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { GridLiquidaciones } from "@/components/liquidaciones/GridLiquidaciones";
import { formatoMonto } from "@/lib/liquidaciones/formato";
import { fetchPorRuta } from "./fixtures";

// Uso de ejemplo: /liquidaciones?situacion=CON_DEUDA&departamento=25. Contrato impuestos.v1 1.6.0: indicadores que
// filtran la grilla (GET /liquidaciones/placas/resumen), enlace de servicio público (NO_APLICA), selector de departamento
// y columna «Situación» por placa. Datos con placeholders (Ley 1581).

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

function montar(
  { filas = [fila("ABC123")], resumen = () => Response.json(RESUMEN_BASE) }: { filas?: unknown[]; resumen?: () => Response | Promise<Response> } = {},
  props: Partial<Parameters<typeof GridLiquidaciones>[0]> = {},
) {
  const fetchMock = fetchPorRuta([
    [RESUMEN, resumen],
    [PLACAS, () => Response.json(pagina(filas))],
  ]);
  vi.stubGlobal("fetch", fetchMock);
  render(<GridLiquidaciones puedeCrear={false} bloqueo={null} {...props} />);
  return fetchMock;
}

const pedidos = (fetchMock: ReturnType<typeof fetchPorRuta>, ruta: string) =>
  fetchMock.mock.calls.map(([u]) => new URL(String(u), "http://app")).filter((u) => u.pathname === `/api/v1/impuestos/liquidaciones/${ruta}`);

const ultimaUrl = () => String(replace.mock.calls.at(-1)?.[0]);

beforeEach(() => {
  replace.mockReset();
  busqueda = new URLSearchParams();
});
afterEach(() => vi.unstubAllGlobals());

describe("indicadores que filtran la grilla", () => {
  it("cuatro tarjetas en un tablist, con cifra y nota; ninguna seleccionada sin ?situacion", async () => {
    montar();
    const lista = await screen.findByRole("tablist", { name: "Situación de las placas" });
    const deuda = await within(lista).findByRole("tab", { name: "Con impuesto pendiente 174" });
    expect(deuda).toHaveAccessibleDescription(`${formatoMonto(346149333)} por pagar; 121 sin valor confirmado`);
    expect(within(lista).getByRole("tab", { name: "En cobro coactivo 8" })).toHaveAccessibleDescription("Con proceso fiscal o de cobro coactivo abierto");
    expect(within(lista).getByRole("tab", { name: "Al día 2.291" })).toHaveAccessibleDescription("Además, 3 placas sin obligación en el departamento");
    expect(within(lista).getByRole("tab", { name: "Sin información 373" })).toHaveAccessibleDescription("Sin consulta exitosa todavía");
    expect(within(lista).getAllByRole("tab")).toHaveLength(4);
    for (const t of within(lista).getAllByRole("tab")) expect(t).toHaveAttribute("aria-selected", "false");
  });

  it("sin deuda: «Ninguna placa debe»", async () => {
    montar({ resumen: () => Response.json({ ...RESUMEN_BASE, conDeuda: { placas: 0, total: 0, sinValor: 0 } }) });
    expect(await screen.findByRole("tab", { name: "Con impuesto pendiente 0" })).toHaveAccessibleDescription("Ninguna placa debe");
  });

  it("clic en una tarjeta pone ?situacion y vuelve a la página 1", async () => {
    busqueda = new URLSearchParams("page=3");
    montar();
    fireEvent.click(await screen.findByRole("tab", { name: "En cobro coactivo 8" }));
    expect(ultimaUrl()).toBe("/liquidaciones?situacion=COACTIVO");
  });

  it("la activa lleva aria-selected, viaja al listado y otro clic la quita", async () => {
    busqueda = new URLSearchParams("situacion=CON_DEUDA");
    const fetchMock = montar();
    const deuda = await screen.findByRole("tab", { name: "Con impuesto pendiente 174" });
    expect(deuda).toHaveAttribute("aria-selected", "true");
    await screen.findByRole("table", { name: "Placas" });
    expect(pedidos(fetchMock, "placas")[0].searchParams.get("situacion")).toBe("CON_DEUDA");
    fireEvent.click(deuda);
    expect(ultimaUrl()).toBe("/liquidaciones");
  });

  it("teclado: flechas mueven el foco entre tarjetas y solo una es parada de Tab", async () => {
    montar();
    const deuda = await screen.findByRole("tab", { name: "Con impuesto pendiente 174" });
    const tabs = screen.getAllByRole("tab").filter((t) => t.closest("[aria-label='Situación de las placas']"));
    expect(tabs.map((t) => t.getAttribute("tabindex"))).toEqual(["0", "-1", "-1", "-1"]);
    deuda.focus();
    fireEvent.keyDown(deuda, { key: "ArrowRight" });
    expect(document.activeElement).toBe(tabs[1]);
    fireEvent.keyDown(tabs[1], { key: "End" });
    expect(document.activeElement).toBe(tabs[3]);
    fireEvent.keyDown(tabs[3], { key: "ArrowRight" });
    expect(document.activeElement).toBe(tabs[0]);
  });

  it("servicio público: enlace que alterna situacion=NO_APLICA y vuelve con «Ver los particulares»", async () => {
    montar();
    fireEvent.click(await screen.findByRole("button", { name: "1.117 vehículos de servicio público: no pagan este impuesto" }));
    expect(ultimaUrl()).toBe("/liquidaciones?situacion=NO_APLICA");
  });

  it("con NO_APLICA activo: ninguna tarjeta seleccionada y «Ver los particulares» quita el filtro", async () => {
    busqueda = new URLSearchParams("situacion=NO_APLICA");
    montar();
    fireEvent.click(await screen.findByRole("button", { name: "Ver los particulares" }));
    expect(ultimaUrl()).toBe("/liquidaciones");
    for (const t of screen.getAllByRole("tab").filter((x) => x.closest("[aria-label='Situación de las placas']"))) expect(t).toHaveAttribute("aria-selected", "false");
  });

  it("sin placas de servicio público ni sin obligación: no hay enlace ni nota en «Al día»", async () => {
    montar({ resumen: () => Response.json({ ...RESUMEN_BASE, noAplica: { placas: 0 }, sinObligacion: { placas: 0 } }) });
    const alDia = await screen.findByRole("tab", { name: "Al día 2.291" });
    expect(alDia).not.toHaveAccessibleDescription();
    expect(screen.queryByRole("button", { name: /servicio público/ })).toBeNull();
  });

  it("cargando: el tablist está ocupado y las cifras dicen «—»", async () => {
    montar({ resumen: () => new Promise<Response>(() => {}) });
    const lista = await screen.findByRole("tablist", { name: "Situación de las placas" });
    expect(lista).toHaveAttribute("aria-busy", "true");
    expect(within(lista).getByRole("tab", { name: "Con impuesto pendiente —" })).toBeInTheDocument();
  });

  it("si el resumen falla, la grilla sigue y «Reintentar los indicadores» vuelve a pedirlo", async () => {
    let n = 0;
    const fetchMock = montar({ resumen: () => (n++ === 0 ? Response.json({}, { status: 500 }) : Response.json(RESUMEN_BASE)) });
    expect(await screen.findByText("No se pudieron cargar los indicadores")).toBeInTheDocument();
    expect(await screen.findByRole("table", { name: "Placas" })).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Reintentar los indicadores" }));
    expect(await screen.findByRole("tab", { name: "Con impuesto pendiente 174" })).toBeInTheDocument();
    expect(pedidos(fetchMock, "placas/resumen")).toHaveLength(2);
    expect(pedidos(fetchMock, "placas")).toHaveLength(1);
  });

  it("el resumen lleva origen=express en POR PLACA y el departamento vigente", async () => {
    busqueda = new URLSearchParams("tipo=INDIVIDUAL&departamento=25");
    const fetchMock = montar();
    await screen.findByRole("tab", { name: "Con impuesto pendiente 174" });
    const r = pedidos(fetchMock, "placas/resumen")[0];
    expect([r.searchParams.get("origen"), r.searchParams.get("departamento")]).toEqual(["express", "25"]);
  });
});

describe("selector de departamento", () => {
  it("«Todos» y «Nombre (N)» en formato título; elegir uno pone ?departamento y el listado lo pide", async () => {
    montar();
    const selector = await screen.findByRole("combobox", { name: "Departamento" });
    await within(selector).findByRole("option", { name: "Cundinamarca (1.756)" });
    expect(within(selector).getAllByRole("option").map((o) => o.textContent)).toEqual(["Todos", "Cundinamarca (1.756)", "Bogotá D.C. (12)"]);
    fireEvent.change(selector, { target: { value: "25" } });
    expect(ultimaUrl()).toBe("/liquidaciones?departamento=25");
  });

  it("?departamento de la URL va al listado; «Limpiar filtros» quita situación y departamento", async () => {
    busqueda = new URLSearchParams("situacion=COACTIVO&departamento=25");
    const fetchMock = montar({ filas: [] });
    fireEvent.click(await screen.findByRole("button", { name: "Limpiar filtros" }));
    expect(pedidos(fetchMock, "placas")[0].searchParams.get("departamento")).toBe("25");
    expect(ultimaUrl()).toBe("/liquidaciones");
  });
});

describe("columna «Situación»", () => {
  it("va después de «Placa» y no quita las columnas existentes", async () => {
    montar();
    const tabla = await screen.findByRole("table", { name: "Placas" });
    expect(within(tabla).getAllByRole("columnheader").map((h) => h.textContent)).toEqual([
      "Placa",
      "Situación",
      "Origen",
      "Última ejecución",
      "Estado",
      "Capa · Error",
      "Total",
      "Ejecuciones",
      "Acciones",
    ]);
  });

  it("chip por situación y nota de la última fallida", async () => {
    montar({
      filas: [
        fila("AAA111"),
        fila("BBB222", { situacion: "CON_DEUDA", situacionTotal: null }),
        fila("CCC333", { situacion: "COACTIVO", situacionTotal: 50000 }),
        fila("DDD444", { situacion: "AL_DIA", situacionTotal: 0, ultimaFallida: true }),
        fila("EEE555", { situacion: "EN_CURSO", situacionTotal: null }),
      ],
    });
    const tabla = await screen.findByRole("table", { name: "Placas" });
    const celda = (placa: string) => within(within(tabla).getAllByRole("row").find((r) => within(r).queryByText(placa))!).getByText((_, el) => el?.getAttribute("data-label") === "Situación");
    // toHaveTextContent normaliza el espacio duro del formato de moneda; la expectativa también.
    const monto = (v: number) => formatoMonto(v).replace(/\u00a0/g, " ");
    expect(celda("AAA111")).toHaveTextContent(`Debe ${monto(884000)}`);
    expect(celda("BBB222")).toHaveTextContent("Debe · valor por confirmar");
    expect(celda("CCC333")).toHaveTextContent(`Cobro coactivo · ${monto(50000)}`);
    expect(celda("DDD444")).toHaveTextContent("Al díaNo se pudo actualizar la última vez");
    expect(celda("EEE555")).toHaveTextContent("Consultando");
  });

  it("SIN_COBERTURA y NO_APLICA no muestran «Liquidar ahora»; las demás sí", async () => {
    montar(
      {
        filas: [
          fila("AAA111", { situacion: "SIN_COBERTURA", situacionTotal: null }),
          fila("BBB222", { situacion: "NO_APLICA", situacionTotal: null }),
          fila("CCC333", { situacion: "SIN_INFORMACION", situacionTotal: null }),
        ],
      },
      { puedeLiquidar: true },
    );
    await screen.findByRole("table", { name: "Placas" });
    expect(screen.getByText("Departamento sin consulta automática")).toBeInTheDocument();
    expect(screen.getByText("Servicio público: no aplica")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Liquidar ahora AAA111" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Liquidar ahora BBB222" })).toBeNull();
    expect(screen.getByRole("button", { name: "Liquidar ahora CCC333" })).toBeInTheDocument();
  });

  it("backend viejo sin situación: celda sin chip y la fila no se rompe", async () => {
    montar({ filas: [fila("ABC123", { situacion: undefined, situacionTotal: undefined, ultimaFallida: undefined })] }, { puedeLiquidar: true });
    const tabla = await screen.findByRole("table", { name: "Placas" });
    const r = within(tabla).getAllByRole("row")[1];
    expect(within(r).queryByText(/^Debe/)).toBeNull();
    expect(within(r).getByRole("button", { name: "Liquidar ahora ABC123" })).toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole("tab", { name: "Con impuesto pendiente 174" })).toBeInTheDocument());
  });
});
