import { describe, expect, it } from "vitest";
import type { RegistroHistorial } from "@/lib/consulta/tipos";
import type { CupoServicio } from "@/lib/habilitaciones/mi-cupo";
import { diaColombia, moverDia, sumarFilas, tramoMesAnterior, type FilaMes } from "@/lib/inicio/api";
import {
  agruparPorCompania,
  agruparPorServicio,
  companiasSinConsultar,
  construirPendientes,
  consultasPorDia,
  costoPorConsulta,
  diasQueAlcanza,
  fechaCorta,
  textoAlcanza,
  diasQueAlcanzaServicios,
  placasRepetidas,
  tasaExito,
  textoHace,
  textoVariacion,
} from "@/lib/inicio/analisis";

const HOY = "2026-12-21";
const hab = (usado: number, total = 100, extra = {}) => ({
  id: "s",
  nombre: "Servicio",
  total,
  usado,
  ...extra,
});
const cupoSrv = (dias: number, nombre = "Datos elegidos", id = nombre): CupoServicio => ({
  habilitacionId: id,
  servicioCodigo: id,
  servicioNombre: nombre,
  diasParaVencer: dias,
  periodoFin: "2027-01-02T00:00:00Z",
});

describe("Para atender: cupo bajo", () => {
  it("no hay renglones si al cupo le queda más del 20 %", () => {
    expect(construirPendientes({ hoy: HOY, habilitaciones: [hab(79)], puedeVerCupo: true })).toEqual([]);
  });
  it("con 20 % o menos avisa en ámbar y con 5 % o menos en peligro", () => {
    const [a] = construirPendientes({ hoy: HOY, habilitaciones: [hab(80)], puedeVerCupo: true });
    expect(a).toMatchObject({ severidad: "atencion", titulo: "Te quedan 20 consultas del ciclo" });
    const [p] = construirPendientes({ hoy: HOY, habilitaciones: [hab(96)], puedeVerCupo: true });
    expect(p.severidad).toBe("peligro");
    const z = construirPendientes({ hoy: HOY, habilitaciones: [hab(100)], puedeVerCupo: true });
    expect(z.map((x) => x.titulo)).toEqual(["Tu servicio Servicio está agotado", "Se agotó el cupo del ciclo"]);
  });
  it("suma todas las habilitaciones y no ofrece botón a quien no ve el cupo", () => {
    const [r] = construirPendientes({
      hoy: HOY,
      habilitaciones: [hab(45, 50), hab(40, 50)],
      puedeVerCupo: false,
    });
    expect(r.titulo).toBe("Te quedan 15 consultas del ciclo");
    expect(r.accion).toBeNull();
  });
  it("el Super Admin sin compañía elegida ve un renglón por compañía", () => {
    const r = construirPendientes({
      hoy: HOY,
      habilitaciones: [hab(95, 100, { companiaId: "a", cliente: "Andina" }), hab(10, 100, { companiaId: "b", cliente: "Sur" })],
      porCompania: true,
      puedeVerCupo: true,
    });
    expect(r).toHaveLength(1);
    expect(r[0].titulo).toContain("Andina");
  });
});

describe("Para atender: servicio agotado", () => {
  const agotado: CupoServicio = { habilitacionId: "v", servicioCodigo: "v", servicioNombre: "Vehículo por placa y documento (Verifik)", estado: "Agotado", cuposDisponibles: 0, saldo: 0 };
  it("avisa en peligro, con la consecuencia y botón, antes que cualquier ámbar", () => {
    const r = construirPendientes({ hoy: HOY, habilitaciones: [hab(85)], cupoServicios: [cupoSrv(20, "Otro"), agotado], puedeVerCupo: true });
    expect(r[0]).toMatchObject({ severidad: "peligro", titulo: "Tu servicio Vehículo por placa y documento (Verifik) está agotado", detalle: "Las consultas se rechazan hasta que lo recargues." });
    expect(r[0].accion).not.toBeNull();
    expect(r.slice(1).every((x) => x.severidad === "atencion" || x.id !== r[0].id)).toBe(true);
  });
  it("sin Mi cupo (usuario común) lo toma de /servicios y no ofrece botón", () => {
    const r = construirPendientes({ hoy: HOY, habilitaciones: [hab(50, 100), { id: "z", nombre: "Verifik", total: 10, usado: 10 }], puedeVerCupo: false });
    expect(r).toHaveLength(1);
    expect(r[0]).toMatchObject({ titulo: "Tu servicio Verifik está agotado", accion: null });
  });
});

