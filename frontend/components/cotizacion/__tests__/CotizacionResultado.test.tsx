// HU #15307 — presentación compartida de la cotización (spec-ui-f5-cotizacion §3).
// Uso de ejemplo: <CotizacionResultado resultado={cotizacion} contexto="tramite" nivelTitulo={4} />
import { act, render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { ResultadoCotizacion } from "@/lib/api/tramites-cotizacion";
import { CotizacionResultado } from "../CotizacionResultado";
import { cotizacion, rubro, simulacion } from "./servidor-cotizacion";

vi.setConfig({ testTimeout: 15_000 });

const REJILLA = "Tarifas por trámite y clase; se puede desplazar";
const limpio = (el: Element | null) => el?.textContent?.replace(/\s/g, " ") ?? "";
type Extra = Partial<Omit<Parameters<typeof CotizacionResultado>[0], "resultado">>;
const elemento = (resultado: ResultadoCotizacion, extra: Extra = {}) => (
  <CotizacionResultado resultado={resultado} contexto="tramite" nivelTitulo={4} {...extra} />
);
const pintar = (over: Partial<ResultadoCotizacion> = {}, extra: Extra = {}) =>
  render(elemento({ ...cotizacion(), ...over }, extra));
const pantalla = () => limpio(document.body);
const grupo = (name: string | RegExp) => screen.getByRole("region", { name });
const fila = (nombre: string) => screen.getByText(nombre).closest("li")!;
const boton = (name: string) => screen.getByRole("button", { name });
const rejilla = () => screen.getByRole("region", { name: REJILLA });
const selector = () => screen.getByLabelText<HTMLSelectElement>("Clase de vehículo");
const vistaMovil = () => selector().closest<HTMLElement>("[class*='lg:hidden']")!;
const con = (concept: string, over: Parameters<typeof rubro>[1]) => ({
  lines: cotizacion().lines.map((l) => (l.concept === concept ? rubro(concept, over) : l)),
});
const falta = (concept: string, reasonCode: string | null = null) =>
  con(concept, { status: "unavailable", amountCop: null, reasonCode });

describe("Rubros y total", () => {
  it("muestra los dos grupos con los cinco rubros en orden y su fuente (A-1, A-4)", () => {
    pintar();
    const RUBRO = /^(Organismo de tránsito|Retención en la fuente \(1 %\)|Servicio FLIT|Renovación del SOAT|Comparendos)$/;
    const nombres = (region: HTMLElement) => within(region).getAllByText(RUBRO).map(limpio);
    expect(nombres(grupo("Costo del trámite"))).toEqual([
      "Organismo de tránsito",
      "Retención en la fuente (1 %)",
      "Servicio FLIT",
    ]);
    expect(nombres(grupo("Para poder hacer el trámite"))).toEqual(["Renovación del SOAT", "Comparendos"]);
    for (const [nombre, fuente] of [
      ["Organismo de tránsito", "Tarifario del organismo"],
      ["Retención en la fuente (1 %)", "Fasecolda y valor de venta"],
      ["Renovación del SOAT", "Tabla SOAT"],
      ["Comparendos", "Consulta de comparendos"],
    ]) {
      expect(limpio(fila(nombre))).toContain(`Fuente: ${fuente}`);
    }
  });

  it("el total es el del servidor aunque los rubros no sumen eso, y sale una vez (A-1)", () => {
    pintar();
    expect(limpio(grupo("Total estimado"))).toContain("$ 777.777");
    expect(screen.getAllByText("Total estimado")).toHaveLength(1);
    expect(pantalla()).not.toContain("$ 550.000");
  });

  it("un cero calculado se lee $ 0; no aplica se lee con su motivo (A-2)", () => {
    pintar();
    expect(within(grupo("Costo del trámite")).getAllByRole("listitem").some((li) => limpio(li).includes("$ 0"))).toBe(true);
    expect(limpio(fila("Renovación del SOAT"))).toContain("No aplica");
    expect(limpio(fila("Renovación del SOAT"))).toContain("El SOAT está vigente.");
  });

  it("no disponible lleva motivo, sale en «No incluye» y nunca como cero (A-3)", () => {
    pintar(falta("organism", "clase_sin_mapeo"));
    const organismo = limpio(fila("Organismo de tránsito"));
    expect(organismo).toContain("No disponible");
    expect(organismo).toContain("La clase del vehículo no tiene equivalencia en las tarifas.");
    expect(organismo).not.toContain("$ 0");
    expect(limpio(grupo("Total estimado"))).toContain(
      "No incluye: Organismo de tránsito. Falta el valor de ese rubro.",
    );
  });

  it("con varios que faltan, los nombra a todos (A-3)", () => {
    pintar({
      lines: [
        rubro("organism"),
        rubro("retention", { status: "unavailable", amountCop: null, reasonCode: "avaluo_no_disponible" }),
        rubro("soat", { status: "unavailable", amountCop: null, reasonCode: "soat_sin_vigencia" }),
      ],
    });
    expect(limpio(grupo("Total estimado"))).toContain(
      "No incluye: Retención en la fuente (1 %), Renovación del SOAT. Falta el valor de esos rubros.",
    );
  });

  it("un código desconocido no se muestra (A-2)", () => {
    pintar(falta("retention", "codigo_nuevo_del_servidor"));
    expect(limpio(fila("Retención en la fuente (1 %)"))).toContain("No disponible");
    expect(pantalla()).not.toContain("codigo_nuevo");
  });

  it("un rubro calculado sin importe o con un estado desconocido se lee No disponible, no vacío ni cero", () => {
    pintar({
      lines: [
        rubro("organism"),
        rubro("retention", { amountCop: null }),
        rubro("flit_service", { status: "estado_nuevo" as never, amountCop: 5 }),
      ],
    });
    expect(limpio(fila("Retención en la fuente (1 %)"))).toContain("No disponible");
    expect(limpio(grupo("Total estimado"))).toContain("No incluye: Retención en la fuente (1 %), Servicio FLIT.");
  });

  it("sin nada calculado, el total no es cero (A-3)", () => {
    pintar({
      totalCop: 0,
      lines: cotizacion().lines.map((l) => ({ ...l, status: "unavailable" as const, amountCop: null })),
    });
    const total = limpio(grupo("Total estimado"));
    expect(total).toContain("No disponible");
    expect(total).toContain("No se pudo calcular ningún valor.");
    expect(total).not.toContain("$");
  });

  it("un rubro nuevo usa el rótulo recibido", () => {
    pintar({ lines: [rubro("organism"), rubro("otro", { label: "Rubro nuevo" })] });
    expect(screen.getByText("Rubro nuevo")).toBeInTheDocument();
  });

  it("muestra el aviso del rubro como texto", () => {
    pintar(con("organism", { warning: "Esta tarifa está marcada para revisar." }));
    expect(limpio(fila("Organismo de tránsito"))).toContain("Esta tarifa está marcada para revisar.");
  });

  it("el desglose del organismo se abre y dice qué concepto no tiene valor", async () => {
    pintar();
    expect(screen.queryByText("Derechos RUNT")).toBeNull();
    await userEvent.click(boton("Ver desglose"));
    expect(boton("Ocultar desglose")).toHaveAttribute("aria-expanded", "true");
    expect(limpio(fila("Derechos RUNT"))).toContain("$ 50.000");
    expect(limpio(fila("Especie venal"))).toContain("Sin valor");
  });

  it("con un solo concepto no hay desglose", () => {
    pintar({ organismBreakdown: [{ concept: "Derechos", amountCop: 1 }] });
    expect(screen.queryByRole("button", { name: "Ver desglose" })).toBeNull();
  });

  it.each([3, 4, 5] as const)("los títulos usan el nivel %i", (nivelTitulo) => {
    pintar({}, { nivelTitulo });
    expect(new Set(screen.getAllByRole("heading").map((h) => h.tagName))).toEqual(new Set([`H${nivelTitulo}`]));
  });
});

describe("Avisos", () => {
  const IMPUESTO =
    "Este organismo cobra impuesto / semaforización. Según las vigencias de impuesto pendientes, el total puede ser mayor. Se recomienda estar al día para garantizar la totalidad.";

  it("el de impuesto sale solo con la marca y no cambia el total (A-9)", () => {
    const { rerender } = pintar();
    expect(pantalla()).not.toContain("semaforización");
    rerender(elemento(cotizacion({ taxOrSemaforizacionNotice: true })));
    expect(limpio(grupo("Total estimado"))).toContain(IMPUESTO);
    expect(limpio(grupo("Total estimado"))).toContain("$ 777.777");
  });

  it("el de comparendos y el de venta menor salen solo cuando corresponden (A-10, #15309)", () => {
    const { rerender } = pintar();
    expect(pantalla()).not.toContain("El trámite no procede");
    expect(pantalla()).not.toContain("menor al avalúo");
    rerender(elemento(cotizacion({ hasFines: true, saleBelowAppraisal: true })));
    expect(pantalla()).toContain("Hay comparendos pendientes. El trámite no procede hasta pagarlos.");
    expect(pantalla()).toContain("El valor de venta es menor al avalúo sugerido (Fasecolda).");
  });

  it("son contenido, no interrupciones: ninguno se anuncia como alerta (A-36)", () => {
    pintar({ hasFines: true, saleBelowAppraisal: true, taxOrSemaforizacionNotice: true });
    expect(screen.queryByRole("alert")).toBeNull();
  });
});

describe("Conciliación (A-13)", () => {
  const vigente = {
    id: "r1",
    invoiceAmountCop: 260_000,
    quotedOrganismAmountCop: 250_000,
    differenceCop: 10_000,
    reconciledAt: "2026-03-10T15:00:00Z",
    isComparable: true,
  };

  it("sin conciliar es una estimación", () => {
    pintar();
    expect(limpio(grupo("Total estimado"))).toContain("Estimación hasta conciliar.");
    expect(pantalla()).not.toContain("Factura");
  });

  it.each([
    [10_000, "+$ 10.000"],
    [-5_000, "−$ 5.000"],
    [0, "$ 0"],
  ])("comparable con diferencia %i", (differenceCop, texto) => {
    pintar({ reconciliation: { ...vigente, differenceCop } });
    expect(limpio(fila("Organismo de tránsito"))).toContain(`Factura $ 260.000. Diferencia ${texto}.`);
    const total = limpio(grupo("Total estimado"));
    expect(total).toContain("La conciliación cubre lo que cobra el organismo, no el total.");
    expect(total).toContain("$ 777.777");
    expect(total).not.toContain("Estimación hasta conciliar.");
  });

  it("no comparable: sin diferencia", () => {
    pintar({ reconciliation: { ...vigente, isComparable: false } });
    expect(limpio(grupo("Total estimado"))).toContain(
      "Estimación hasta conciliar. La última conciliación corresponde a una cotización anterior.",
    );
    expect(pantalla()).not.toContain("Diferencia");
  });

  it("en la simulación no hay línea de conciliación", () => {
    render(elemento(simulacion(), { contexto: "simulacion", nivelTitulo: 3 }));
    expect(pantalla()).not.toMatch(/concilia/i);
  });
});

describe("Comparendos", () => {
  const REPETIDOS =
    "Un mismo comparendo puede aparecer en varias consultas. En el total se cuenta una sola vez.";
  const encontrados = {
    hasFines: true,
    finesSources: [
      { kind: "vehicle" as const, status: "answered" as const, reasonCode: null, count: 2, amountCop: 700_000 },
      { kind: "buyer" as const, status: "answered" as const, reasonCode: null, count: 1, amountCop: 90_000 },
      { kind: "seller" as const, status: "answered" as const, reasonCode: null, count: 0, amountCop: 0 },
    ],
    fines: [
      { number: "NUM-1", amountCop: 300_000, sourceKind: "vehicle" as const },
      { number: null, amountCop: 400_000, sourceKind: "vehicle" as const },
      { number: "NUM-3", amountCop: 90_000, sourceKind: "buyer" as const },
    ],
  };

  it("resume cada fuente con lo que informa el servidor", () => {
    pintar(encontrados);
    const texto = limpio(fila("Comparendos"));
    expect(texto).toContain("Vehículo: 2 comparendos por $ 700.000");
    expect(texto).toContain("Comprador: 1 comparendo por $ 90.000");
    expect(texto).toContain("Vendedor: sin comparendos");
  });

  it("con `comprador` cambia solo el rótulo de esa persona (#15311 D-6)", () => {
    pintar(encontrados, { comprador: "Propietario" });
    const texto = limpio(fila("Comparendos"));
    expect(texto).toContain("Propietario: 1 comparendo por $ 90.000");
    expect(texto).toContain("Vehículo: 2 comparendos por $ 700.000");
    expect(texto).toContain("Vendedor: sin comparendos");
    expect(texto).not.toContain("Comprador");
  });

  it("los números no están en el DOM hasta desplegarlos (A-11)", async () => {
    pintar(encontrados);
    expect(document.body.innerHTML).not.toContain("NUM-1");
    await userEvent.click(boton("Ver números de comparendo"));
    expect(limpio(fila("NUM-1"))).toBe("NUM-1 · $ 300.000");
    expect(limpio(fila("Sin número"))).toBe("Sin número · $ 400.000");
    await userEvent.click(boton("Ocultar números de comparendo"));
    expect(document.body.innerHTML).not.toContain("NUM-1");
  });

  it("con otra cotización, los números vuelven a estar cerrados", async () => {
    const { rerender } = pintar(encontrados);
    await userEvent.click(boton("Ver números de comparendo"));
    rerender(elemento(cotizacion({ ...encontrados, quotedAt: "2026-04-01T10:00:00Z" })));
    expect(document.body.innerHTML).not.toContain("NUM-1");
  });

  it("sin la lista de comparendos funciona y no hay botón (A-11, CG-4)", () => {
    const { hasFines, finesSources } = encontrados;
    render(elemento(simulacion({ hasFines, finesSources }), { contexto: "simulacion", nivelTitulo: 3 }));
    expect(limpio(fila("Comparendos"))).toContain("Vehículo: 2 comparendos por $ 700.000");
    expect(screen.queryByRole("button", { name: /números de comparendo/ })).toBeNull();
  });

  it("una fuente que falló, no aplica o no se consultó nunca dice «sin comparendos»", () => {
    const sin = { reasonCode: null, count: null, amountCop: null };
    pintar({
      finesSources: [
        { kind: "vehicle", status: "failed", ...sin },
        { kind: "buyer", status: "not_requested", ...sin },
        { kind: "seller", status: "not_applicable", ...sin },
      ],
    });
    const texto = limpio(fila("Comparendos"));
    expect(texto).toContain("Vehículo: no se pudo consultar");
    expect(texto).toContain("Comprador: no se indicó su documento");
    expect(texto).toContain("Vendedor: no aplica");
    expect(texto).not.toContain("sin comparendos");
  });

  it("un comparendo sin valor no se lee como cero ni como un total completo", async () => {
    pintar({
      ...falta("fines", "comparendo_sin_valor"),
      hasFines: true,
      finesSources: [
        { kind: "vehicle", status: "answered", reasonCode: null, count: 2, amountCop: null },
        { kind: "buyer", status: "answered", reasonCode: null, count: 1, amountCop: null },
      ],
      fines: [
        { number: "NUM-1", amountCop: 300_000, sourceKind: "vehicle" },
        { number: "NUM-2", amountCop: null, sourceKind: "vehicle" },
      ],
    });
    const texto = limpio(fila("Comparendos"));
    expect(texto).toContain("Vehículo: 2 comparendos; hay valores sin informar");
    expect(texto).toContain("Comprador: 1 comparendo sin valor informado");
    expect(texto).toContain("Estos comparendos no se sumaron al total.");
    await userEvent.click(boton("Ver números de comparendo"));
    expect(limpio(fila("NUM-2"))).toBe("NUM-2 · Valor sin informar");
  });

  it("si el rubro sí sumó, no dice que quedaron fuera", () => {
    pintar({ ...encontrados, ...con("fines", { amountCop: 790_000 }) });
    expect(pantalla()).not.toContain("no se sumaron");
    expect(pantalla()).not.toContain(REPETIDOS);
  });

  it("si las fuentes suman más que el rubro o falta un valor, aclara que cada comparendo cuenta una vez", () => {
    const { rerender } = pintar({ ...encontrados, ...con("fines", { amountCop: 700_000 }) });
    expect(limpio(fila("Comparendos"))).toContain(REPETIDOS);
    const sinValor = encontrados.finesSources.map((f) => (f.kind === "buyer" ? { ...f, amountCop: null } : f));
    rerender(elemento(cotizacion({ ...encontrados, finesSources: sinValor, ...con("fines", { amountCop: 790_000 }) })));
    expect(limpio(fila("Comparendos"))).toContain(REPETIDOS);
    rerender(elemento(cotizacion({ ...encontrados, ...falta("fines", "comparendo_sin_valor") })));
    expect(pantalla()).toContain("Estos comparendos no se sumaron al total.");
    expect(pantalla()).not.toContain(REPETIDOS);
  });

  it("si la fuente avisa que hay comparendos sin decir cuántos, no lo da por no consultado", () => {
    pintar({
      ...falta("fines", "comparendo_sin_valor"),
      hasFines: true,
      finesSources: [{ kind: "vehicle", status: "answered", reasonCode: null, count: null, amountCop: null }],
      fines: [],
    });
    expect(limpio(fila("Comparendos"))).toContain("Vehículo: hay comparendos, sin cantidad ni valor informados");
  });

  it("una consulta de prueba se nombra así, en la fuente y en cualquier rubro", () => {
    pintar({
      ...falta("organism", "consulta_simulada"),
      finesSources: [{ kind: "vehicle", status: "failed", reasonCode: "consulta_simulada", count: null, amountCop: null }],
    });
    expect(limpio(fila("Organismo de tránsito"))).toContain("La consulta es de prueba y no se usa para cotizar.");
    expect(limpio(fila("Comparendos"))).toContain("Vehículo: la consulta es de prueba y no se usa para cotizar");
  });
});

describe("Vehículo y fecha", () => {
  const dato = (termino: string) => limpio(screen.getByText(termino).parentElement);

  it("muestra clases, organismo, año, valores y fecha en hora de Colombia", () => {
    pintar();
    expect(dato("Clase en el RUNT")).toContain("AUTOMOVIL");
    expect(dato("Clase para tarifas")).toContain("Carro");
    expect(dato("Organismo")).toContain("Tránsito de Prueba");
    expect(dato("Año de tarifas")).toContain("2026");
    expect(dato("Venta usada")).toContain("$ 30.000.000");
    expect(dato("Avalúo Fasecolda")).toContain("$ 28.000.000");
    expect(dato("Cotizado el")).toContain("05/03/2026 10:30");
  });

  it("lo que falta se dice (A-5)", () => {
    pintar({
      ...falta("retention", "avaluo_no_disponible"),
      runtClass: null,
      canonicalClass: null,
      transitOffice: null,
      tariffYear: null,
      saleCop: null,
      appraisalCop: null,
    });
    expect(dato("Clase en el RUNT")).toContain("Sin dato");
    expect(dato("Clase para tarifas")).toContain("Sin equivalencia");
    expect(dato("Organismo")).toContain("Sin identificar");
    expect(dato("Año de tarifas")).toContain("Sin dato");
    expect(dato("Avalúo Fasecolda")).toContain("Sin dato");
  });

  it("venta y avalúo no salen si la retención no aplica y no hay valor", () => {
    pintar({
      ...con("retention", { status: "not_applicable", amountCop: null, reasonCode: "no_es_traspaso" }),
      saleCop: null,
      appraisalCop: null,
    });
    expect(screen.queryByText("Venta usada")).toBeNull();
    expect(screen.queryByText("Avalúo Fasecolda")).toBeNull();
  });

  it("la simulación dice cuándo se simuló", () => {
    render(elemento(simulacion(), { contexto: "simulacion", nivelTitulo: 3 }));
    expect(dato("Simulado el")).toContain("05/03/2026 10:30");
    expect(screen.queryByText("Cotizado el")).toBeNull();
  });
});

describe("Matriz de tarifas", () => {
  it("la tabla tiene encabezados, un título con organismo y año y una sola celda usada (A-6)", () => {
    pintar();
    expect(grupo("Tarifas de Tránsito de Prueba · 2026")).toBeInTheDocument();
    const tabla = within(rejilla()).getByRole("table");
    expect(within(tabla).getAllByRole("columnheader").map(limpio)).toEqual(["Trámite", "Carro", "Moto"]);
    expect(within(tabla).getAllByRole("rowheader").map(limpio)).toEqual(["Traspaso", "Matrícula inicial"]);
    const usada = within(tabla).getByText("Usada").closest("td")!;
    expect(limpio(usada)).toContain("$ 250.000");
    expect(usada.className).toMatch(/bg-/);
    expect(limpio(within(tabla).getAllByRole("cell").at(-1)!)).toContain("Sin tarifa");
    expect(rejilla()).toHaveAttribute("tabindex", "0");
  });

  it("si llegaran dos celdas usadas, solo marca una (A-6)", () => {
    const matrix = structuredClone(cotizacion().matrix!);
    matrix.rows[1].cells[0].used = true;
    pintar({ matrix });
    expect(within(rejilla()).getAllByText("Usada")).toHaveLength(1);
  });

  it.each([
    [{ matrix: null }, "No hay tarifas de Tránsito de Prueba para 2026."],
    [{ matrix: null, transitOffice: null }, "No se identificó el organismo, así que no hay tarifas para mostrar."],
    [{ matrix: null, tariffYear: null }, "No hay tarifas de Tránsito de Prueba para mostrar."],
  ])("sin matriz explica por qué (A-7) %#", (over, texto) => {
    pintar(over);
    expect(pantalla()).toContain(texto);
    expect(screen.queryByRole("table")).toBeNull();
  });

  const sinUsada = () => {
    const matrix = structuredClone(cotizacion().matrix!);
    matrix.rows[0].cells[0].used = false;
    return matrix;
  };

  it("sin celda usada lo dice (A-7)", () => {
    const { rerender } = pintar();
    const TEXTO = "Ninguna de estas tarifas se usó en la cotización.";
    expect(pantalla()).not.toContain(TEXTO);
    rerender(elemento(cotizacion({ matrix: sinUsada() })));
    expect(pantalla()).toContain(TEXTO);
    expect(screen.queryByText("Usada")).toBeNull();
  });

  it("solo una vista se ve en cada ancho (A-8)", () => {
    pintar();
    expect(rejilla().closest("[class*='max-lg:hidden']")).not.toBeNull();
    expect(within(vistaMovil()).queryByRole("table")).toBeNull();
  });

  it("en móvil empieza en la clase cotizada con la fila del trámite primero (A-8)", async () => {
    pintar();
    expect([...selector().options].map(limpio)).toEqual(["Carro (la de este vehículo)", "Moto"]);
    expect(selector()).toHaveValue("c1");
    const movil = within(vistaMovil());
    expect(limpio(vistaMovil())).toContain("Traspaso");
    expect(limpio(vistaMovil())).toContain("$ 250.000");
    expect(movil.getByText("Usada")).toBeInTheDocument();
    expect(movil.queryByText("Matrícula inicial")).toBeNull();

    await userEvent.click(movil.getByRole("button", { name: "Ver los demás trámites (1)" }));
    expect(limpio(movil.getByText("Matrícula inicial").closest("li"))).toContain("$ 410.000");

    await userEvent.selectOptions(selector(), "c2");
    expect(limpio(vistaMovil())).toContain("$ 120.000");
    expect(movil.queryByText("Usada")).toBeNull();
    expect(limpio(movil.getByText("Matrícula inicial").closest("li"))).toContain("Sin tarifa");
  });

  it("otra cotización vuelve a la clase de su vehículo", async () => {
    const { rerender } = pintar();
    await userEvent.selectOptions(selector(), "c2");
    rerender(elemento(cotizacion({ quotedAt: "2026-04-01T10:00:00Z" })));
    expect(selector()).toHaveValue("c1");
  });

  it("en móvil, sin celda usada, la fila sale del tipo de trámite; si no se conoce, la lista va abierta", () => {
    const { rerender } = pintar({ matrix: sinUsada() }, { procedureTypeId: "t2" });
    expect(boton("Ver los demás trámites (1)")).toBeInTheDocument();
    expect(limpio(vistaMovil())).toContain("Matrícula inicial");
    rerender(elemento(cotizacion({ matrix: sinUsada() })));
    expect(screen.queryByRole("button", { name: /demás trámites/ })).toBeNull();
    expect(within(vistaMovil()).getAllByRole("listitem")).toHaveLength(2);
  });

  it("si la clase cotizada no está en la matriz, empieza en la primera", () => {
    pintar({ canonicalClass: null, matrix: sinUsada() });
    expect(selector()).toHaveValue("c1");
    expect(pantalla()).not.toContain("la de este vehículo");
  });

  describe("al mostrarse", () => {
    afterEach(() => vi.unstubAllGlobals());
    it("lleva la celda usada a la vista dentro de su contenedor, sin mover el foco", () => {
      let avisar = () => {};
      vi.stubGlobal(
        "ResizeObserver",
        class {
          constructor(cb: () => void) {
            avisar = cb;
          }
          observe() {}
          unobserve() {}
          disconnect() {}
        },
      );
      const medida = (el: Element, valores: Record<string, number>) =>
        Object.entries(valores).forEach(([k, value]) => Object.defineProperty(el, k, { configurable: true, value }));
      pintar();
      const caja = rejilla();
      const usada = within(caja).getByText("Usada").closest("td")!;
      const esquina = within(caja).getAllByRole("columnheader")[0];
      medida(usada, { offsetLeft: 1000, offsetTop: 600, offsetWidth: 100, offsetHeight: 40 });
      medida(esquina, { offsetWidth: 200, offsetHeight: 40 });
      act(() => avisar());
      expect(caja.scrollLeft).toBe(0);
      medida(caja, { clientWidth: 700, clientHeight: 400 });
      act(() => avisar());
      expect(caja.scrollLeft).toBe(600);
      expect(caja.scrollTop).toBe(400);
      expect(document.body).toHaveFocus();
    });
  });
});

describe("Otros cobros informados", () => {
  const cobro = { concept: "Cobro", applies: "SI", proceduresText: null, valueType: "FIJO", amountCop: null, rate: null } as const;

  it("sin cobros no hay bloque", () => {
    pintar();
    expect(pantalla()).not.toContain("Otros cobros");
  });

  it("dice que no suman aun plegado (A-12)", () => {
    pintar({ additionalCharges: [{ ...cobro, concept: "Derechos municipales" }] });
    expect(limpio(grupo("Otros cobros del organismo"))).toContain(
      "Otros cobros informados por el organismo. No se suman al total.",
    );
    expect(screen.queryByText("Derechos municipales")).toBeNull();
    expect(boton("Ver cobros (1)")).toHaveAttribute("aria-expanded", "false");
  });

  it.each([
    [{ applies: "NO_APLICA", amountCop: 5 }, "No aplica"],
    [{ amountCop: 12_000 }, "$ 12.000"],
    [{ valueType: "POR_ANIO", amountCop: 12_000 }, "$ 12.000 por año"],
    [{ valueType: "PORCENTAJE_AVALUO", rate: 0.015 }, "1,5 % del avalúo"],
    [{ valueType: "SEGUN_LIQUIDACION" }, "Según liquidación"],
    [{}, "Valor por confirmar"],
    [{ valueType: "PORCENTAJE_AVALUO" }, "Valor por confirmar"],
    [{ applies: "POR_CONFIRMAR", amountCop: 12_000 }, "$ 12.000Por confirmar si aplica"],
    [{ applies: "POR_CONFIRMAR" }, "Por confirmar si aplica"],
  ] as const)("valor de %o", async (over, texto) => {
    pintar({ additionalCharges: [{ ...cobro, ...over }] });
    await userEvent.click(boton("Ver cobros (1)"));
    expect(limpio(fila("Cobro"))).toBe(`Cobro${texto}`);
  });

  it("los textos del tarifario se pintan como texto (A-14, SG-18)", async () => {
    const malo = '<img src="x" onerror="alert(1)">';
    pintar({
      additionalCharges: [{ ...cobro, concept: malo, proceduresText: `Solo ${malo}` }],
      organismBreakdown: [
        { concept: malo, amountCop: 1 },
        { concept: "b", amountCop: 1 },
      ],
      ...con("organism", { warning: malo }),
    });
    await userEvent.click(boton("Ver cobros (1)"));
    await userEvent.click(boton("Ver desglose"));
    expect(screen.getAllByText(malo)).toHaveLength(3);
    expect(screen.getByText(`Solo ${malo}`)).toBeInTheDocument();
    expect(document.querySelector("img[onerror]")).toBeNull();
  });
});

it("no ofrece campos para escribir valores (A-29)", () => {
  pintar({ hasFines: true });
  expect(document.querySelectorAll("input, textarea, [contenteditable]")).toHaveLength(0);
});
