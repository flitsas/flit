import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, within } from "@testing-library/react";
import { GridLiquidaciones } from "@/components/liquidaciones/GridLiquidaciones";
import { fetchPorRuta, resumen } from "./fixtures";

// Uso de ejemplo: /liquidaciones (pestaña TODAS por defecto) y /liquidaciones?tipo=INDIVIDUAL (POR PLACA). C2: una fila
// por placa con su última ejecución (D9); POR PLACA pide origen=express; MASIVAS sigue listando lotes. B7: «Liquidar
// ahora» en cada fila. C4: «Capa · Error» con el texto amigable. B5: «Reprocesar selección» con el endpoint unificado.

const push = vi.fn();
const replace = vi.fn();
let busqueda = new URLSearchParams();
vi.mock("next/navigation", () => ({
  usePathname: () => "/liquidaciones",
  useRouter: () => ({ replace, push, refresh: vi.fn() }),
  useSearchParams: () => busqueda,
}));

const PLACAS = /^GET \/api\/v1\/impuestos\/liquidaciones\/placas(\?|$)/;
const LIQUIDACIONES = /^GET \/api\/v1\/impuestos\/liquidaciones\?/;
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
    campoFaltante: null,
    total: 884000,
    ejecuciones: 1,
    departamento: { codigo: "05", nombre: "Antioquia" },
    liquidacionId: "L1",
    itemId: `I-${placa}`,
    ...parcial,
  };
}

const pagina = (items: unknown[]) => ({ items, total: items.length, page: 1, pageSize: 20 });
const VEINTE = [
  ...Array.from({ length: 18 }, (_, i) => fila(`LOT${String(i).padStart(3, "0")}`)),
  fila("ABC123", { origen: "AMBOS", ejecuciones: 2 }),
  fila("XYZ789", { origen: "EXPRESS" }),
];

function montar(reglas: Parameters<typeof fetchPorRuta>[0], props: Partial<Parameters<typeof GridLiquidaciones>[0]> = {}) {
  // 1.6.0: la grilla de placas pide también el resumen de indicadores; aquí responde vacío para no tocar estas pruebas.
  const fetchMock = fetchPorRuta([...reglas, [RESUMEN, () => Response.json({})]]);
  vi.stubGlobal("fetch", fetchMock);
  render(<GridLiquidaciones puedeCrear={false} bloqueo={null} {...props} />);
  return fetchMock;
}

beforeEach(() => {
  push.mockReset();
  replace.mockReset();
  busqueda = new URLSearchParams();
});
afterEach(() => vi.unstubAllGlobals());

describe("C2 — TODAS y POR PLACA por placa", () => {
  it("TODAS muestra 20 filas, una por placa, y ninguna fila de lote", async () => {
    const fetchMock = montar([[PLACAS, () => Response.json(pagina(VEINTE))]]);
    const tabla = await screen.findByRole("table", { name: "Placas" });
    expect(screen.getByRole("tab", { name: "Todas" })).toHaveAttribute("aria-selected", "true");
    expect(within(tabla).getAllByRole("row").slice(1)).toHaveLength(20);
    expect(screen.queryByText(/Masivo, 18 placas/)).toBeNull();
    for (const t of ["Placa", "Origen", "Última ejecución", "Estado", "Capa · Error", "Total", "Ejecuciones", "Acciones"])
      expect(within(tabla).getByRole("columnheader", { name: t })).toBeInTheDocument();
    const url = new URL(String(fetchMock.mock.calls[0][0]), "http://app");
    expect(url.pathname).toBe("/api/v1/impuestos/liquidaciones/placas");
    expect(url.searchParams.has("origen")).toBe(false);
    expect(fetchMock.mock.calls.some(([u]) => LIQUIDACIONES.test(`GET ${new URL(String(u), "http://app").pathname}?`))).toBe(false);
  });

  it("una placa por lote y por express: una sola fila con «Lote y express» y «2 ejecuciones»", async () => {
    montar([[PLACAS, () => Response.json(pagina(VEINTE))]]);
    const tabla = await screen.findByRole("table", { name: "Placas" });
    const abc = within(tabla).getAllByRole("row").filter((r) => within(r).queryByText("ABC123"));
    expect(abc).toHaveLength(1);
    expect(within(abc[0]).getByText("Lote y express")).toBeInTheDocument();
    expect(within(abc[0]).getByText("2 ejecuciones")).toBeInTheDocument();
    expect(within(abc[0]).getByRole("link", { name: "ABC123" })).toHaveAttribute("href", "/liquidaciones/placas/ABC123");
  });

  it("POR PLACA pide origen=express y solo muestra las placas express", async () => {
    busqueda = new URLSearchParams("tipo=INDIVIDUAL");
    const fetchMock = montar([[PLACAS, () => Response.json(pagina([fila("XYZ789", { origen: "EXPRESS" })]))]]);
    const tabla = await screen.findByRole("table", { name: "Placas" });
    expect(screen.getByRole("tab", { name: "Por placa" })).toHaveAttribute("aria-selected", "true");
    expect(within(tabla).getByText("XYZ789")).toBeInTheDocument();
    expect(within(tabla).queryByText("ABC123")).toBeNull();
    expect(new URL(String(fetchMock.mock.calls[0][0]), "http://app").searchParams.get("origen")).toBe("express");
  });

  it("MASIVAS no cambia: lista los lotes", async () => {
    busqueda = new URLSearchParams("tipo=MASIVA");
    montar([[LIQUIDACIONES, () => Response.json({ items: [resumen()], total: 1, page: 1, pageSize: 10 })]]);
    expect(await screen.findByRole("table", { name: "Liquidaciones" })).toBeInTheDocument();
  });

  it("vacío: «Aún no hay placas liquidadas»; error: Reintentar vuelve a pedir", async () => {
    let n = 0;
    montar([[PLACAS, () => (n++ === 0 ? Response.json({}, { status: 500 }) : Response.json(pagina([])))]]);
    fireEvent.click(await screen.findByRole("button", { name: "Reintentar" }));
    expect(await screen.findByText("Aún no hay placas liquidadas")).toBeInTheDocument();
  });
});