describe("días que alcanza el total", () => {
  it("usa el alcanzaDias del servidor: el menor entre los servicios con cupo", () => {
    const s = (alcanza: number | null, cupos: number): CupoServicio => ({ habilitacionId: "a", servicioCodigo: "a", servicioNombre: "A", alcanzaDias: alcanza, cuposDisponibles: cupos });
    expect(diasQueAlcanzaServicios([s(315, 10), s(63, 5), s(2, 0)])).toBe(63);
    expect(diasQueAlcanzaServicios([s(null, 10)])).toBeNull();
    expect(diasQueAlcanzaServicios([])).toBeNull();
  });
});

describe("Para atender: vencimiento a 30, 15 y 7 días", () => {
  const pend = (dias: number) =>
    construirPendientes({
      hoy: HOY,
      habilitaciones: [],
      cupoServicios: [cupoSrv(dias)],
      puedeVerCupo: true,
    });
  it("avisa a 30, 15 y 7 días y no antes", () => {
    expect(pend(31)).toEqual([]);
    expect(pend(30)[0].severidad).toBe("atencion");
    expect(pend(15)[0].severidad).toBe("atencion");
    expect(pend(8)[0].severidad).toBe("atencion");
    expect(pend(7)[0].severidad).toBe("peligro");
  });
  it("dice el servicio, los días y la fecha", () => {
    const [r] = pend(12);
    expect(r.titulo).toBe("Tu servicio Datos elegidos vence en 12 días");
    expect(r.detalle).toContain("02/01/2027");
    expect(pend(1)[0].titulo).toBe("Tu servicio Datos elegidos vence en 1 día");
    expect(pend(0)[0].titulo).toBe("Tu servicio Datos elegidos vence hoy");
    expect(pend(-3)[0].titulo).toBe("Tu servicio Datos elegidos venció");
  });
  it("calcula los días desde la fecha de fin si el servidor no los manda", () => {
    const s: CupoServicio = {
      habilitacionId: "x",
      servicioCodigo: "x",
      servicioNombre: "X",
      periodoFin: "2026-12-26T00:00:00Z",
    };
    const [r] = construirPendientes({
      hoy: HOY,
      habilitaciones: [],
      cupoServicios: [s],
      puedeVerCupo: true,
    });
    expect(r.titulo).toContain("vence en 5 días");
  });
});

describe("Para atender: orden", () => {
  it("peligro primero y, dentro de cada grupo, lo más urgente", () => {
    const r = construirPendientes({
      hoy: HOY,
      habilitaciones: [hab(85)],
      cupoServicios: [cupoSrv(20, "Lejano"), cupoSrv(3, "Cercano"), cupoSrv(10, "Medio")],
      puedeVerCupo: true,
    });
    expect(r.map((x) => x.titulo)).toEqual(["Tu servicio Cercano vence en 3 días", "Te quedan 15 consultas del ciclo", "Tu servicio Medio vence en 10 días", "Tu servicio Lejano vence en 20 días"]);
  });
});

