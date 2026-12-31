import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import crypto from "node:crypto";
import fs from "node:fs";
import { conductoresDeTabla, tipoDocDe } from "@shared/conductoresPlaca";
import { hashPassword } from "../auth/passwords";
import { closeDb, db, insertUser, type User } from "../db";
import { appRouter } from "../routers";
import type { Context } from "../trpc";
import { codigosDeSede, confirmarLote, fijarSesionSistema, loteDe, prepararEmpresa, procesarCola, sesionSistema, usarIngresoDePrueba } from "./automatica";
import { IngresoError, ingresarSolo, normalizarCodigo, olvidarSesion } from "./sesion";

process.env.DATABASE_URL = process.env.TEST_DATABASE_URL ?? "postgres:///comparendos_test";
process.env.SESSION_SECRET = "x".repeat(48);
const HOY = new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());
const hace = (n: number) => new Date(Date.parse(`${HOY}T00:00:00Z`) - n * 86_400_000).toISOString().slice(0, 10);
function caller(user: User, empresaId = 1) {
  const ctx: Context = { req: { ip: "10.0.0.1", socket: {} as never, headers: {} }, res: { cookie: vi.fn() as never, clearCookie: vi.fn() as never }, user, empresaId };
  return appRouter.createCaller(ctx);
}
const cuenta = async (email: string, role: User["role"], empresaId: number | null = 1) => {
  const user = await insertUser({ email, name: "Persona", role, passwordHash: await hashPassword("Clave-inicial-2026"), mustChangePassword: false, createdBy: null });
  if (empresaId !== null) await db().query("UPDATE users SET empresa_id = $2 WHERE id = $1", [user.id, empresaId]);
  return { ...user, empresaId };
};
const UNO = "76001000000011111111", DOS = "76001000000022222222", TRES = "76001000000033333333";
const TIPOS = [{ codigo: "C", descripcion: "CÉDULA DE CIUDADANÍA" }, { codigo: "E", descripcion: "Cédula de Extranjería" }, { codigo: "P", descripcion: "PASAPORTE" }, { codigo: "N", descripcion: "NIT" }];
type Pedido = { method: string; path: string; body: unknown };
let pedidos: Pedido[] = [];
let radicadas = new Set<string>();
/** La sede simulada: valida a todos salvo al comparendo TRES, que rechaza, y recuerda lo radicado. */
function simularSede() {
  vi.stubGlobal("fetch", vi.fn(async (url: string, init: RequestInit) => {
    const path = String(url).split("/CIASCambioInfractorMS/")[1];
    const body = init.body ? JSON.parse(String(init.body)) : null;
    pedidos.push({ method: init.method ?? "GET", path, body });
    const ok = (data: unknown) => new Response(JSON.stringify(data), { status: 200 });
    const no = (status: number, descripcionRespuesta: string) => new Response(JSON.stringify({ descripcionRespuesta }), { status });
    if (path === "tipo-documento") return ok(TIPOS);
    const infraccion = /^infraccion\/simit\/(\d+)/.exec(path);
    if (infraccion) return ok([{ numeroComparendo: infraccion[1], estadoComparendo: "PENDIENTE", placaVehiculo: "AAA111", autoridad: "CALI", direccionComparendo: "Calle 5 con Carrera 80", fechaComparendo: hace(3), total: 633200 }]);
    const solicitud = /^solicitud\/(\d+)/.exec(path);
    if (solicitud) return radicadas.has(solicitud[1]) ? ok([{ idSolicitud: 1, estadoSolicitud: "SOLICITADA" }]) : no(404, "No existe.");
    if (path === "persona/validacion/cu00416") return ok({ primerNombre: "CONDUCTOR", primerApellido: "DE PRUEBA" });
    if (path === "cambio-infractor/validaciones") return body?.infraccion?.numeroComparendo === TRES ? no(400, "El comparendo supera el tiempo máximo para asumirlo.") : ok({});
    if (path === "cambio-infractor/aceptacion") return ok({});
    if (path === "cambio-infractor") { radicadas.add(body.infraccion.numeroComparendo); return ok({ idSolicitud: 900 + radicadas.size }); }
    return no(404, "No existe.");
  }));
}
const esperar = async (cond: () => Promise<boolean>) => { for (let i = 0; i < 100; i += 1) { if (await cond()) return; await new Promise(resolve => setTimeout(resolve, 20)); } throw new Error("no terminó"); };

