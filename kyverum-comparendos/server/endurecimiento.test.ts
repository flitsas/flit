import { afterAll, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import fs from "node:fs";
import { hashPassword } from "./auth/passwords";
import { SESSION_COOKIE, signSession } from "./auth/session";
import { closeDb, db, insertUser, type User } from "./db";
import { medidas } from "./papeleria";
import { appRouter } from "./routers";
import { createContext, type Context } from "./trpc";

process.env.DATABASE_URL = process.env.TEST_DATABASE_URL ?? "postgres:///comparendos_test";
process.env.SESSION_SECRET = "x".repeat(48);
function caller(user: User, empresaId: number | null = user.empresaId ?? 1) {
  const ctx: Context = { req: { ip: "10.0.0.1", socket: {} as never, headers: {} }, res: { cookie: vi.fn() as never, clearCookie: vi.fn() as never }, user, empresaId };
  return appRouter.createCaller(ctx);
}
const make = async (email: string, role: User["role"], empresaId: number | null) => {
  const user = await insertUser({ email, name: "Persona", role, passwordHash: await hashPassword("Clave-inicial-2026"), mustChangePassword: false, createdBy: null });
  if (empresaId !== null) await db().query("UPDATE users SET empresa_id = $2 WHERE id = $1", [user.id, empresaId]);
  return { ...user, empresaId };
};
/** El contexto real de una petición, a partir de la cookie de sesión y las cabeceras. */
async function contexto(user: User, headers: Record<string, string> = {}, token?: string) {
  const cookie = `${SESSION_COOKIE}=${token ?? (await signSession({ userId: user.id, tokenVersion: user.tokenVersion }))}`;
  return createContext({ req: { headers: { cookie, ...headers }, query: {} }, res: {} } as never);
}

beforeAll(async () => {
  await db().query("DROP VIEW IF EXISTS comparendos_valor");
  await db().query("DROP FUNCTION IF EXISTS clave_autoridad(text) CASCADE");
  await db().query("DROP FUNCTION IF EXISTS pago_conocido(integer, text) CASCADE");
  await db().query("DROP TABLE IF EXISTS pesv_config, pesv_pasos, pesv_metas, pesv_actividades, pesv_mediciones, pesv_hallazgos, siniestros, mantenimientos, lecturas_odometro, papeleria_versiones, sede_credenciales, traslado_conductores, traslado_preparados, traslado_cartas, impuestos, asignaciones, conductores, enlaces_locatario, sesiones_cerradas, traslados, empresa_papeleria, contratos, recobros, camaras_autorizadas, camaras_cargas, api_claves, avisos, solicitudes_pago, resumenes_enviados, peticion_insistencias, cursos, pagos_registrados CASCADE");
  await db().query("DROP TABLE IF EXISTS autoridades, peticion_items, peticiones, cartera, vehiculos, consultas, corridas, envios, comparendos, derechos_peticion, importaciones, audit_log, users, empresas CASCADE");
  for (const file of fs.readdirSync("migrations").sort()) await db().query(fs.readFileSync(`migrations/${file}`, "utf8"));
});
beforeEach(async () => {
  await db().query("TRUNCATE impuestos, asignaciones, conductores, enlaces_locatario, sesiones_cerradas, traslados, empresa_papeleria, contratos, recobros, camaras_autorizadas, camaras_cargas, api_claves, avisos, solicitudes_pago, resumenes_enviados, peticion_insistencias, cursos, pagos_registrados, autoridades, peticion_items, peticiones, cartera, vehiculos, consultas, envios, comparendos, derechos_peticion, importaciones, audit_log, users, empresas RESTART IDENTITY CASCADE");
  await db().query("INSERT INTO empresas (nit, nombre) VALUES ('890903938', 'EMPRESA UNO'), ('900123456', 'EMPRESA DOS')");
  await db().query("INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, valor_pagar, electronico) SELECT 1, '0500100000000000000' || g, 'AAA11' || g, 'Medellin', 'C29', '2020-09-01', 600000, true FROM generate_series(1, 6) g");
});
afterAll(async () => { await closeDb(); });

describe("endurecimiento tras el QA adversarial", () => {
  it("diez registros simultáneos no agotan las conexiones", async () => {
    const admin = await make("admin@kyverum.com", "admin", 1);
    const api = caller(admin);
    await api.peticiones.generar({});
    await db().query("UPDATE peticiones SET created_at = '2026-01-01'");
    const [doc] = (await api.peticiones.lista({ estado: "generado" })).filas;
    await api.peticiones.marcarEnviado({ ids: [doc.id], fecha: "2026-02-01", canal: "Correo electrónico" });
    const intentos = await Promise.allSettled(Array.from({ length: 12 }, () => api.insistencias.registrar({ id: doc.id, fecha: "2026-03-01", canal: "Correo electrónico" })));
    expect(intentos.filter(item => item.status === "fulfilled")).toHaveLength(1);
    expect(intentos.filter(item => item.status === "rejected").every(item => String((item as PromiseRejectedResult).reason).includes("ya estaba registrada"))).toBe(true);
    const pagos = await Promise.allSettled(Array.from({ length: 12 }, () => api.pagos.registrar({ texto: "05001000000000000002 2026-11-01 300000" })));
    expect(pagos.every(item => item.status === "fulfilled")).toBe(true);
    expect((await db().query("SELECT 1")).rowCount).toBe(1);
    await expect(api.insistencias.registrar({ id: doc.id, fecha: "2026-02-30", canal: "Correo electrónico" })).rejects.toThrow("fecha válida");
    await expect(api.pagos.registrar({ texto: "05001000000000000003 31/02/2026 $1.000.000.000.000\n05001000000000000004 01/10/2026 250000" })).resolves.toMatchObject({ registrados: 2 });
  });

  it("una cuenta de consulta no cambia nada", async () => {
    const lector = caller(await make("lector@kyverum.com", "usuario", 1));
    const consulta = "es de consulta";
    await expect(lector.flota.agregar({ placas: "ZZZ999" })).rejects.toThrow(consulta);
    await expect(lector.flota.quitar({ id: 1 })).rejects.toThrow(consulta);
    await expect(lector.contratos.cargar({ filas: [{ placa: "AAA111", referencia: "L-1", desde: "2024-01-01", hasta: null }] })).rejects.toThrow(consulta);
    await expect(lector.contratos.marcar({ numeros: ["05001000000000000001"], estado: "cobrado" })).rejects.toThrow(consulta);
    await expect(lector.contratos.quitar({ id: 1 })).rejects.toThrow(consulta);
    await expect(lector.traslados.registrar({ numeros: ["05001000000000000001"], estado: "solicitado" })).rejects.toThrow(consulta);
    await expect(lector.vencimientos.cargar({ filas: [{ placa: "AAA111", soat: "2027-01-01", rtm: null }] })).rejects.toThrow(consulta);
    await expect(lector.vencimientos.editar({ id: 1, soat: null, rtm: null })).rejects.toThrow(consulta);
    expect((await db().query("SELECT action FROM audit_log")).rowCount).toBe(0);
    // Lo que sí puede: mirar.
    await expect(lector.contratos.resumen()).resolves.toMatchObject({ contratos: 0 });
  });

  it("quien generó no se salta la aprobación cambiando la regla ni el firmante", async () => {
    const genera = caller(await make("genera@kyverum.com", "admin", 1));
    const aprueba = caller(await make("aprueba@kyverum.com", "admin", 1));
    await genera.aprobaciones.regla({ desde: 0 });
    await genera.peticiones.generar({});
    await db().query("UPDATE peticiones SET created_at = '2026-01-01'");
    const [doc] = (await genera.peticiones.lista({ estado: "generado" })).filas;
    await genera.aprobaciones.regla({ desde: null });
    await expect(genera.peticiones.marcarEnviado({ ids: [doc.id], fecha: "2026-02-01", canal: "Correo electrónico" })).rejects.toThrow("necesita aprobación");
    await aprueba.aprobaciones.aprobarEnvios({ ids: [doc.id] });
    await genera.peticiones.guardarPeticionario({ firmante: "Otra Persona", calidad: "Apoderado", documento: "", direccion: "Calle 1", ciudad: "Medellín", correo: "a@b.co", telefono: "" });
    await expect(genera.peticiones.marcarEnviado({ ids: [doc.id], fecha: "2026-02-01", canal: "Correo electrónico" })).rejects.toThrow("necesita aprobación");
    await aprueba.aprobaciones.aprobarEnvios({ ids: [doc.id] });
    await expect(genera.peticiones.marcarEnviado({ ids: [doc.id], fecha: "2026-02-01", canal: "Correo electrónico" })).resolves.toMatchObject({ documentos: 1 });
    await expect(genera.aprobaciones.regla({ desde: 1e12 })).rejects.toThrow();
  });

  it("la sesión respeta la empresa elegida, las empresas inactivas y la salida", async () => {
    const plataforma = await make("plataforma@kyverum.com", "superadmin", null);
    expect(await contexto(plataforma, { "x-empresa": "2" })).toMatchObject({ empresaId: 2, empresaInvalida: false });
    await db().query("UPDATE empresas SET activa = false WHERE id = 2");
    for (const pedida of ["2", "999", "abc", "-1"]) expect(await contexto(plataforma, { "x-empresa": pedida })).toMatchObject({ empresaId: null, empresaInvalida: true });
    const conInvalida = appRouter.createCaller(await contexto(plataforma, { "x-empresa": "2" }));
    await expect(conInvalida.flota.agregar({ placas: "PLT002" })).rejects.toThrow("no existe o está inactiva");
    expect(await contexto(plataforma)).toMatchObject({ empresaId: 1 });
    // Las cuentas de una empresa desactivada pierden la sesión y no vuelven a entrar.
    const dos = await make("dos@kyverum.com", "admin", 2);
    expect((await contexto(dos)).user).toBeNull();
    const anonimo = appRouter.createCaller({ req: { ip: "10.0.0.9", socket: {} as never, headers: {} }, res: { cookie: vi.fn() as never, clearCookie: vi.fn() as never }, user: null, empresaId: null });
    await expect(anonimo.auth.login({ email: "dos@kyverum.com", password: "Clave-inicial-2026" })).rejects.toThrow("incorrectos");
    // «Salir» deja sin valor la cookie de esa sesión.
    const uno = await make("uno@kyverum.com", "admin", 1);
    const token = await signSession({ userId: uno.id, tokenVersion: uno.tokenVersion });
    const ctx = await contexto(uno, {}, token);
    expect(ctx.user?.id).toBe(uno.id);
    await appRouter.createCaller({ ...ctx, req: { ...ctx.req, ip: "10.0.0.1", socket: {} as never }, res: { cookie: vi.fn(), clearCookie: vi.fn() } as never }).auth.logout();
    expect((await contexto(uno, {}, token)).user).toBeNull();
  });

  it("rechaza textos que no se pueden guardar e imágenes desmedidas", async () => {
    const admin = caller(await make("admin@kyverum.com", "admin", 1));
    await expect(admin.contratos.lista({ q: "a\u0000b" })).rejects.toThrow("caracteres que no se pueden guardar");
    await expect(admin.peticiones.guardarPeticionario({ firmante: "\ud800", calidad: "", documento: "", direccion: "", ciudad: "", correo: "", telefono: "" })).rejects.toThrow("caracteres que no se pueden guardar");
    await expect(admin.contratos.lista({ q: "Señora 😀" })).resolves.toMatchObject({ total: 0 });
    // El comodín de las búsquedas se toma como texto.
    await admin.contratos.cargar({ filas: [{ placa: "AAA111", referencia: "L-1", desde: "2024-01-01", hasta: null }] });
    expect((await admin.contratos.lista({ q: "%" })).total).toBe(0);
    await expect(admin.contratos.cargar({ filas: [{ placa: "AAA111", referencia: "L-2", desde: "0001-01-01", hasta: null }] })).rejects.toThrow();
    await expect(admin.vencimientos.editar({ id: 1, soat: "9999-12-31", rtm: null })).rejects.toThrow();
    const png = (ancho: number, alto: number) => { const b = Buffer.alloc(33); Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]).copy(b); b.write("IHDR", 12, "latin1"); b.writeUInt32BE(ancho, 16); b.writeUInt32BE(alto, 20); return b; };
    expect(medidas(png(8000, 8000))).toEqual({ ancho: 8000, alto: 8000 });
    expect(medidas(png(2400, 300))).toEqual({ ancho: 2400, alto: 300 });
    expect(medidas(Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0]))).toBeNull();
    const jpeg = Buffer.from([0xff, 0xd8, 0xff, 0xe0, 0x00, 0x04, 0, 0, 0xff, 0xc0, 0x00, 0x11, 0x08, 0x01, 0x2c, 0x09, 0x60, 0x03]);
    expect(medidas(jpeg)).toEqual({ alto: 300, ancho: 2400 });
  });
});

