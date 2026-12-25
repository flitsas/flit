import { afterAll, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import fs from "node:fs";
import { hashPassword } from "./auth/passwords";
import { SESSION_COOKIE, verifySession } from "./auth/session";
import { resetThrottle } from "./auth/throttle";
import { closeDb, db, getUserByEmail, getUserById, insertUser, type User } from "./db";
import { appRouter } from "./routers";
import type { Context } from "./trpc";

// Base propia de pruebas: TEST_DATABASE_URL (por defecto, comparendos_test en el PostgreSQL local).
process.env.DATABASE_URL = process.env.TEST_DATABASE_URL ?? "postgres:///comparendos_test";
process.env.SESSION_SECRET = "x".repeat(48);

const KEY = "Clave-inicial-2026";

function caller(user: User | null, ip = "10.0.0.1") {
  const cookies: Record<string, string> = {};
  const ctx: Context = {
    req: { ip, socket: {} as never, headers: {} },
    res: { cookie: vi.fn((name: string, value: string) => { cookies[name] = value; }) as never, clearCookie: vi.fn() as never },
    user,
    empresaId: user ? user.empresaId ?? 1 : null,
  };
  return { api: appRouter.createCaller(ctx), cookies, ctx };
}

async function make(email: string, role: User["role"], extra: { mustChangePassword?: boolean } = {}) {
  return insertUser({ email, name: `Persona ${role}`, role, passwordHash: await hashPassword(KEY), mustChangePassword: extra.mustChangePassword ?? false, createdBy: null });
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
  resetThrottle();
  await db().query("TRUNCATE impuestos, asignaciones, conductores, enlaces_locatario, resumenes_enviados, cursos, pagos_registrados, autoridades, peticion_items, peticiones, cartera, vehiculos, consultas, envios, comparendos, derechos_peticion, importaciones, audit_log, users, empresas RESTART IDENTITY CASCADE");
  await db().query("INSERT INTO empresas (nit, nombre) VALUES ('890903938', 'EMPRESA UNO'), ('900123456', 'EMPRESA DOS')");
});
afterAll(() => closeDb());

describe("ingreso", () => {
  it("entra con la contraseña correcta, abre sesión y deja registro", async () => {
    const root = await make("root@flit.test", "superadmin");
    const { api, cookies } = caller(null);
    await expect(api.auth.login({ email: " ROOT@flit.test ", password: KEY })).resolves.toEqual({ mustChangePassword: false });
    await expect(verifySession(cookies[SESSION_COOKIE])).resolves.toEqual({ userId: root.id, tokenVersion: 0 });
    expect((await getUserById(root.id))?.lastLoginAt).toBeInstanceOf(Date);
    const { rows } = await db().query("SELECT action FROM audit_log");
    expect(rows).toEqual([{ action: "auth.login" }]);
  });

  it("responde igual con clave errada, correo inexistente o cuenta inactiva, y no abre sesión", async () => {
    await make("a@flit.test", "usuario");
    const off = await make("off@flit.test", "usuario");
    await db().query("UPDATE users SET active = false WHERE id = $1", [off.id]);
    for (const [email, password] of [["a@flit.test", "otra-clave-2026"], ["nadie@flit.test", KEY], ["off@flit.test", KEY]]) {
      const { api, cookies } = caller(null);
      await expect(api.auth.login({ email, password })).rejects.toThrow("Correo o contraseña incorrectos.");
      expect(cookies[SESSION_COOKIE]).toBeUndefined();
    }
  });

  it("frena al sexto intento sobre el mismo correo desde la misma dirección, incluso con la clave correcta", async () => {
    await make("a@flit.test", "usuario");
    for (let i = 0; i < 5; i += 1) await expect(caller(null).api.auth.login({ email: "a@flit.test", password: "mala-clave-2026" })).rejects.toThrow("incorrectos");
    await expect(caller(null).api.auth.login({ email: "a@flit.test", password: KEY })).rejects.toThrow("Demasiados intentos");
    await expect(caller(null, "10.0.0.2").api.auth.login({ email: "a@flit.test", password: KEY })).resolves.toBeTruthy();
  });

  it("salir cierra solo esta sesión; «todas» cierra las de los demás dispositivos", async () => {
    const user = await make("a@flit.test", "usuario");
    const one = caller(user);
    await one.api.auth.logout();
    expect(one.ctx.res.clearCookie).toHaveBeenCalled();
    expect((await getUserById(user.id))?.tokenVersion).toBe(0);
    await caller(user).api.auth.logout({ todas: true });
    expect((await getUserById(user.id))?.tokenVersion).toBe(1);
  });
});