beforeAll(async () => {
  process.env.PII_KEY = crypto.randomBytes(32).toString("base64");
  await db().query("DROP VIEW IF EXISTS comparendos_valor");
  await db().query("DROP FUNCTION IF EXISTS clave_autoridad(text) CASCADE");
  await db().query("DROP FUNCTION IF EXISTS pago_conocido(integer, text) CASCADE");
  await db().query("DROP TABLE IF EXISTS pesv_config, pesv_pasos, pesv_metas, pesv_actividades, pesv_mediciones, pesv_hallazgos, siniestros, mantenimientos, lecturas_odometro, papeleria_versiones, sede_credenciales, traslado_conductores, traslado_preparados, traslado_cartas, impuestos, asignaciones, conductores, enlaces_locatario, sesiones_cerradas, traslados, empresa_papeleria, contratos, recobros, camaras_autorizadas, camaras_cargas, api_claves, avisos, solicitudes_pago, resumenes_enviados, peticion_insistencias, cursos, pagos_registrados CASCADE");
  await db().query("DROP TABLE IF EXISTS autoridades, peticion_items, peticiones, cartera, vehiculos, consultas, corridas, envios, comparendos, derechos_peticion, importaciones, audit_log, users, empresas CASCADE");
  for (const file of fs.readdirSync("migrations").sort()) await db().query(fs.readFileSync(`migrations/${file}`, "utf8"));
});
beforeEach(async () => {
  pedidos = []; radicadas = new Set();
  await db().query("TRUNCATE traslados, cartera, audit_log, users, empresas RESTART IDENTITY CASCADE");
  await db().query("INSERT INTO empresas (nit, nombre) VALUES ('890903938', 'EMPRESA UNO'), ('900123456', 'EMPRESA DOS')");
  await db().query(
    `INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, fecha_notificacion, estado_comparendo, valor_pagar, valor_infraccion, electronico, figura) VALUES
     (1, $1, 'AAA111', 'Cali', 'C29', $4, $5, 'Pendiente', 633200, 633200, true, true),
     (1, $2, 'BBB222', 'Cali', 'C29', $4, $5, 'Pendiente', 633200, 633200, true, true),
     (1, $3, 'AAA111', 'Cali', 'C29', $4, $5, 'Pendiente', 633200, 633200, true, true)`,
    [UNO, DOS, TRES, hace(3), hace(2)]);
  olvidarSesion("1:sistema");
  process.env.SEDE_ELECTRONICA = "todos";
});
afterEach(() => { vi.unstubAllGlobals(); delete process.env.SEDE_ELECTRONICA; });
afterAll(async () => { await closeDb(); delete process.env.PII_KEY; });

