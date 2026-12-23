import { describe, expect, it } from "vitest";
import { hojasDp } from "@/components/reportes/dp/excelDp";
import type { ReporteDp } from "@/components/reportes/dp/tipos";
import { hojasDpGerente, hojasGestionGerente, hojasResumenGerente, hojasVehiculos, parte } from "@/components/reportes/gerente/excelGerente";
import { hojasGestion } from "@/components/reportes/gestion/excelGestion";
import type { RespuestaGestion } from "@/components/reportes/gestion/tipos";
import type { CarteraGerente, DpGerente, FichaPlaca, Hallazgo, MesInfraccion, OperacionGerente } from "@/lib/gerente";
import type { XlsxSheet } from "@/lib/xlsx";

// Epic #14971, HU #14990: las hojas nuevas del Excel de Reportes salen de lo ya cargado en la pantalla.
// Uso de ejemplo: hojasResumenGerente({ hallazgos, cartera, serie }) → { hojas: [«Lo que hay que saber», …], notas: [...] }.
const hoja = (hojas: XlsxSheet[], nombre: string) => {
  const h = hojas.find((x) => x.name === nombre);
  if (!h) throw new Error(`falta la hoja ${nombre}; hay: ${hojas.map((x) => x.name).join(", ")}`);
  return h;
};
const listo = <T,>(datos: T) => ({ estado: "ready" as const, datos });

const bandeja = (query: Record<string, string>) => ({ destino: "bandeja", ruta: "/bandeja", query });
const hallazgos: Hallazgo[] = [
  { tipo: "cobroCoactivo", gravedad: "alerta", cifra: 137, unidad: "cantidad", titulo: "comparendos están en cobro coactivo", detalle: "$ 126 M con riesgo de embargo.", valor: 126e6, enlace: bandeja({ cobroCoactivo: "true" }) },
  { tipo: "tendencia", gravedad: "alerta", cifra: 24, unidad: "porcentaje", titulo: "más infracciones en noviembre", detalle: "812 frente a un promedio de 655.", valor: null, enlace: null },
];
const cartera: CarteraGerente = {
  pendientes: 5975,
  vehiculos: 4542,
  camara: { cantidad: 4243, valor: 3e9, porcentaje: 0.71, enlace: null },
  evitables: { cantidad: 826, valor: 788e6, porcentaje: 0.138, enlace: null },
  coactivo: { cantidad: 137, valor: 126e6, porcentaje: null, enlace: null },
  promedioPorVehiculo: 880_000,
  datosAl: null,
};

describe("Excel del Resumen (HU #14990)", () => {
  it("AC1: «Lo que hay que saber» en el orden de la API, «Cartera» a hoy y la serie con el mes en curso marcado", () => {
    const meses = [
      { periodo: "2026-11", cantidad: 812, valor: 1e8 },
      { periodo: "2026-12", cantidad: 50, valor: 1e7 },
    ];
    const r = hojasResumenGerente({ hallazgos: listo(hallazgos), cartera: listo(cartera), serie: listo(meses) }, "2026-12-11");
    const h = hoja(r.hojas, "Lo que hay que saber");
    expect(h.rows.map((f) => f[0])).toEqual(["Cobro coactivo", "Tendencia"]);
    expect(h.rows[1]).toEqual(["Tendencia", "Alerta", 24, "Porcentaje", "más infracciones en noviembre", "812 frente a un promedio de 655.", null]);
    const c = hoja(r.hojas, "Cartera");
    expect(c.rows.find((f) => f[0] === "Detectados por cámara")).toEqual(["Detectados por cámara", 4243, 3e9, 71]);
    // El coactivo cuenta también lo pagado: sin porcentaje, como en la pantalla.
    expect(c.rows.find((f) => f[0] === "En cobro coactivo")).toEqual(["En cobro coactivo", 137, 126e6, null]);
    const s = hoja(r.hojas, "Serie por fecha de infracción");
    expect(s.rows.map((f) => f[0])).toEqual(["nov 26", "dic 26 (en curso)"]);
    expect(r.notas).toContain("«Cartera»: a hoy (no depende del periodo).");
    expect(r.notas.some((n) => n.startsWith("«Serie por fecha de infracción»: los 12 meses"))).toBe(true);
  });

  it("AC5: lo que no cargó no sale y «Notas» lo dice; la serie sin abrir tampoco se pide", () => {
    const r = hojasResumenGerente({ hallazgos: { estado: "error" }, cartera: listo(cartera), serie: parte<MesInfraccion[]>({ estado: "ready", datos: null }, false) });
    expect(r.hojas.map((x) => x.name)).toEqual(["Cartera"]);
    expect(r.notas).toContain("No se incluyó la hoja «Lo que hay que saber»: no cargó en la pantalla.");
    expect(r.notas).toContain("No se incluyó la hoja «Serie por fecha de infracción»: no se abrió en la pantalla.");
  });

  it("parte() traduce el estado de la carga", () => {
    expect(parte({ estado: "ready", datos: 1 })).toEqual({ estado: "ready", datos: 1 });
    expect(parte({ estado: "error", datos: null })).toEqual({ estado: "error" });
    expect(parte({ estado: "loading", datos: null })).toEqual({ estado: "loading" });
    expect(parte({ estado: "ready", datos: 1 }, false)).toEqual({ estado: "sin-abrir" });
  });
});