describe("ritmo y comparación", () => {
  it("días que alcanza el cupo", () => {
    expect(diasQueAlcanza(276, 52, 21)).toBe(111);
    expect(diasQueAlcanza(0, 10, 5)).toBeNull();
    expect(diasQueAlcanza(50, 0, 5)).toBeNull();
  });
  it("variación contra el mes pasado", () => {
    expect(textoVariacion(109, 100)).toBe("9 % más que el mes pasado");
    expect(textoVariacion(80, 100, "consultas")).toBe("20 % menos consultas que el mes pasado");
    expect(textoVariacion(100, 100)).toBe("Igual que el mes pasado");
    expect(textoVariacion(100, 0)).toBeNull();
    expect(textoVariacion(100, null)).toBeNull();
  });
  it("tasa de éxito y costo por consulta", () => {
    expect(tasaExito({ consultas: 200, exitosas: 150 })).toBe(75);
    expect(tasaExito({ consultas: 0, exitosas: 0 })).toBeNull();
    expect(costoPorConsulta({ exitosas: 100, ingreso: 150000 })).toBe(1500);
    expect(costoPorConsulta({ exitosas: 0, ingreso: 0 })).toBeNull();
  });
  it("el tramo del mes pasado llega hasta el mismo día y respeta el largo del mes", () => {
    expect(tramoMesAnterior("2026-12-21")).toEqual({ desde: "2026-11-01", hasta: "2026-11-21" });
    expect(tramoMesAnterior("2026-03-31")).toEqual({ desde: "2026-02-01", hasta: "2026-02-28" });
    expect(tramoMesAnterior("2027-01-05")).toEqual({ desde: "2026-12-01", hasta: "2026-12-05" });
  });
  it("mover días no depende de la zona", () => {
    expect(moverDia("2026-12-01", -1)).toBe("2026-11-30");
    expect(moverDia("2026-12-21", -29)).toBe("2026-11-22");
  });
});

const reg = (id: string, fecha: string, over: Partial<RegistroHistorial> = {}): RegistroHistorial => ({
  id,
  fecha,
  servicioId: "S1",
  servicio: "Servicio 1",
  usuario: "u",
  origen: "web",
  resultado: "Exitosa",
  placa: "ABC123",
  precioCobrado: 1500,
  ...over,
});

describe("Consultas por día", () => {
  it("rellena con ceros los 30 días y separa exitosas de fallidas", () => {
    const puntos = consultasPorDia([reg("1", "2026-12-21T15:00:00Z"), reg("2", "2026-12-21T16:00:00Z", { resultado: "Fallida" }), reg("3", "2026-11-22T15:00:00Z")], HOY, diaColombia);
    expect(puntos).toHaveLength(30);
    expect(puntos[0].dia).toBe("2026-11-22");
    expect(puntos[29]).toMatchObject({ dia: HOY, exitosas: 1, fallidas: 1 });
    expect(puntos[0].exitosas).toBe(1);
    expect(puntos[10]).toMatchObject({ exitosas: 0, fallidas: 0 });
  });
});

describe("Placas repetidas", () => {
  it("cuenta la misma placa y servicio dentro de 24 h y suma lo pagado", () => {
    const r = placasRepetidas([
      reg("1", "2026-12-20T10:00:00Z"),
      reg("2", "2026-12-20T20:00:00Z"), // repetida (10 h)
      reg("3", "2026-12-20T21:00:00Z", { placa: "abc123" }), // repetida (minúsculas)
      reg("4", "2026-12-23T10:00:00Z"), // 61 h después: no
    ]);
    expect(r).toEqual({ cantidad: 2, pagado: 3000 });
  });
  it("otro servicio, fallidas y sin placa no cuentan", () => {
    const r = placasRepetidas([
      reg("1", "2026-12-20T10:00:00Z"),
      reg("2", "2026-12-20T11:00:00Z", { servicioId: "S2" }),
      reg("3", "2026-12-20T12:00:00Z", { resultado: "Fallida" }),
      reg("4", "2026-12-20T13:00:00Z", { placa: undefined }),
    ]);
    expect(r.cantidad).toBe(0);
  });
  it("devuelve solo números: nunca las placas", () => {
    const r = placasRepetidas([reg("1", "2026-12-20T10:00:00Z", { placa: "ZZZ999" }), reg("2", "2026-12-20T11:00:00Z", { placa: "ZZZ999" })]);
    expect(Object.keys(r).sort()).toEqual(["cantidad", "pagado"]);
    expect(JSON.stringify(r)).not.toContain("ZZZ999");
  });
});

const fila = (tenantId: string, servicio: string, consultas: number, ingreso: number, costo: number | null): FilaMes => ({
  tenantId,
  cliente: tenantId.toUpperCase(),
  servicio,
  consultas,
  exitosas: consultas,
  fallidas: 0,
  ingreso,
  costo,
  margen: costo === null ? null : ingreso - costo,
});

