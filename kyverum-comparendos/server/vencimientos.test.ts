import { afterAll, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import fs from "node:fs";
import { estadoVencimiento, fechaDeCelda, textoVencimiento, vencimientosDeTabla } from "@shared/vencimientos";
import { hashPassword } from "./auth/passwords";
import { closeDb, db, insertUser, type User } from "./db";
import { consultarDocumentos, datosDelVehiculo, vencimientoRtm, vencimientoSoat } from "./documentosVehiculo";
import { appRouter } from "./routers";
import { tareasDe } from "./tareas";
import type { Context } from "./trpc";

process.env.DATABASE_URL = process.env.TEST_DATABASE_URL ?? "postgres:///comparendos_test";
process.env.SESSION_SECRET = "x".repeat(48);
function caller(user: User) {
  const ctx: Context = { req: { ip: "10.0.0.1", socket: {} as never, headers: {} }, res: { cookie: vi.fn() as never, clearCookie: vi.fn() as never }, user, empresaId: user.empresaId ?? 1 };
  return appRouter.createCaller(ctx);
}
const make = async (email: string, role: User["role"]) => insertUser({ email, name: "Persona", role, passwordHash: await hashPassword("Clave-inicial-2026"), mustChangePassword: false, createdBy: null });
const enDias = (n: number) => new Date(Date.now() - 5 * 3_600_000 + n * 86_400_000).toISOString().slice(0, 10);

beforeAll(async () => {
  await db().query("DROP VIEW IF EXISTS comparendos_valor");
  await db().query("DROP FUNCTION IF EXISTS clave_autoridad(text) CASCADE");
  await db().query("DROP FUNCTION IF EXISTS pago_conocido(integer, text) CASCADE");
  await db().query("DROP TABLE IF EXISTS pesv_config, pesv_pasos, pesv_metas, pesv_actividades, pesv_mediciones, pesv_hallazgos, siniestros, mantenimientos, lecturas_odometro, papeleria_versiones, sede_credenciales, traslado_conductores, traslado_preparados, traslado_cartas, impuestos, asignaciones, conductores, enlaces_locatario, sesiones_cerradas, traslados, empresa_papeleria, contratos, recobros, camaras_autorizadas, camaras_cargas, api_claves, avisos, solicitudes_pago, resumenes_enviados, peticion_insistencias, cursos, pagos_registrados CASCADE");
  await db().query("DROP TABLE IF EXISTS autoridades, peticion_items, peticiones, cartera, vehiculos, consultas, corridas, envios, comparendos, derechos_peticion, importaciones, audit_log, users, empresas CASCADE");
  for (const file of fs.readdirSync("migrations").sort()) await db().query(fs.readFileSync(`migrations/${file}`, "utf8"));
});
beforeEach(async () => {
  await db().query("TRUNCATE impuestos, asignaciones, conductores, enlaces_locatario, traslados, empresa_papeleria, contratos, recobros, camaras_autorizadas, camaras_cargas, api_claves, avisos, solicitudes_pago, resumenes_enviados, cursos, pagos_registrados, autoridades, peticion_items, peticiones, cartera, vehiculos, consultas, envios, comparendos, derechos_peticion, importaciones, audit_log, users, empresas RESTART IDENTITY CASCADE");
  await db().query("INSERT INTO empresas (nit, nombre) VALUES ('890903938', 'EMPRESA UNO'), ('900123456', 'EMPRESA DOS')");
  await db().query("INSERT INTO vehiculos (empresa_id, placa) VALUES (1, 'AAA111'), (1, 'AAA222'), (1, 'AAA333'), (2, 'AAA111')");
});
afterAll(async () => { vi.unstubAllGlobals(); await closeDb(); });

describe("vencimientos de los documentos del vehículo", () => {
  it("entiende las fechas como las escribe la gente y como las exporta una hoja de cálculo", () => {
    expect(fechaDeCelda("19/09/2027")).toBe("2027-09-19");
    expect(fechaDeCelda("2027-09-19T00:00:00.000-05:00")).toBe("2027-09-19");
    expect(fechaDeCelda("9-3-27")).toBe("2027-03-09");
    expect(fechaDeCelda("46650")).toBe("2027-09-20");
    for (const mala of ["", "31/02/2027", "600000", "ABC123", "12345678", "1999-01-01", "13/13/2027"]) expect([mala, fechaDeCelda(mala)]).toEqual([mala, null]);
    expect(["31-dic-2026", "5 de enero de 2027", "12/31/2026", "01/01/99", "15/06/27"].map(fechaDeCelda)).toEqual(["2026-12-31", "2027-01-05", "2026-12-31", null, "2027-06-15"]);
    expect(estadoVencimiento(null, "2026-11-12")).toEqual({ clave: "sin_dato", dias: null });
    expect(estadoVencimiento("2026-11-11", "2026-11-12")).toEqual({ clave: "vencido", dias: -1 });
    expect(estadoVencimiento("2026-12-12", "2026-11-12")).toEqual({ clave: "por_vencer", dias: 30 });
    expect(estadoVencimiento("2026-12-13", "2026-11-12")).toEqual({ clave: "vigente", dias: 31 });
    expect([-3, -1, 0, 1, 12].map(dias => textoVencimiento({ clave: "vigente", dias }))).toEqual(["Venció hace 3 días", "Venció ayer", "Vence hoy", "Vence mañana", "Vence en 12 días"]);
  });

  it("saca placa y fechas de una tabla con títulos o sin ellos", () => {
    const con = vencimientosDeTabla([
      ["Informe de flota"], ["Placa", "Locatario", "SOAT inicio", "Vencimiento SOAT", "Aseguradora SOAT", "Fecha vencimiento RTM"],
      ["aaa-111", "Empresa X", "20/09/2026", "19/09/2027", "AXA", "01/03/2027"], ["AAA222", "", "", "46650", "", ""], ["AAA333", "", "", "", "", ""], ["TOTAL", "3"], ["AAA111", "", "", "", "", "15/04/2027"],
    ]);
    expect(con.columnas).toEqual({ soat: "Vencimiento SOAT", rtm: "Fecha vencimiento RTM" });
    expect(con.filas).toEqual([{ placa: "AAA111", soat: "2027-09-19", rtm: "2027-04-15" }, { placa: "AAA222", soat: "2027-09-20", rtm: null }]);
    expect(con).toMatchObject({ sinFecha: 1, fechasInvalidas: 0, repetidas: 1 });
    // Una fecha que no existe se avisa en vez de descartarse en silencio.
    expect(vencimientosDeTabla([["Placa", "Vence SOAT", "Vence RTM"], ["AAA111", "31/02/2027", "01/03/2027"]])).toMatchObject({ filas: [{ placa: "AAA111", soat: null, rtm: "2027-03-01" }], fechasInvalidas: 1, repetidas: 0 });
    const sin = vencimientosDeTabla([["AAA111", "19/09/2027", "01/03/2027"], ["x", "AAA222", "01/01/2027"]]);
    expect(sin.filas).toEqual([{ placa: "AAA111", soat: "2027-09-19", rtm: "2027-03-01" }, { placa: "AAA222", soat: "2027-01-01", rtm: null }]);
  });

  it("carga, corrige, filtra y avisa; cada empresa solo toca su flota", async () => {
    const api = caller(await make("admin@flit.test", "admin"));
    const r = await api.vencimientos.cargar({ filas: [{ placa: "AAA111", soat: enDias(-3), rtm: enDias(200) }, { placa: "AAA222", soat: enDias(10), rtm: null }, { placa: "ZZZ999", soat: enDias(50), rtm: null }] });
    expect(r).toEqual({ recibidas: 3, actualizados: 2, agregados: 0, fuera: 1 });
    expect((await db().query("SELECT soat_vence FROM vehiculos WHERE empresa_id = 2")).rows[0].soat_vence).toBeNull();
    // Una fecha vacía en el archivo no borra; con «agregar» entran las placas nuevas.
    expect(await api.vencimientos.cargar({ filas: [{ placa: "AAA222", soat: null, rtm: enDias(400) }, { placa: "ZZZ999", soat: enDias(50), rtm: null }], agregar: true })).toMatchObject({ actualizados: 2, agregados: 1, fuera: 0 });
    expect(await api.vencimientos.resumen()).toMatchObject({ vencidos: 1, porVencer: 1, sinDato: 1, conSoat: 3, conRtm: 2, total: 4, verificados: 0 });
    expect((await api.flota.vehiculos({ doc: "vencidos" })).filas.map(row => row.placa)).toEqual(["AAA111"]);
    expect((await api.flota.vehiculos({ doc: "por_vencer" })).filas).toMatchObject([{ placa: "AAA222", soat: enDias(10), rtm: enDias(400), origen: "empresa" }]);
    expect((await api.flota.vehiculos({ doc: "sin_dato" })).filas.map(row => row.placa)).toEqual(["AAA333"]);
    const tareas = await tareasDe(1, true);
    expect(tareas.find(item => item.clave === "docsVencidos")).toMatchObject({ cifra: 1, tono: "urgente", href: "/flota?ver=vehiculos&doc=vencidos" });
    expect(tareas.find(item => item.clave === "docsPorVencer")).toMatchObject({ cifra: 1 });
    expect((await tareasDe(2, true)).some(item => item.clave.startsWith("docs"))).toBe(false);

    const id = (await api.flota.vehiculos({ q: "AAA111" })).filas[0].id;
    await api.vencimientos.editar({ id, soat: enDias(300), rtm: null });
    expect((await api.flota.vehiculos({ q: "AAA111" })).filas[0]).toMatchObject({ soat: enDias(300), rtm: null });
    expect((await api.vencimientos.resumen()).vencidos).toBe(0);
    await expect(caller({ ...(await make("otra@flit.test", "admin")), empresaId: 2 }).vencimientos.editar({ id, soat: null, rtm: null })).rejects.toThrow("no existe");
    await expect(api.vencimientos.cargar({ filas: [{ placa: "AAA111", soat: "2027-02-31", rtm: null }] })).rejects.toThrow("La fecha no es válida");
  });

  it("lee del servicio de consultas el vencimiento y distingue el vehículo que ya no es de la empresa", async () => {
    expect(vencimientoSoat([{ fechaVencimSoat: "2026-09-19T00:00:00.000-05:00", estadoSoat: "EMITIDA" }, { fechaVencimSoat: "2027-09-19T00:00:00.000-05:00", estadoSoat: "EMITIDA" }, { fechaVencimSoat: "2028-01-01T00:00:00.000-05:00", estadoSoat: "ANULADA" }])).toBe("2027-09-19");
    expect(vencimientoSoat(null)).toBeNull();
    expect(vencimientoRtm([{ fechaExpedicion: "2026-03-01", fechaVigencia: "2027-03-01T00:00:00.000-05:00", vigente: "SI" }, { fechaVencimiento: "2026-03-01" }])).toBe("2027-03-01");
    process.env.RUNT_URL = "https://consultas.example"; process.env.RUNT_KEY = "kr_live_prueba";
    const respuestas = [
      new Response(JSON.stringify({ ok: true, data: { soat: [{ fechaVencimSoat: "2027-09-19T00:00:00.000-05:00", estadoSoat: "EMITIDA" }] } })),
      new Response(JSON.stringify({ ok: false, message: "Los datos registrados no corresponden con los propietarios activos para el vehículo consultado." })),
      new Response(JSON.stringify({ ok: false, message: "No se pudo obtener datos del vehículo." })),
      new Response("{}", { status: 429, headers: { "retry-after": "30" } }),
    ];
    const llamadas: { url: string; body: string; auth: string }[] = [];
    vi.stubGlobal("fetch", async (url: string, init: RequestInit) => { llamadas.push({ url, body: String(init.body), auth: (init.headers as Record<string, string>).Authorization }); return respuestas.shift()!; });
    expect(await consultarDocumentos("AAA111", "890903938")).toEqual({ resultado: "ok", soat: "2027-09-19", rtm: null });
    expect(await consultarDocumentos("AAA222", "890903938")).toEqual({ resultado: "otro_propietario", soat: null, rtm: null });
    expect(await consultarDocumentos("AAA333", "890903938")).toEqual({ resultado: "sin_datos", soat: null, rtm: null });
    await expect(consultarDocumentos("AAA333", "890903938")).rejects.toMatchObject({ esperaMs: 30_000 });
    // Siempre con el NIT de la empresa como persona jurídica.
    expect(llamadas[0]).toEqual({ url: "https://consultas.example/v1/vehiculos:consultar", body: JSON.stringify({ placa: "AAA111", documento: "890903938", tipoDocumento: "N" }), auth: "Bearer kr_live_prueba" });
    vi.unstubAllGlobals();
    delete process.env.RUNT_URL; delete process.env.RUNT_KEY;
  });

  it("toma del vehículo el organismo de matrícula con su departamento, el servicio, la clase, el modelo, el cilindraje, la marca, la línea y el VIN", () => {
    expect(datosDelVehiculo({ organismoTransito: "STRIA TTEyTTO BELLO", tipoServicio: "Público", clase: "CAMION", modelo: "2022", cilindraje: 7790, marca: "MERCEDES BENZ", linea: "GLE 450 4MATIC COUPÉ", vin: "w1n 4kcab-1ra123456", nombrePropietario: "X" })).toEqual({
      organismo: "STRIA TTEyTTO BELLO", departamento: "ANTIOQUIA", ciudad: "BELLO", servicio: "Público", clase: "CAMION", modelo: 2022, cilindraje: 7790,
      marca: "MERCEDES BENZ", linea: "GLE 450 4MATIC COUPÉ", vin: "W1N4KCAB1RA123456",
    });
    expect(datosDelVehiculo({ marca: "  ", vin: "CORTO" })).toMatchObject({ marca: null, vin: null });
    expect(datosDelVehiculo({ organismoTransito: "OTRO QUE NO EXISTE", modelo: "abc", cilindraje: -1 })).toMatchObject({ organismo: "OTRO QUE NO EXISTE", departamento: null, modelo: null, cilindraje: null });
    expect(datosDelVehiculo(null)).toBeUndefined();
  });
});