const operacionGerente: OperacionGerente = {
  infraccionesCostosas: [
    { codigo: "C29", descripcion: "Velocidad", cantidad: 3414, valor: 2.1e9 },
    { codigo: "D02", descripcion: "Sin SOAT", cantidad: 434, valor: 542.8e6 },
  ],
  concentracionValor: 0.31,
  sinNotificacion: { cantidad: 891, valor: 656.2e6 },
  horaDia: { celdas: Array.from({ length: 7 }, (_, d) => Array.from({ length: 8 }, (_, f) => d * 8 + f)), sinHora: 312 },
};

describe("Excel de Gestión (HU #14990)", () => {
  it("AC2: infracciones más costosas, sin notificación y hora × día (7 × 8 más «sin hora»), con su base", () => {
    const r = hojasGestionGerente(listo(operacionGerente), false);
    expect(hoja(r.hojas, "Infracciones más costosas").rows).toEqual([
      ["C29", "Velocidad", 3414, 2.1e9],
      ["D02", "Sin SOAT", 434, 542.8e6],
    ]);
    expect(hoja(r.hojas, "Infracciones más costosas").notes).toContain("El 10 % de los vehículos suma el 31 % de la deuda.");
    expect(hoja(r.hojas, "Sin fecha de notificación").rows).toEqual([["Pendientes sin fecha de notificación", 891, 656.2e6]]);
    const hd = hoja(r.hojas, "Hora y día");
    expect(hd.rows).toHaveLength(7);
    expect(hd.columns).toHaveLength(9);
    expect(hd.rows[4]).toEqual(["Viernes", 32, 33, 34, 35, 36, 37, 38, 39]);
    expect(hd.notes).toEqual(["312 comparendos sin hora registrada no entran en la tabla."]);
    expect(r.notas).toEqual(["«Infracciones más costosas», «Sin fecha de notificación» y «Hora y día»: lo pendiente a hoy."]);
    expect(hojasGestionGerente(listo(operacionGerente), true).notas[0]).toMatch(/lo pendiente impuesto en el periodo\.$/);
  });

  it("AC5: si lo nuevo falló, ninguna de sus hojas sale y «Notas» lo dice", () => {
    const r = hojasGestionGerente({ estado: "error" }, false);
    expect(r.hojas).toEqual([]);
    expect(r.notas).toHaveLength(3);
    expect(r.notas[0]).toBe("No se incluyó la hoja «Infracciones más costosas»: no cargó en la pantalla.");
  });

  it("AC2: el calendario legal lleva la columna de valor (solo con pesos)", () => {
    const g = (conValores: boolean): RespuestaGestion =>
      ({
        alcance: { empresa: null, nit: null, desde: null, hasta: null },
        gestion: {
          conPeriodo: false,
          topOrganismos: [],
          operacion: {
            hoy: "2026-12-11",
            conValores,
            resumen: { pendientes: 0, valorPendiente: null, vehiculos: 0, nuevos30: 0, resueltos30: 0 },
            gestion: { pasos: [], tasaExito: null },
            vehiculos: { conTresOMas: 0, concentracionDiezPorCiento: null, top: [] },
            infracciones: [],
            evitables: { soat: { cantidad: 0, valor: null }, tecnicoMecanica: { cantidad: 0, valor: null } },
            calendario: [{ periodo: "2026-12", caducan: 36, prescriben: 6, valor: conValores ? 26e6 : null }],
            antiguedad: [],
            dpPorOrganismo: [],
          },
        },
      }) as RespuestaGestion;
    const conPesos = hoja(hojasGestion(g(true), ""), "Calendario legal");
    expect(conPesos.columns.map((c) => c.header)).toEqual(["Mes", "Caducan", "Prescriben", "Valor"]);
    expect(conPesos.rows).toEqual([["dic 26", 36, 6, 26e6]]);
    expect(hoja(hojasGestion(g(false), ""), "Calendario legal").columns).toHaveLength(3);
  });
});