describe("contrato 1.4.0 — filtros y paginación de /liquidaciones/placas", () => {
  it("pageSize de la URL mayor que 100 se pide como 100 (el contrato responde 400 por encima)", async () => {
    busqueda = new URLSearchParams("pageSize=500");
    const fetchMock = montar([[PLACAS, () => Response.json(pagina([fila("ABC123")]))]]);
    await screen.findByRole("table", { name: "Placas" });
    expect(new URL(String(fetchMock.mock.calls[0][0]), "http://app").searchParams.get("pageSize")).toBe("100");
  });

  it("400 FILTRO_INVALIDO: «Un filtro no es válido.» con Reintentar", async () => {
    montar([[PLACAS, () => Response.json({ code: "FILTRO_INVALIDO" }, { status: 400 })]]);
    expect(await screen.findByText("Un filtro no es válido.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Reintentar" })).toBeInTheDocument();
  });

  it("placa omitida por la regla del mismo día: la celda «Capa · Error» lleva el literal del motivo", async () => {
    montar([
      [
        PLACAS,
        () =>
          Response.json(
            pagina([fila("ABC123", { estado: "OMITIDA", resultadoStatus: null, total: null, mensajeAmigable: "Omitida: esta placa ya se consultó hoy y no tiene obligación en el departamento" })]),
          ),
      ],
    ]);
    const tabla = await screen.findByRole("table", { name: "Placas" });
    const r = within(tabla).getAllByRole("row")[1];
    expect(within(r).getByText("Omitida: esta placa ya se consultó hoy y no tiene obligación en el departamento")).toBeInTheDocument();
  });
});

describe("C4 — capa y error en el grid", () => {
  it("falla de RUNT: «RUNT» y «Falta el documento del propietario en el RUNT»", async () => {
    montar([
      [PLACAS, () => Response.json(pagina([fila("ABC123", { estado: "DATOS_INCOMPLETOS", resultadoStatus: null, capa: "RUNT", campoFaltante: "documentNumber", total: null })]))],
    ]);
    const tabla = await screen.findByRole("table", { name: "Placas" });
    const r = within(tabla).getAllByRole("row")[1];
    expect(within(r).getByText("RUNT")).toBeInTheDocument();
    expect(within(r).getByText("Falta el documento del propietario en el RUNT")).toBeInTheDocument();
  });
});