describe("contraseña", () => {
  it("quien entra con contraseña temporal solo puede cambiarla", async () => {
    const user = await make("nuevo@flit.test", "admin", { mustChangePassword: true });
    await expect(caller(user).api.ping()).rejects.toThrow("Cambia tu contraseña temporal");
    await expect(caller(user).api.users.list()).rejects.toThrow("Cambia tu contraseña temporal");
    const { api, cookies } = caller(user);
    await api.auth.changePassword({ current: KEY, next: "Nueva-clave-2026" });
    const after = (await getUserById(user.id))!;
    expect(after.mustChangePassword).toBe(false);
    expect(after.tokenVersion).toBe(1);
    await expect(verifySession(cookies[SESSION_COOKIE])).resolves.toEqual({ userId: user.id, tokenVersion: 1 });
    await expect(caller(after).api.ping()).resolves.toEqual({ ok: true });
    await expect(caller(null, "10.0.0.9").api.auth.login({ email: "nuevo@flit.test", password: KEY })).rejects.toThrow("incorrectos");
  });

  it("rechaza la actual errada, una nueva débil y una nueva igual a la actual, sin cambiar nada", async () => {
    const user = await make("a@flit.test", "usuario");
    const { api } = caller(user);
    await expect(api.auth.changePassword({ current: "no-es-2026", next: "Nueva-clave-2026" })).rejects.toThrow("actual no coincide");
    await expect(api.auth.changePassword({ current: KEY, next: "corta1" })).rejects.toThrow("10 caracteres");
    await expect(api.auth.changePassword({ current: KEY, next: KEY })).rejects.toThrow("distinta");
    expect((await getUserById(user.id))?.tokenVersion).toBe(0);
  });
});