const dpGerente: DpGerente = {
  respondidos: 29,
  aTiempo: 12,
  porOrganismo: [{ clave: "o1", respondidos: 11, aTiempo: 5 }],
  tipologias: [{ codigo: "DCI", nombre: "Caducidad", enviados: 12, valor: 7.4e6, favorables: 9, desfavorables: 3, tasaExito: 0.75 }],
  edad: { promedioDias: 334.6, tramos: [{ tramo: "Menos de 6 meses", cantidad: 4 }] },
};

describe("Excel de Derechos de petición (HU #14990)", () => {
  it("AC3: tipologías con la nota del cohorte, edad al radicar y «En término» por organismo", () => {
    const r = hojasDpGerente(listo(dpGerente));
    const t = hoja(r.hojas, "Tipologías alegadas");
    expect(t.rows).toEqual([["DCI", "Caducidad", 12, 7.4e6, 9, 3, 75]]);
    expect(t.notes).toEqual(["Cohorte: los derechos de petición radicados en el periodo, con sus respuestas."]);
    expect(hoja(r.hojas, "Edad al radicar").rows).toEqual([
      ["Promedio (días desde la infracción)", 335],
      ["Menos de 6 meses", 4],
    ]);
    expect(r.notas).toContain("Respondidos en término en el periodo: 12 de 29.");
    const dp = {
      tasaExito: 0.5, ahorro: 0, favorables: 1, desfavorables: 1, sinRespuesta: 0, enviados: 2,
      porOrganismo: [
        { clave: "o1", nombre: "Bogotá", enviados: 14, favorables: 7, desfavorables: 4, sinRespuesta: 3, diasPromedio: 19, tasaExito: 0.64 },
        { clave: "o2", nombre: "Cali", enviados: 1, favorables: 0, desfavorables: 0, sinRespuesta: 1, diasPromedio: null, tasaExito: null },
      ],
      porInfraccion: [], cruce: [], positivos: [], totalPositivos: 0, acumulado: [], vencidos: [], totalVencidos: 0, consolidado: null,
    } as unknown as ReporteDp;
    const termino = new Map(dpGerente.porOrganismo.map((x) => [x.clave, x]));
    const po = hoja(hojasDp(dp, termino), "Por organismo");
    expect(po.columns.slice(-2).map((c) => c.header)).toEqual(["Respondidos en término", "Respondidos"]);
    expect(po.rows[0].slice(-2)).toEqual([5, 11]);
    expect(po.rows[1].slice(-2)).toEqual([null, null]);
    // Sin lo nuevo, la hoja queda como antes (con las cartas de DP 2.0 al final).
    expect(hoja(hojasDp(dp), "Por organismo").columns.map((c) => c.header).slice(-2)).toEqual(["Días hasta la respuesta", "Cartas"]);
  });

  it("AC5: si lo nuevo falló, «Notas» lo dice", () => {
    const r = hojasDpGerente({ estado: "error" });
    expect(r.hojas).toEqual([]);
    expect(r.notas.join(" ")).toMatch(/«Tipologías alegadas»: no cargó.+«Edad al radicar»: no cargó.+«En término»/);
  });
});