describe("B7/B5 — Liquidar ahora y Reprocesar selección en las filas", () => {
  it("«Liquidar ahora» en la fila: «Liquidación iniciada»", async () => {
    const fetchMock = montar(
      [
        [PLACAS, () => Response.json(pagina([fila("ABC123")]))],
        [/^POST \/api\/v1\/impuestos\/liquidaciones\/placas\/ABC123\/liquidar/, () => Response.json({ liquidacionId: "L2", itemId: "I2" }, { status: 201 })],
      ],
      { puedeLiquidar: true },
    );
    fireEvent.click(await screen.findByRole("button", { name: "Liquidar ahora ABC123" }));
    expect(await screen.findByText("Liquidación iniciada")).toBeInTheDocument();
    expect(fetchMock.mock.calls.some(([u, i]) => (i as RequestInit | undefined)?.method === "POST" && String(u).includes("/placas/ABC123/liquidar"))).toBe(true);
  });

  it("reproceso de 3 placas (1 exitosa, 2 con error): «3 placas enviadas a reproceso» y ninguna rechazada", async () => {
    let cuerpo: unknown = null;
    montar(
      [
        [PLACAS, () => Response.json(pagina([fila("AAA111"), fila("BBB222", { estado: "ERROR" }), fila("CCC333", { estado: "ERROR" })]))],
        [
          /^POST \/api\/v1\/impuestos\/liquidaciones\/reprocesos/,
          (_u, init) => {
            cuerpo = JSON.parse(String(init?.body));
            return Response.json({ aceptadas: 3, rechazadas: [] });
          },
        ],
      ],
      { puedeLiquidar: true },
    );
    await screen.findByRole("table", { name: "Placas" });
    for (const p of ["AAA111", "BBB222", "CCC333"]) fireEvent.click(screen.getByRole("checkbox", { name: `Seleccionar ${p}` }));
    fireEvent.click(screen.getByRole("button", { name: "Reprocesar selección" }));
    expect(await screen.findByText("3 placas enviadas a reproceso")).toBeInTheDocument();
    expect(cuerpo).toEqual({ placas: ["AAA111", "BBB222", "CCC333"] });
  });

  it("tope por petición: 400 REPROCESO_TOPE → «Puedes reprocesar hasta 5.000 placas por vez.»", async () => {
    montar(
      [
        [PLACAS, () => Response.json(pagina([fila("AAA111")]))],
        [/^POST \/api\/v1\/impuestos\/liquidaciones\/reprocesos/, () => Response.json({ code: "REPROCESO_TOPE" }, { status: 400 })],
      ],
      { puedeLiquidar: true },
    );
    await screen.findByRole("table", { name: "Placas" });
    fireEvent.click(screen.getByRole("checkbox", { name: "Seleccionar AAA111" }));
    fireEvent.click(screen.getByRole("button", { name: "Reprocesar selección" }));
    expect(await screen.findByText("Puedes reprocesar hasta 5.000 placas por vez.")).toBeInTheDocument();
  });

  it("rechazadas por placa con la etiqueta del motivo del contrato", async () => {
    montar(
      [
        [PLACAS, () => Response.json(pagina([fila("AAA111"), fila("BBB222", { estado: "ENVIADO" })]))],
        [/^POST \/api\/v1\/impuestos\/liquidaciones\/reprocesos/, () => Response.json({ aceptadas: 1, rechazadas: [{ placa: "BBB222", motivo: "EN_CURSO" }] })],
      ],
      { puedeLiquidar: true },
    );
    await screen.findByRole("table", { name: "Placas" });
    for (const p of ["AAA111", "BBB222"]) fireEvent.click(screen.getByRole("checkbox", { name: `Seleccionar ${p}` }));
    fireEvent.click(screen.getByRole("button", { name: "Reprocesar selección" }));
    expect(await screen.findByText("1 placa enviada a reproceso · 1 rechazada — BBB222: La placa tiene una liquidación en curso.")).toBeInTheDocument();
  });

  it("sin permiso de liquidar no hay «Liquidar ahora», ni casillas ni «Reprocesar selección»", async () => {
    montar([[PLACAS, () => Response.json(pagina([fila("ABC123")]))]], { puedeLiquidar: false });
    await screen.findByRole("table", { name: "Placas" });
    expect(screen.queryByRole("button", { name: /Liquidar ahora/ })).toBeNull();
    expect(screen.queryByRole("checkbox")).toBeNull();
    expect(screen.queryByRole("button", { name: "Reprocesar selección" })).toBeNull();
  });
});

describe("C2 — la vista vieja redirige", () => {
  it("/liquidaciones/placas lleva a Liquidaciones › TODAS conservando la compañía", async () => {
    const { destinoPlacasVieja } = await import("@/lib/flota/rutas");
    expect(destinoPlacasVieja(new URLSearchParams("empresa=e-9"))).toBe("/liquidaciones?empresa=e-9");
    expect(destinoPlacasVieja(new URLSearchParams("origen=express"))).toBe("/liquidaciones?tipo=INDIVIDUAL");
    expect(destinoPlacasVieja(new URLSearchParams())).toBe("/liquidaciones");
  });
});