describe("usuarios", () => {
  it("sin sesión o con rol usuario no se administra nada", async () => {
    const plain = await make("u@flit.test", "usuario");
    await expect(caller(null).api.users.list()).rejects.toThrow("Inicia sesión");
    await expect(caller(plain).api.users.list()).rejects.toThrow("no administra usuarios");
    await expect(caller(plain).api.users.create({ name: "Otra Persona", email: "x@flit.test", role: "usuario" })).rejects.toThrow("no administra usuarios");
    expect(await getUserByEmail("x@flit.test")).toBeNull();
  });

  it("el superusuario crea una cuenta que entra con la contraseña temporal y debe cambiarla", async () => {
    const root = await make("root@flit.test", "superadmin");
    const result = await caller(root).api.users.create({ name: "  Ana Pérez ", email: "Ana@Flit.test", role: "admin" });
    expect(result.user).toMatchObject({ name: "Ana Pérez", email: "ana@flit.test", role: "admin", active: true, mustChangePassword: true });
    expect(result.temporaryPassword).toMatch(/^[A-Za-z0-9]{14}$/);
    const stored = (await getUserByEmail("ana@flit.test"))!;
    expect(stored.createdBy).toBe(root.id);
    expect(stored.passwordHash).not.toContain(result.temporaryPassword);
    await expect(caller(null).api.auth.login({ email: "ana@flit.test", password: result.temporaryPassword })).resolves.toEqual({ mustChangePassword: true });
    await expect(caller(root).api.users.create({ name: "Ana Dos", email: "ana@flit.test", role: "usuario" })).rejects.toThrow("Ya existe una cuenta");
  });

  it("el administrador solo crea y administra cuentas de rol usuario", async () => {
    const root = await make("root@flit.test", "superadmin");
    const admin = await make("admin@flit.test", "admin");
    const other = await make("admin2@flit.test", "admin");
    const plain = await make("u@flit.test", "usuario");
    const { api } = caller(admin);
    await expect(api.users.create({ name: "Jefe Nuevo", email: "j@flit.test", role: "admin" })).rejects.toThrow("no puede crear");
    await expect(api.users.create({ name: "Jefe Nuevo", email: "j@flit.test", role: "superadmin" })).rejects.toThrow("no puede crear");
    await expect(api.users.update({ id: root.id, active: false })).rejects.toThrow("no puede administrar");
    await expect(api.users.update({ id: other.id, name: "Cambiado" })).rejects.toThrow("no puede administrar");
    await expect(api.users.resetPassword({ id: root.id })).rejects.toThrow("no puede administrar");
    await expect(api.users.update({ id: plain.id, role: "admin" })).rejects.toThrow("no puede asignar");
    expect((await getUserById(root.id))!).toMatchObject({ active: true, tokenVersion: 0 });
    expect((await getUserById(plain.id))!.role).toBe("usuario");
    await expect(api.users.update({ id: plain.id, active: false })).resolves.toMatchObject({ active: false });
    expect(await getUserByEmail("j@flit.test")).toBeNull();
  });

  it("desactivar o cambiar el rol cierra las sesiones; nadie cambia su propio rol ni se desactiva", async () => {
    const root = await make("root@flit.test", "superadmin");
    const plain = await make("u@flit.test", "usuario");
    const { api } = caller(root);
    await api.users.update({ id: plain.id, name: "Nombre Nuevo" });
    expect((await getUserById(plain.id))!).toMatchObject({ name: "Nombre Nuevo", tokenVersion: 0 });
    await api.users.update({ id: plain.id, role: "admin" });
    expect((await getUserById(plain.id))!).toMatchObject({ role: "admin", tokenVersion: 1 });
    await api.users.update({ id: plain.id, active: false });
    expect((await getUserById(plain.id))!).toMatchObject({ active: false, tokenVersion: 2 });
    await expect(api.users.update({ id: root.id, active: false })).rejects.toThrow("propio rol");
    await expect(api.users.update({ id: root.id, role: "usuario" })).rejects.toThrow("propio rol");
    expect((await getUserById(root.id))!).toMatchObject({ role: "superadmin", active: true });
    await expect(api.users.update({ id: 9999, name: "Nadie Existe" })).rejects.toThrow("no existe");
  });

  it("restablecer invalida la contraseña anterior y obliga a cambiar la temporal", async () => {
    const root = await make("root@flit.test", "superadmin");
    const plain = await make("u@flit.test", "usuario");
    const { temporaryPassword } = await caller(root).api.users.resetPassword({ id: plain.id });
    expect((await getUserById(plain.id))!).toMatchObject({ mustChangePassword: true, tokenVersion: 1 });
    await expect(caller(null).api.auth.login({ email: "u@flit.test", password: KEY })).rejects.toThrow("incorrectos");
    await expect(caller(null, "10.0.0.3").api.auth.login({ email: "u@flit.test", password: temporaryPassword })).resolves.toEqual({ mustChangePassword: true });
    await expect(caller(root).api.users.resetPassword({ id: root.id })).rejects.toThrow("Cambiar contraseña");
  });
});