describe("Agrupaciones del reporte", () => {
  const filas = [fila("a", "S1", 10, 1000, 400), fila("a", "S2", 5, 800, 300), fila("b", "S1", 20, 2000, 900)];
  it("por servicio usa el nombre de la habilitación y suma costo y margen", () => {
    const r = agruparPorServicio(filas, new Map([["S1", "Datos elegidos"]]));
    expect(r[0]).toMatchObject({
      nombre: "Datos elegidos",
      consultas: 30,
      ingreso: 3000,
      costo: 1300,
      margen: 1700,
    });
    expect(r[1].nombre).toBe("S2");
  });
  it("por compañía ordena por ingreso", () => {
    expect(agruparPorCompania(filas).map((c) => [c.id, c.ingreso])).toEqual([
      ["b", 2000],
      ["a", 1800],
    ]);
  });
  it("el cliente no recibe costo ni margen: quedan en null", () => {
    const r = agruparPorServicio([fila("a", "S1", 10, 1000, null)], new Map());
    expect(r[0].costo).toBeNull();
    expect(r[0].margen).toBeNull();
  });
  it("suma de totales", () => {
    expect(sumarFilas(filas)).toMatchObject({ consultas: 35, ingreso: 3800 });
  });
});

describe("Compañías sin consultar", () => {
  it("las que no están entre las activas de los últimos 14 días", () => {
    expect(companiasSinConsultar(["a", "b", "c"], ["a"])).toEqual(["b", "c"]);
  });
  it("si no se conoce la actividad no afirma nada", () => {
    expect(companiasSinConsultar(["a"], null)).toBeNull();
  });
  it("texto de la última consulta", () => {
    expect(textoHace(HOY, HOY)).toBe("Hoy");
    expect(textoHace(HOY, "2026-12-20")).toBe("Ayer");
    expect(textoHace(HOY, "2026-12-07")).toBe("Hace 14 días");
    expect(textoHace(HOY, undefined)).toBeNull();
  });
});

describe("fechaCorta con año", () => {
  it("sin año si es del mismo año y cercana", () => {
    expect(fechaCorta("2027-02-18", "2027-01-10")).toBe("18 de febrero");
    expect(fechaCorta("2026-12-30", "2026-12-21")).toBe("30 de diciembre");
  });
  it("con año si cae en otro año calendario o a más de unos 6 meses", () => {
    expect(fechaCorta("2027-11-01", "2026-12-21")).toBe("1 de noviembre de 2027");
    expect(fechaCorta("2027-01-05", "2026-12-21")).toBe("5 de enero de 2027");
    expect(fechaCorta("2026-12-30", "2026-01-02")).toBe("30 de diciembre de 2026");
  });
  it("sin referencia, como antes", () => {
    expect(fechaCorta("2027-11-01")).toBe("1 de noviembre");
  });
});

describe("texto de días que alcanza", () => {
  it("con cifra hasta un año y «más de un año» después", () => {
    expect(textoAlcanza(63)).toBe("te alcanza unos 63 días");
    expect(textoAlcanza(1)).toBe("te alcanza unos 1 día");
    expect(textoAlcanza(365)).toBe("te alcanza unos 365 días");
    expect(textoAlcanza(366)).toBe("te alcanza más de un año");
    expect(textoAlcanza(2793)).toBe("te alcanza más de un año");
  });
});

describe("Para atender del SuperAdmin con todas las compañías", () => {
  it("agotado por compañía y servicio, antes que el cupo bajo", () => {
    const r = construirPendientes({
      hoy: HOY,
      habilitaciones: [hab(100, 100, { companiaId: "a", cliente: "Demo" }), hab(90, 100, { id: "t", nombre: "Otro", companiaId: "b", cliente: "Sur" })],
      porCompania: true,
      puedeVerCupo: true,
    });
    expect(r[0].titulo).toBe("Demo: Servicio está agotado");
    expect(r[0].severidad).toBe("peligro");
    expect(r.some((x) => x.titulo.startsWith("Sur:"))).toBe(true);
  });
});