const ficha: FichaPlaca = {
  placa: "GZL987",
  pendientes: { cantidad: 33, valor: 31.5e6 },
  resueltos: 6,
  conDp: 4,
  favorables: 2,
  coactivo: { cantidad: 3, valor: 2.8e6 },
  organismos: 2,
  primera: "2024-02-03",
  ultima: "2026-11-21",
  comparendos: [{ id: "c1", numero: "11001000000053578888", organismo: "Bogotá D.C.", codigo: "C29", fechaImposicion: "2026-11-21", estadoLegal: "Vencido", tieneDp: false, activo: true, valor: 633_105 }],
  pagina: 1,
  total: 39,
};

describe("Excel de Vehículos (HU #14990)", () => {
  const placas = { placas: [{ placa: "GZL987", cantidad: 33, organismos: 2, valor: 31.5e6 }], total: 45, pagina: 1 };
  const conductores = {
    sinConductor: 1204,
    conductores: [{ ref: "3f2c1a9e-0b7d-4c55-9e21-7a0d5b6c8e11", tipoDocumento: "CC", documentoEnmascarado: "···4521", nombreCorto: "Juan P. R.", cantidad: 7, valor: 4.2e6, codigoFrecuente: "C29" }],
  };

  it("AC4: «Placas» (la página cargada), «Conductores» con el documento ENMASCARADO y la ficha abierta", () => {
    const r = hojasVehiculos({ placas: listo(placas), conductores: listo(conductores), ficha: listo(ficha) }, false);
    expect(r.hojas.map((h) => h.name)).toEqual(["Placas", "Conductores", "Ficha GZL987"]);
    expect(hoja(r.hojas, "Placas").rows).toEqual([["GZL987", 33, 2, 31.5e6]]);
    expect(hoja(r.hojas, "Placas").notes).toEqual(["Página 1 de 3 (45 placas en total), ordenadas por valor pendiente."]);
    const c = hoja(r.hojas, "Conductores");
    expect(c.rows).toEqual([["CC ···4521", "Juan P. R.", 7, 4.2e6, "C29"]]);
    // Nada del conductor sale completo: ni el id de referencia ni otro documento.
    expect(JSON.stringify(c)).not.toMatch(/3f2c1a9e/);
    const f = hoja(r.hojas, "Ficha GZL987");
    expect(f.rows[0]).toEqual(["11001000000053578888", "Bogotá D.C.", "C29", { year: 2026, month: 11, day: 21 }, "Vencido", "No", 633_105]);
    expect(r.notas).toContain("«Placas»: lo pendiente a hoy; la página que se veía en la pantalla.");
    expect(r.notas).toContain("«Conductores»: del periodo (los comparendos impuestos en él), con el documento enmascarado.");
  });

  it("AC4: con «todas las empresas» la hoja de placas dice la empresa; sin ficha abierta no hay hoja ni nota de ficha", () => {
    const r = hojasVehiculos(
      { placas: listo({ ...placas, placas: [{ ...placas.placas[0], empresaId: "e1", empresa: "Renting" }] }), conductores: { estado: "sin-abrir" }, ficha: { estado: "sin-abrir" } },
      false,
    );
    expect(hoja(r.hojas, "Placas").columns.map((c) => c.header)).toEqual(["Placa", "Empresa", "Pendientes", "Organismos", "Valor"]);
    expect(hoja(r.hojas, "Placas").rows[0][1]).toBe("Renting");
    expect(r.hojas.map((h) => h.name)).toEqual(["Placas"]);
    expect(r.notas.some((n) => n.includes("Ficha"))).toBe(false);
  });

  it("el nombre de la hoja de la ficha no pasa de 31 caracteres (límite de Excel)", () => {
    const r = hojasVehiculos({ placas: { estado: "error" }, conductores: { estado: "error" }, ficha: listo({ ...ficha, placa: "X".repeat(40) }) }, false);
    expect(r.hojas[0].name.length).toBeLessThanOrEqual(31);
    expect(r.notas).toContain("No se incluyó la hoja «Placas»: no cargó en la pantalla.");
  });
});