describe("seguimiento", () => {
  async function seed() {
    await db().query(`
      INSERT INTO importaciones (archivo, sha256, filas) VALUES ('prueba.xlsx', 'abc', 4);
      INSERT INTO derechos_peticion (codigo, fecha_envio_inicial) VALUES ('DCI-1', '2025-01-10 12:00-05'), ('DMN-2', '2025-12-30 12:00-05');
      INSERT INTO comparendos (numero, placa, secretaria, codigo_infraccion, descripcion_infraccion, fecha_infraccion, fecha_notificacion, infractor, derecho_id, empresa_id) VALUES
        ('05001000000000000001', 'AAA111', 'MEDELLIN', 'C29', 'Velocidad', '2024-01-05 08:00-05', '2024-01-15', 'BANCO', 1, 1),
        ('11001000000000000002', 'BBB222', 'BOGOTÁ D.C.', 'C14', 'Sitios restringidos', '2021-06-01 08:00-05', NULL, 'BANCO', 2, 1),
        ('11001000000000000003', 'CCC333', 'BOGOTÁ D.C.', 'C29', 'Velocidad', '2025-03-01 08:00-05', '2025-03-09', 'BANCO', 2, 1);
      INSERT INTO envios (comparendo_id, fecha_envio, importacion_id) VALUES (1, '2026-09-21 12:00-05', 1), (1, '2026-10-03 12:00-05', 1), (2, '2026-09-21 12:00-05', 1), (3, '2026-09-21 12:00-05', 1);
    `);
  }

  it("exige sesión con contraseña propia", async () => {
    const temp = await make("t@flit.test", "usuario", { mustChangePassword: true });
    await expect(caller(null).api.seguimiento.resumen()).rejects.toThrow("Inicia sesión");
    await expect(caller(temp).api.seguimiento.lista({})).rejects.toThrow("Cambia tu contraseña temporal");
  });

  it("el resumen cuenta lo que hay en la base y no supone estados", async () => {
    await seed();
    const user = await make("u@flit.test", "usuario");
    const data = await caller(user).api.seguimiento.resumen();
    expect(data).toMatchObject({ comparendos: 3, derechos: 2, envios: 4, secretarias: 2, placas: 3, consultados: 0, sinNotificacion: 1, ultimaConsulta: null });
    expect(data.porEstado).toEqual([{ clave: "sin_consultar", total: 3 }]);
    expect(data.mapa.map(item => [item.clave, item.total, item.exitosos])).toEqual([["BOGOTÁ D.C.", 2, 0], ["MEDELLIN", 1, 0]]);
    expect(data.porMes).toEqual([{ clave: "2025-01", total: 1, exitosos: 0 }, { clave: "2025-12", total: 2, exitosos: 0 }]);
    expect(data).toMatchObject({ exitosos: 0, enProceso: 0, ahorro: 0, corrida: null, ultimas: [] });
    expect(data.porEdad).toEqual([{ clave: "0", total: 1 }, { clave: "1", total: 1 }, { clave: "4", total: 1 }]);
    expect(data.porEnvios).toEqual([{ clave: "1", total: 2 }, { clave: "2", total: 1 }]);
  });

  it("el listado filtra por texto, secretaría, infracción, estado y mes; los comodines son texto", async () => {
    await seed();
    const { api } = caller(await make("u@flit.test", "usuario"));
    const numeros = async (input: Parameters<typeof api.seguimiento.lista>[0]) => (await api.seguimiento.lista(input)).filas.map(row => row.numero.slice(-1));
    expect(await numeros({})).toEqual(["2", "3", "1"]);
    expect(await numeros({ q: "bbb2" })).toEqual(["2"]);
    expect(await numeros({ q: "dci-1" })).toEqual(["1"]);
    expect(await numeros({ q: "%" })).toEqual([]);
    expect(await numeros({ secretaria: "MEDELLIN" })).toEqual(["1"]);
    expect(await numeros({ codigo: "C29" })).toEqual(["3", "1"]);
    expect(await numeros({ mes: "2025-12" })).toEqual(["2", "3"]);
    expect(await numeros({ estado: "retirado" })).toEqual([]);
    expect(await numeros({ estado: "sin_consultar", codigo: "C14" })).toEqual(["2"]);
    expect((await api.seguimiento.lista({ secretaria: "MEDELLIN" })).filas[0]).toMatchObject({ envios: 2, derecho: "DCI-1", placa: "AAA111" });
  });

  it("el detalle trae la línea de tiempo del comparendo y falla si no existe", async () => {
    await seed();
    const { api } = caller(await make("u@flit.test", "usuario"));
    const one = await api.seguimiento.detalle({ id: 1 });
    expect(one).toMatchObject({ numero: "05001000000000000001", fechaNotificacion: "2024-01-15", derecho: "DCI-1", comparendosDelDerecho: 1, estado: "sin_consultar", consultas: [] });
    expect(one.envios).toEqual(["2026-09-21T17:00:00.000Z", "2026-10-03T17:00:00.000Z"]);
    expect(await api.seguimiento.detalle({ id: 2 })).toMatchObject({ fechaNotificacion: null, comparendosDelDerecho: 2 });
    await expect(api.seguimiento.detalle({ id: 99 })).rejects.toThrow("no existe");
  });
});