describe("documentos por enviar al día", () => {
  it("toman la fecha y el valor vigentes y sueltan lo que ya no está pendiente", async () => {
    const admin = caller(await make("admin@kyverum.com", "admin", 1));
    await admin.peticiones.generar({});
    const [doc] = (await admin.peticiones.lista({ estado: "generado" })).filas;
    expect(doc.comparendos).toBe(6);
    await db().query("UPDATE cartera SET valor_pagar = 900000 WHERE numero = '05001000000000000001'");
    await db().query("UPDATE cartera SET figura = false WHERE numero = '05001000000000000002'");
    const { actualizarArgumentos } = await import("./peticiones");
    expect(await actualizarArgumentos(1)).toMatchObject({ documentos: 1, comparendos: 1, retirados: 1, anulados: 0 });
    const despues = (await admin.peticiones.lista({ estado: "generado" })).filas[0];
    expect(despues).toMatchObject({ comparendos: 5, valor: 600000 * 4 + 900000 });
    await db().query("UPDATE cartera SET figura = false");
    expect(await actualizarArgumentos(1)).toMatchObject({ retirados: 5, anulados: 1 });
    expect((await admin.peticiones.lista({ estado: "generado" })).filas).toHaveLength(0);
  });
});

describe("cifras del tablero que cuadran con su lista", () => {
  it("«En proceso» incluye el cobro coactivo y las vistas de la flota separan lo enviado", async () => {
    const admin = caller(await make("admin@kyverum.com", "admin", 1));
    await admin.peticiones.generar({});
    await db().query("UPDATE peticiones SET created_at = '2026-01-01'");
    const [doc] = (await admin.peticiones.lista({ estado: "generado" })).filas;
    await admin.peticiones.marcarEnviado({ ids: [doc.id], fecha: "2026-02-01", canal: "Correo electrónico" });
    await db().query("UPDATE comparendos SET estado = 'en_cobro' WHERE numero = '05001000000000000001'");
    await db().query("UPDATE comparendos SET estado = 'retirado' WHERE numero = '05001000000000000002'");
    const resumen = await admin.seguimiento.resumen();
    expect((await admin.seguimiento.lista({ estado: "en_proceso" })).total).toBe(resumen.enProceso);
    expect(resumen.enProceso).toBe(5);
    await db().query("INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, valor_pagar, figura) VALUES (1, '05001000000000000099', 'ZZZ999', 'Medellin', 'C02', '2026-10-01', 500000, true)");
    const flota = await admin.flota.resumen();
    expect((await admin.flota.cartera({ ver: "sin_derecho" })).total).toBe(flota.sinDerecho);
    expect((await admin.flota.cartera({ ver: "con_derecho" })).total).toBe(flota.pendientes - flota.sinDerecho);
    // El pendiente con derecho de petición cuyo seguimiento ya no está en proceso se cuenta aparte, y explica la diferencia con «En proceso».
    expect(flota.conDerechoFueraDeProceso).toBe(flota.pendientes - flota.sinDerecho - (await db().query<{ n: number }>("SELECT count(*)::int AS n FROM cartera k JOIN comparendos c ON c.empresa_id = k.empresa_id AND c.numero = k.numero WHERE k.empresa_id = 1 AND k.figura AND c.estado IN ('vigente', 'acuerdo_pago', 'en_cobro')")).rows[0].n);
    // El desglose de los resueltos suma el total: cada uno cae en un solo grupo.
    await db().query("INSERT INTO cartera (empresa_id, numero, placa, secretaria, figura, pago_abierto, salida) VALUES (1, 'R1', 'ZZZ999', 'Medellin', false, 'NO', 'probable_volante'), (1, 'R2', 'ZZZ999', 'Medellin', false, 'NO', NULL), (1, 'R3', 'ZZZ999', 'Medellin', false, 'SI', NULL), (1, 'R4', 'ZZZ999', 'Medellin', false, NULL, NULL)");
    const conResueltos = await admin.flota.resumen();
    expect(conResueltos).toMatchObject({ resueltos: 4, resueltosPagados: 1, resueltosProbables: 1, resueltosSinPago: 1 });
  });
});
