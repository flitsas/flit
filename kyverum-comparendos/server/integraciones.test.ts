import { afterAll, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import express from "express";
import fs from "node:fs";
import type { AddressInfo } from "node:net";
import type { Server } from "node:http";
import { registerApiPublica } from "./apiPublica";
import { hashPassword } from "./auth/passwords";
import { resetThrottle } from "./auth/throttle";
import { despachar, destinoSeguro, esPublica, eventosDesde, firmar } from "./avisos";
import { closeDb, db, insertUser, type User } from "./db";
import { appRouter } from "./routers";
import type { Context } from "./trpc";

process.env.DATABASE_URL = process.env.TEST_DATABASE_URL ?? "postgres:///comparendos_test";
process.env.SESSION_SECRET = "x".repeat(48);

function caller(user: User) {
  const ctx: Context = { req: { ip: "10.0.0.1", socket: {} as never, headers: {} }, res: { cookie: vi.fn() as never, clearCookie: vi.fn() as never }, user, empresaId: user.empresaId ?? 1 };
  return appRouter.createCaller(ctx);
}
const make = async (email: string, role: User["role"]) => insertUser({ email, name: `Persona ${email.split("@")[0]}`, role, passwordHash: await hashPassword("Clave-inicial-2026"), mustChangePassword: false, createdBy: null });

let server: Server, base = "";
const api = (path: string, clave: string, init: RequestInit = {}) => fetch(`${base}${path}`, { ...init, headers: { Authorization: `Bearer ${clave}`, "Content-Type": "application/json", ...(init.headers ?? {}) } });

beforeAll(async () => {
  await db().query("DROP VIEW IF EXISTS comparendos_valor");
  await db().query("DROP FUNCTION IF EXISTS clave_autoridad(text) CASCADE");
  await db().query("DROP FUNCTION IF EXISTS pago_conocido(integer, text) CASCADE");
  await db().query("DROP TABLE IF EXISTS pesv_config, pesv_pasos, pesv_metas, pesv_actividades, pesv_mediciones, pesv_hallazgos, siniestros, mantenimientos, lecturas_odometro, papeleria_versiones, sede_credenciales, traslado_conductores, traslado_preparados, traslado_cartas, impuestos, asignaciones, conductores, enlaces_locatario, sesiones_cerradas, traslados, empresa_papeleria, contratos, recobros, camaras_autorizadas, camaras_cargas, api_claves, avisos, solicitudes_pago, resumenes_enviados, peticion_insistencias, cursos, pagos_registrados CASCADE");
  await db().query("DROP TABLE IF EXISTS autoridades, peticion_items, peticiones, cartera, vehiculos, consultas, corridas, envios, comparendos, derechos_peticion, importaciones, audit_log, users, empresas CASCADE");
  for (const file of fs.readdirSync("migrations").sort()) await db().query(fs.readFileSync(`migrations/${file}`, "utf8"));
  const app = express();
  registerApiPublica(app);
  server = app.listen(0, "127.0.0.1");
  await new Promise(resolve => server.once("listening", resolve));
  base = `http://127.0.0.1:${(server.address() as AddressInfo).port}`;
});
beforeEach(async () => {
  resetThrottle();
  await db().query("TRUNCATE impuestos, asignaciones, conductores, enlaces_locatario, api_claves, avisos, solicitudes_pago, resumenes_enviados, cursos, pagos_registrados, autoridades, peticion_items, peticiones, cartera, vehiculos, consultas, envios, comparendos, derechos_peticion, importaciones, audit_log, users, empresas RESTART IDENTITY CASCADE");
  await db().query("INSERT INTO empresas (nit, nombre) VALUES ('890903938', 'EMPRESA UNO'), ('900123456', 'EMPRESA DOS')");
  await db().query(
    `INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, valor_pagar, electronico, primera_vez) VALUES
       (1, '11001000000000000001', 'AAA111', 'Bogota D.C.', 'C29', '2026-09-01', 600000, true, now() - interval '3 days'),
       (1, '11001000000000000002', 'AAA222', 'Bogota D.C.', 'C02', '2019-03-01', 400000, false, now() - interval '3 days'),
       (2, '11001000000000000009', 'ZZZ999', 'Bogota D.C.', 'C29', '2026-09-01', 600000, true, now() - interval '3 days')`,
  );
  await db().query("INSERT INTO vehiculos (empresa_id, placa) VALUES (1, 'AAA111'), (1, 'AAA222'), (2, 'ZZZ999')");
});
afterAll(async () => { await new Promise(resolve => server.close(resolve)); await closeDb(); });

describe("API de la empresa", () => {
  it("una clave solo ve su empresa, se muestra una vez y deja de servir al revocarla", async () => {
    const admin = await make("admin@flit.test", "admin");
    const trpc = caller(admin);
    await expect(caller(await make("lector@flit.test", "usuario")).integraciones.crearClave({ nombre: "Cartera" })).rejects.toThrow("no administra");
    const { clave, prefijo } = await trpc.integraciones.crearClave({ nombre: "Sistema de cartera" });
    expect(clave).toMatch(/^cmp_[A-Za-z0-9_-]{40}$/);
    // En la base queda la huella, nunca la clave.
    const guardada = (await db().query("SELECT prefijo, huella FROM api_claves")).rows[0];
    expect(guardada.prefijo).toBe(prefijo);
    expect(JSON.stringify(guardada)).not.toContain(clave.slice(12));
    expect((await trpc.integraciones.estado()).claves).toMatchObject([{ nombre: "Sistema de cartera", prefijo, escritura: false, revocada: null }]);

    const sinClave = await fetch(`${base}/api/v1/comparendos`);
    expect(sinClave.status).toBe(401);
    expect((await sinClave.json()).error).toMatch(/^Falta la clave/);
    const mala = await api("/api/v1/comparendos", "cmp_noexisteestaclaveenningunaparte000000");
    expect(mala.status).toBe(401);
    expect((await mala.json()).error).toBe("Clave inválida o revocada.");
    const lista = await (await api("/api/v1/comparendos", clave)).json();
    expect(lista).toMatchObject({ total: 2, pagina: 1 });
    expect(lista.comparendos.map((item: { numero: string }) => item.numero).sort()).toEqual(["11001000000000000001", "11001000000000000002"]);
    expect(lista.comparendos[0]).toMatchObject({ pendiente: true, autoridad: "Bogota D.C.", derecho_peticion: null });
    // Lo que se entrega no dice de dónde sale el dato.
    expect(Object.keys(lista.comparendos[0])).not.toEqual(expect.arrayContaining(["origen", "senales", "fuente"]));
    expect((await (await api("/api/v1/comparendos?placa=aaa222", clave)).json()).total).toBe(1);
    for (const malo of ["placa=ZZ", "placa=NLW337-", "desde=12/11/2026", "desde=2026-02-30", "estado=xyz", "pagina=abc", "pagina=0"]) expect([malo, (await api(`/api/v1/comparendos?${malo}`, clave)).status]).toEqual([malo, 400]);
    expect((await api("/api/v1/vehiculos?pagina=-1", clave)).status).toBe(400);
    expect((await (await api("/api/v1/comparendos?estado=resueltos", clave)).json()).total).toBe(0);
    expect((await (await api("/api/v1/vehiculos", clave)).json()).vehiculos).toEqual([
      { placa: "AAA111", comparendos_pendientes: 1, valor_por_pagar: 600000, ultima_verificacion: null, vence_seguro_obligatorio: null, vence_tecnico_mecanica: null },
      { placa: "AAA222", comparendos_pendientes: 1, valor_por_pagar: 400000, ultima_verificacion: null, vence_seguro_obligatorio: null, vence_tecnico_mecanica: null },
    ]);
    expect((await (await api("/api/v1/peticiones", clave)).json()).total).toBe(0);
    expect((await trpc.integraciones.estado()).claves[0].uso).not.toBeNull();

    // Una clave de consulta no carga vehículos; una de escritura sí, sin repetir y descartando lo que no es placa.
    const cuerpo = JSON.stringify({ placas: ["bbb111", "AAA111", "BBB222", "no es placa", 7] });
    expect((await api("/api/v1/vehiculos", clave, { method: "POST", body: cuerpo })).status).toBe(403);
    const { clave: escribe } = await trpc.integraciones.crearClave({ nombre: "Carga de flota", escritura: true });
    expect(await (await api("/api/v1/vehiculos", escribe, { method: "POST", body: cuerpo })).json()).toEqual({ recibidas: 5, validas: 3, nuevas: 2, rechazadas: ["NO ES PLACA", ""] });
    expect((await db().query("SELECT count(*)::int AS n FROM vehiculos WHERE empresa_id = 1")).rows[0].n).toBe(4);
    expect((await api("/api/v1/vehiculos", escribe, { method: "POST", body: "{}" })).status).toBe(400);

    const [consulta] = (await trpc.integraciones.estado()).claves.filter(item => item.prefijo === prefijo);
    await trpc.integraciones.revocarClave({ id: consulta.id });
    expect((await api("/api/v1/comparendos", clave)).status).toBe(401);
    await expect(caller({ ...admin, empresaId: 2 }).integraciones.revocarClave({ id: consulta.id })).rejects.toThrow("no existe");
  });
});

describe("avisos al sistema de la empresa", () => {
  it("solo acepta direcciones https públicas", async () => {
    for (const ip of ["127.0.0.1", "10.1.2.3", "172.20.0.1", "192.168.1.1", "169.254.169.254", "100.64.0.1", "0.0.0.0", "::1", "fd00::1", "fe80::1", "::ffff:127.0.0.1", "::ffff:10.0.0.1", "no-es-ip"]) expect([ip, esPublica(ip)]).toEqual([ip, false]);
    for (const ip of ["8.8.8.8", "2.24.194.44", "2606:4700:4700::1111", "::ffff:8.8.8.8"]) expect([ip, esPublica(ip)]).toEqual([ip, true]);
    await expect(destinoSeguro("http://ejemplo.com/avisos")).rejects.toThrow("https://");
    await expect(destinoSeguro("https://usuario:clave@ejemplo.com/")).rejects.toThrow("https://");
    await expect(destinoSeguro("https://ejemplo.com:8443/")).rejects.toThrow("puerto normal");
    await expect(destinoSeguro("https://127.0.0.1/")).rejects.toThrow("nombre de dominio");
    await expect(destinoSeguro("https://[::1]/")).rejects.toThrow("nombre de dominio");
    await expect(destinoSeguro("https://localhost/avisos")).rejects.toThrow("servidor público");
    await expect(caller(await make("admin@flit.test", "admin")).integraciones.crearAviso({ url: "https://localhost/avisos" })).rejects.toThrow("servidor público");
  });

  it("pausar, reanudar y quitar una dirección de avisos queda en auditoría", async () => {
    const admin = await make("admin@flit.test", "admin");
    const trpc = caller(admin);
    const { rows: [aviso] } = await db().query<{ id: number }>("INSERT INTO avisos (empresa_id, url, secreto, creado_por) VALUES (1, 'https://cartera.example/avisos', 's', $1) RETURNING id", [admin.id]);
    await trpc.integraciones.activarAviso({ id: aviso.id, activo: false });
    await trpc.integraciones.activarAviso({ id: aviso.id, activo: true });
    await trpc.integraciones.quitarAviso({ id: aviso.id });
    const { rows } = await db().query<{ action: string; detail: Record<string, unknown> }>("SELECT action, detail FROM audit_log WHERE action LIKE 'aviso.%' ORDER BY id");
    expect(rows).toEqual([
      { action: "aviso.paused", detail: { empresa: 1, aviso: aviso.id, host: "cartera.example" } },
      { action: "aviso.resumed", detail: { empresa: 1, aviso: aviso.id, host: "cartera.example" } },
      { action: "aviso.deleted", detail: { empresa: 1, aviso: aviso.id, host: "cartera.example" } },
    ]);
  });

  it("entrega en orden lo ocurrido después del registro, firmado, y no lo repite", async () => {
    const admin = await make("admin@flit.test", "admin");
    await db().query("INSERT INTO avisos (empresa_id, url, secreto, creado_por, desde) VALUES (1, 'https://cartera.example/avisos', 'secreto-de-prueba', $1, now() - interval '1 day')", [admin.id]);
    const recibidos: { url: string; secreto: string; cuerpo: string }[] = [];
    const enviar = async (url: string, secreto: string, cuerpo: string) => { recibidos.push({ url, secreto, cuerpo }); };
    // Lo anterior al registro no se avisa.
    expect(await despachar(enviar)).toBe(0);

    await db().query(
      `INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, valor_pagar, primera_vez) VALUES
         (1, '05001000000000000007', 'AAA111', 'Medellin', 'C29', '2026-11-01', 700000, now() - interval '2 hours'),
         (2, '05001000000000000008', 'ZZZ999', 'Medellin', 'C29', '2026-11-01', 700000, now() - interval '2 hours'),
         (1, '05001000000000000010', 'AAA222', 'Medellin', 'C29', '2026-11-01', 700000, now())`,
    );
    await db().query("UPDATE cartera SET figura = false, dejo_de_figurar_at = now() - interval '1 hour', pago_abierto = 'SI' WHERE numero = '11001000000000000002'");
    expect(await despachar(enviar)).toBe(2);
    expect(recibidos).toHaveLength(1);
    const { eventos } = JSON.parse(recibidos[0].cuerpo);
    expect(eventos.map((item: { tipo: string; datos: { numero: string } }) => [item.tipo, item.datos.numero])).toEqual([["comparendo.nuevo", "05001000000000000007"], ["comparendo.resuelto", "11001000000000000002"]]);
    expect(eventos[1].datos.pagado).toBe(true);
    expect(firmar(recibidos[0].secreto, recibidos[0].cuerpo)).toMatch(/^[0-9a-f]{64}$/);
    // Lo de hace un instante espera el margen; lo ya entregado no vuelve a salir.
    expect(await despachar(enviar)).toBe(0);
    expect((await db().query("SELECT entregados, fallos, ultimo_ok_at IS NOT NULL AS ok FROM avisos")).rows[0]).toEqual({ entregados: 2, fallos: 0, ok: true });

    // Si el otro sistema falla, el punto de avance no se mueve y se reintenta en la vuelta siguiente.
    await db().query("UPDATE cartera SET primera_vez = now() - interval '10 minutes' WHERE numero = '05001000000000000010'");
    expect(await despachar(async () => { throw new Error("respondió 500"); })).toBe(0);
    expect((await db().query("SELECT fallos, ultimo_error, activo FROM avisos")).rows[0]).toEqual({ fallos: 1, ultimo_error: "respondió 500", activo: true });
    expect(await despachar(enviar)).toBe(1);
    expect(JSON.parse(recibidos[1].cuerpo).eventos[0].datos.numero).toBe("05001000000000000010");
  });

  it("un mismo instante no se parte entre dos lotes, y el envío y la respuesta de una petición avisan", async () => {
    await db().query("INSERT INTO cartera (empresa_id, numero, placa, secretaria, primera_vez) SELECT 1, 'LOTE' || lpad(g::text, 6, '0'), 'AAA111', 'Cali', now() - interval '1 hour' FROM generate_series(1, 250) g");
    const desde = new Date(Date.now() - 86_400_000);
    const lote = await eventosDesde(1, desde);
    expect(lote.eventos).toHaveLength(250);
    expect((await eventosDesde(1, lote.hasta!)).eventos).toHaveLength(0);

    const trpc = caller(await make("jefe@flit.test", "superadmin"));
    await trpc.peticiones.generar({});
    await db().query("UPDATE peticiones SET created_at = created_at - interval '400 days' WHERE created_at > now() - interval '1 minute'");
    const [doc] = (await trpc.peticiones.lista({ estado: "generado" })).filas;
    await trpc.peticiones.marcarEnviado({ ids: [doc.id], fecha: "2026-11-10", canal: "Correo electrónico", radicado: "RAD-9" });
    await trpc.peticiones.registrarRespuesta({ id: doc.id, fecha: "2026-11-11", sentido: "favorable", nota: "" });
    await db().query("UPDATE peticiones SET envio_registrado_at = now() - interval '5 minutes', respuesta_registrada_at = now() - interval '4 minutes'");
    const tipos = (await eventosDesde(1, lote.hasta!)).eventos.map(item => [item.tipo, item.datos.codigo, item.datos.sentido ?? item.datos.radicado]);
    expect(tipos).toEqual([["peticion.enviada", doc.codigo, "RAD-9"], ["peticion.respondida", doc.codigo, "favorable"]]);
  });
});