describe("exitosos y ahorro", () => {
  it("un comparendo que deja de registrarse cuenta como exitoso y su ahorro es el valor de la sanción", async () => {
    await db().query(`
      INSERT INTO importaciones (archivo, sha256, filas) VALUES ('p.xlsx', 'x', 3);
      INSERT INTO derechos_peticion (codigo, fecha_envio_inicial) VALUES ('DCI-1', '2025-01-10 12:00-05');
      INSERT INTO comparendos (numero, placa, secretaria, codigo_infraccion, descripcion_infraccion, fecha_infraccion, infractor, derecho_id, empresa_id, estado, estado_desde, valor, valor_infraccion, consultado_at) VALUES
        ('05001000000000000001', 'AAA111', 'MEDELLIN', 'C29', 'Velocidad', '2024-01-05 08:00-05', 'BANCO', 1, 1, 'retirado', '2025-01-20 12:00-05', NULL, 500000, now()),
        ('05001000000000000002', 'AAA222', 'MEDELLIN', 'C29', 'Velocidad', '2024-03-05 08:00-05', 'BANCO', 1, 1, 'retirado', '2025-01-30 12:00-05', NULL, NULL, now()),
        ('05001000000000000003', 'AAA333', 'MEDELLIN', 'C29', 'Velocidad', '2024-06-05 08:00-05', 'BANCO', 1, 1, 'vigente', now(), 320000, 520000, now()),
        ('05001000000000000004', 'AAA444', 'MEDELLIN', 'H13', 'Otra', '2024-06-05 08:00-05', 'BANCO', 1, 1, 'retirado', '2025-01-25 12:00-05', NULL, NULL, now());
    `);
    const { api } = caller(await make("u@flit.test", "usuario"));
    // Mientras no se sepa si se pagaron, los que dejaron de figurar quedan por confirmar: no son éxito ni ahorro.
    const antes = await api.seguimiento.resumen();
    expect(antes).toMatchObject({ exitosos: 0, porConfirmar: 3, porConfirmarSinPago: 3, ahorro: 0, ahorroPorConfirmar: 1_010_000, diasPromedio: null });
    expect((await api.seguimiento.lista({ estado: "por_confirmar" })).total).toBe(3);
    expect(await api.seguimiento.detalle({ id: 2 })).toMatchObject({ confirmado: false, motivoPorConfirmar: "pago_sin_verificar", ahorro: null, ahorroPorConfirmar: 510000 });
    await db().query("UPDATE comparendos SET pago_abierto = 'NO'");
    const data = await api.seguimiento.resumen();
    // 500.000 propio + 510.000 (mediana de C29 en 2024: 500.000 y 520.000); el H13 no tiene referencia y no suma.
    expect(data).toMatchObject({ exitosos: 3, porConfirmar: 0, enProceso: 1, consultados: 4, ahorro: 1_010_000, ahorroPorConfirmar: 0, exitososSinValor: 1, valorEnProceso: 320000, diasPromedio: 15 });
    expect(data.mapa).toEqual([{ clave: "MEDELLIN", total: 4, exitosos: 3, proceso: 1, ahorro: 1_010_000, valor: 320000 }]);
    const lista = await api.seguimiento.lista({ estado: "retirado" });
    expect(lista).toMatchObject({ total: 3, ahorro: 1_010_000 });
    expect(await api.seguimiento.detalle({ id: 2 })).toMatchObject({ estado: "retirado", ahorro: 510000, valorEstimado: true, valorReferencia: 510000 });
    expect(await api.seguimiento.detalle({ id: 3 })).toMatchObject({ estado: "vigente", ahorro: null, valor: 320000, valorEstimado: false });
    // Con cambio de infractor registrado, o si la consulta por NIT aún lo muestra pendiente, vuelve a quedar por confirmar.
    await db().query("INSERT INTO traslados (empresa_id, numero, estado) VALUES (1, '05001000000000000001', 'solicitado')");
    await db().query("INSERT INTO cartera (empresa_id, numero, placa, secretaria, figura, origen) VALUES (1, '05001000000000000002', 'AAA222', 'MEDELLIN', true, 'nit')");
    expect(await api.seguimiento.resumen()).toMatchObject({ exitosos: 1, porConfirmar: 2, porConfirmarSinPago: 0, ahorro: 0, ahorroPorConfirmar: 1_010_000 });
    expect(await api.seguimiento.detalle({ id: 1 })).toMatchObject({ confirmado: false, motivoPorConfirmar: "traslado" });
    expect(await api.seguimiento.detalle({ id: 2 })).toMatchObject({ confirmado: false, motivoPorConfirmar: "figura_por_nit" });
    // Un cambio de infractor rechazado no cambia nada.
    await db().query("UPDATE traslados SET estado = 'rechazado'");
    expect((await api.seguimiento.detalle({ id: 1 })).confirmado).toBe(true);
  });
});