describe("radicación automática del cambio de infractor", () => {
  it("lleva los tipos de documento de la plataforma a los códigos de la sede por su nombre", () => {
    const { haciaSede, desdeSede } = codigosDeSede(TIPOS);
    expect([haciaSede.get("CC"), haciaSede.get("CE"), haciaSede.get("PA"), haciaSede.get("PPT")]).toEqual(["C", "E", "P", undefined]);
    expect(desdeSede.get("E")).toBe("CE");
    expect([tipoDocDe("C.C."), tipoDocDe("Cédula de extranjería"), tipoDocDe("pasaporte"), tipoDocDe("PPT"), tipoDocDe("NIT")]).toEqual(["CC", "CE", "PA", "PPT", null]);
  });

  it("lee el archivo del banco solo con fila de títulos y descarta lo que no es placa o documento", () => {
    const leido = conductoresDeTabla([["Placa", "Tipo de documento", "Número de documento", "Nombre del conductor"], ["aaa-111", "CC", "1.000.000.001", "UNO"], ["BBB222", "Pasaporte", "PA12345", ""], ["X", "CC", "1"], ["AAA111", "CE", "E99999", "OTRO"]]);
    expect(leido.filas).toEqual([{ placa: "AAA111", tipo: "CE", documento: "E99999", nombre: "OTRO" }, { placa: "BBB222", tipo: "PA", documento: "PA12345" }]);
    expect(leido.incompletas).toBe(1);
    expect(conductoresDeTabla([["AAA111", "1000000001"]]).conTitulos).toBe(false);
  });

  it("entra solo: reintenta si la sede rechaza el código de la imagen y se detiene si rechaza la cuenta", async () => {
    const sesion = { token: "t", hasta: Date.now() + 3_600_000, usuario: "890903938" };
    const respuestas = [{ ok: false as const, error: "El código de verificación no es correcto.", captcha: "data:image/png;base64,BB" }, { ok: true as const, sesion }];
    const pasos = { abrirIngreso: vi.fn(async () => ({ captcha: "data:image/png;base64,AA" })), otraImagen: vi.fn(async () => ({ captcha: "x" })), ingresar: vi.fn(async () => respuestas.shift()!), cerrarIngreso: vi.fn(async () => undefined) };
    expect(await ingresarSolo("k", { usuario: "890903938", clave: "c" }, async () => "ABC12", 3, pasos as never)).toEqual(sesion);
    expect(pasos.ingresar).toHaveBeenCalledTimes(2);
    expect(normalizarCodigo(" аВ1-õ2 ")).toBe("aB1o2");
    // Una lectura ilegible pide otra imagen sin gastar un intento de ingreso.
    const ilegible = { ...pasos, ingresar: vi.fn(async () => ({ ok: true as const, sesion })), otraImagen: vi.fn(async () => ({ captcha: "z" })) };
    const lecturas = ["?!", "XY7Q2"];
    await ingresarSolo("k", { usuario: "890903938", clave: "c" }, async () => lecturas.shift()!, 3, ilegible as never);
    expect([ilegible.otraImagen.mock.calls.length, ilegible.ingresar.mock.calls.length]).toEqual([1, 1]);
    const cuentaMala = { ...pasos, ingresar: vi.fn(async () => ({ ok: false as const, error: "Usuario o contraseña incorrectos.", captcha: "y" })) };
    await expect(ingresarSolo("k", { usuario: "890903938", clave: "c" }, async () => "ABC12", 3, cuentaMala as never)).rejects.toThrow("contraseña");
    expect(cuentaMala.ingresar).toHaveBeenCalledTimes(1);
  });

  it("guarda la cuenta cifrada; si la sede la rechaza no vuelve a intentarlo hasta que se guarde de nuevo", async () => {
    const admin = await cuenta("admin@kyverum.com", "admin");
    const ingreso = vi.fn(async () => { throw new IngresoError("Usuario o contraseña incorrectos."); });
    usarIngresoDePrueba(ingreso as never);
    await caller(admin).sede.guardarCuenta({ clave: "Clave-de-la-sede-1" });
    const { rows: [guardada] } = await db().query<{ usuario: string; clave: Buffer }>("SELECT usuario, clave FROM sede_credenciales WHERE empresa_id = 1");
    expect(guardada.usuario).toBe("890903938");
    expect(guardada.clave.toString("latin1")).not.toContain("Clave-de-la-sede-1");
    await esperar(async () => (await caller(admin).sede.estado()).credencial?.ingresoOk === false);
    await expect(sesionSistema(1)).rejects.toThrow("Vuelve a guardar");
    expect(ingreso).toHaveBeenCalledTimes(1);
    // Al guardarla otra vez se vuelve a probar.
    const sesion = { token: "t", hasta: Date.now() + 3_600_000, usuario: "890903938" };
    usarIngresoDePrueba(vi.fn(async () => sesion) as never);
    await caller(admin).sede.guardarCuenta({ clave: "Clave-de-la-sede-2" });
    await esperar(async () => (await caller(admin).sede.estado()).credencial?.ingresoOk === true);
    expect((await caller(admin).sede.estado()).conectada).toBe(true);
    // Una cuenta de consulta no ve ni toca la radicación.
    const consulta = await cuenta("consulta@kyverum.com", "usuario");
    await expect(caller(consulta).sede.guardarCuenta({ clave: "otra-clave" })).rejects.toThrow("no está habilitada");
    expect((await caller(consulta).sede.estado()).disponible).toBe(false);
  });

  it("prepara sin radicar, la persona confirma el lote y el sistema radica sin duplicar", async () => {
    simularSede();
    const admin = await cuenta("admin@kyverum.com", "admin");
    const api = caller(admin);
    fijarSesionSistema(1, { token: "t", hasta: Date.now() + 3_600_000, usuario: "890903938" });
    await db().query("INSERT INTO sede_credenciales (empresa_id, usuario, clave) VALUES (1, '890903938', '\\x00')");

    // Sin conductor no se prepara nada; con el de AAA111 (escrito a mano) se preparan sus dos comparendos.
    expect((await prepararEmpresa(1)).sinConductor).toBe(3);
    await api.sede.conductor({ placa: "aaa-111", tipo: "CC", documento: "1000000001" });
    const { rows: [guardado] } = await db().query<{ documento: Buffer }>("SELECT documento FROM traslado_conductores WHERE placa = 'AAA111'");
    expect(guardado.documento.toString("latin1")).not.toContain("1000000001");
    expect(await prepararEmpresa(1)).toMatchObject({ revisados: 2, listos: 1, rechazados: 1, sinConductor: 1 });
    expect(pedidos.some(p => p.path === "cambio-infractor")).toBe(false);
    const lote = await api.sede.lote();
    expect(lote.listos.map(item => [item.numero, item.conductor, item.tramo])).toEqual([[UNO, "CONDUCTOR DE PRUEBA", "50"]]);
    expect(lote.rechazados.map(item => [item.numero, item.motivo])).toEqual([[TRES, "El comparendo supera el tiempo máximo para asumirlo."]]);
    expect(lote.sinConductor).toMatchObject({ total: 1, filas: [{ numero: DOS, placa: "BBB222" }] });
    expect((await db().query("SELECT direccion FROM cartera WHERE numero = $1", [UNO])).rows[0].direccion).toBe("Calle 5 con Carrera 80");

    // Sin la declaración no se confirma; con ella se radica en segundo plano y queda en trámite a nombre de quien confirmó.
    await expect(api.sede.confirmarLote({ numeros: [UNO], declaro: false as never })).rejects.toThrow();
    expect(await api.sede.confirmarLote({ numeros: [UNO, TRES], declaro: true })).toEqual({ enCola: 1 });
    await esperar(async () => { const l = await loteDe(1); return !l.radicando && l.enCola.length === 0; });
    const radicado = pedidos.filter(p => p.path === "cambio-infractor");
    expect(radicado.map(p => (p.body as { infractorNuevo: unknown }).infractorNuevo)).toEqual([{ tipoDocumento: "C", numeroDocumento: "1000000001" }]);
    expect((await db().query("SELECT estado, via, nota, actualizado_por FROM traslados WHERE numero = $1", [UNO])).rows[0]).toEqual({ estado: "solicitado", via: "linea", nota: "Solicitud 901", actualizado_por: admin.id });
    expect((await db().query("SELECT actor_id FROM audit_log WHERE action = 'sede.radicado'")).rows).toEqual([{ actor_id: admin.id }]);
    expect((await loteDe(1)).listos).toEqual([]);

    // Una fila que vuelve a la cola tras un corte no se radica dos veces: la sede ya tiene la solicitud.
    await db().query("INSERT INTO traslado_preparados (empresa_id, numero, estado, confirmado_por, confirmado_at) VALUES (1, $1, 'en_cola', $2, now())", [DOS, admin.id]);
    radicadas.add(DOS);
    await db().query("INSERT INTO traslado_conductores (empresa_id, placa, tipo, documento, origen) SELECT 1, 'BBB222', 'CC', documento, 'manual' FROM traslado_conductores WHERE placa = 'AAA111'");
    expect(await procesarCola(1)).toEqual({ radicados: 0, errores: 0 });
    expect(pedidos.filter(p => p.path === "cambio-infractor")).toHaveLength(1);
    expect((await db().query("SELECT estado, nota FROM traslados WHERE numero = $1", [DOS])).rows[0]).toEqual({ estado: "solicitado", nota: "Solicitud ya radicada en la sede" });
  });
});