describe("multiempresa", () => {
  async function seed() {
    await db().query(`
      INSERT INTO derechos_peticion (codigo, fecha_envio_inicial) VALUES ('DCI-A', '2025-01-10 12:00-05'), ('DCI-B', '2025-02-10 12:00-05');
      INSERT INTO comparendos (numero, placa, secretaria, codigo_infraccion, descripcion_infraccion, fecha_infraccion, infractor, derecho_id, empresa_id) VALUES
        ('05001000000000000001', 'AAA111', 'MEDELLIN', 'C29', 'Velocidad', '2024-01-05 08:00-05', 'UNO', 1, 1),
        ('11001000000000000002', 'BBB222', 'CALI', 'C14', 'Sitios', '2024-02-05 08:00-05', 'DOS', 2, 2),
        ('11001000000000000003', 'BBB333', 'CALI', 'C14', 'Sitios', '2024-03-05 08:00-05', 'DOS', 2, 2);
      INSERT INTO vehiculos (empresa_id, placa) VALUES (1, 'AAA111'), (2, 'BBB222');
      INSERT INTO cartera (empresa_id, numero, placa, secretaria, valor_pagar) VALUES (1, '05001000000000000001', 'AAA111', 'Medellin', 100), (2, '11001000000000000002', 'BBB222', 'Cali', 200), (2, '99999000000000000009', 'BBB222', 'Cali', 300);
    `);
  }
  async function userOf(email: string, role: User["role"], empresaId: number | null) {
    return insertUser({ email, name: `Persona ${email}`, role, passwordHash: await hashPassword(KEY), mustChangePassword: false, createdBy: null, empresaId });
  }

  it("una cuenta de empresa solo ve los comparendos, la flota y la cartera de su empresa", async () => {
    await seed();
    const uno = caller(await userOf("uno@flit.test", "usuario", 1)).api;
    const dos = caller(await userOf("dos@flit.test", "usuario", 2)).api;
    expect((await uno.seguimiento.resumen()).comparendos).toBe(1);
    expect((await dos.seguimiento.resumen())).toMatchObject({ comparendos: 2, derechos: 1, secretarias: 1 });
    expect((await uno.seguimiento.lista({})).filas.map(row => row.placa)).toEqual(["AAA111"]);
    expect((await dos.seguimiento.lista({ q: "AAA111" })).total).toBe(0);
    await expect(uno.seguimiento.detalle({ id: 2 })).rejects.toThrow("no existe");
    await expect(dos.seguimiento.detalle({ id: 2 })).resolves.toMatchObject({ placa: "BBB222" });
    expect((await uno.seguimiento.filtros()).secretarias).toEqual(["MEDELLIN"]);
    expect(await uno.flota.resumen()).toMatchObject({ vehiculos: 1, pendientes: 1, valor: 100, sinDerecho: 0 });
    expect(await dos.flota.resumen()).toMatchObject({ vehiculos: 1, pendientes: 2, valor: 500, sinDerecho: 1 });
    expect((await dos.flota.cartera({ ver: "sin_derecho" })).filas.map(row => row.numero)).toEqual(["99999000000000000009"]);
    expect((await uno.flota.vehiculos({})).filas.map(row => row.placa)).toEqual(["AAA111"]);
    expect((await uno.empresas.list()).map(row => row.nombre)).toEqual(["EMPRESA UNO"]);
  });

  it("la plataforma elige la empresa; una cuenta de empresa no puede salir de la suya", async () => {
    await seed();
    const root = await userOf("root@flit.test", "superadmin", null);
    const asTwo = appRouter.createCaller({ req: { ip: "1.1.1.1", socket: {} as never, headers: {} }, res: { cookie: vi.fn() as never, clearCookie: vi.fn() as never }, user: root, empresaId: 2 });
    expect((await asTwo.seguimiento.resumen()).comparendos).toBe(2);
    expect((await asTwo.empresas.list()).length).toBe(2);
    const uno = await userOf("uno@flit.test", "admin", 1);
    await expect(caller(uno).api.empresas.create({ nit: "800.111.222-3", nombre: "Otra" })).rejects.toThrow("Solo la plataforma");
    await expect(asTwo.empresas.create({ nit: "800.111.222-3", nombre: "Flota Tres" })).resolves.toMatchObject({ id: 3 });
    await expect(asTwo.empresas.create({ nit: "800111222", nombre: "Repetida" })).rejects.toThrow("Ya existe una empresa");
  });

  it("el administrador de una empresa solo crea y administra cuentas de su empresa", async () => {
    const adminUno = await userOf("admin1@flit.test", "admin", 1);
    const ajeno = await userOf("ajeno@flit.test", "usuario", 2);
    const propio = (await caller(adminUno).api.users.create({ name: "Nuevo Uno", email: "n1@flit.test", role: "usuario", empresaId: 2 })).user;
    expect(propio.empresaId).toBe(1);
    expect((await caller(adminUno).api.users.list()).map(user => user.email).sort()).toEqual(["admin1@flit.test", "n1@flit.test"]);
    await expect(caller(adminUno).api.users.update({ id: ajeno.id, active: false })).rejects.toThrow("no existe");
    await expect(caller(adminUno).api.users.resetPassword({ id: ajeno.id })).rejects.toThrow("no existe");
    expect((await getUserById(ajeno.id))!.active).toBe(true);
  });

  it("agregar placas a la flota acepta una lista pegada y no duplica", async () => {
    const lector = caller(await userOf("lector@flit.test", "usuario", 1)).api;
    await expect(lector.flota.agregar({ placas: "abc123" })).rejects.toThrow("es de consulta");
    const uno = caller(await userOf("uno@flit.test", "admin", 1)).api;
    await expect(uno.flota.agregar({ placas: "abc123, XYZ987\nabc123;;mal, QWE45F" })).resolves.toEqual({ recibidas: 3, nuevas: 3 });
    await expect(uno.flota.agregar({ placas: "ABC123 NUE111" })).resolves.toEqual({ recibidas: 2, nuevas: 1 });
    await expect(uno.flota.agregar({ placas: "--" })).rejects.toThrow("ninguna placa válida");
    const dos = caller(await userOf("dos@flit.test", "usuario", 2)).api;
    expect((await dos.flota.vehiculos({})).total).toBe(0);
  });
});
