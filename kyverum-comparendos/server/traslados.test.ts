import { afterAll, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import crypto from "node:crypto";
import express from "express";
import fs from "node:fs";
import type { Server } from "node:http";
import type { AddressInfo } from "node:net";
import { sumarHabiles } from "@shared/habiles";
import { elegibilidad, valorConDescuento } from "@shared/traslado";
import { hashPassword } from "./auth/passwords";
import { SESSION_COOKIE, signSession } from "./auth/session";
import { closeDb, db, insertUser, type User } from "./db";
import { SIN_PAPELERIA } from "./papeleria";
import { appRouter } from "./routers";
import { tareasDe } from "./tareas";
import { cartaPdf } from "./trasladoPdf";
import { registerTraslados } from "./traslados";
import type { Context } from "./trpc";

process.env.DATABASE_URL = process.env.TEST_DATABASE_URL ?? "postgres:///comparendos_test";
process.env.SESSION_SECRET = "x".repeat(48);
function caller(user: User, empresaId = 1) {
  const ctx: Context = { req: { ip: "10.0.0.1", socket: {} as never, headers: {} }, res: { cookie: vi.fn() as never, clearCookie: vi.fn() as never }, user, empresaId };
  return appRouter.createCaller(ctx);
}
const make = async (email: string) => insertUser({ email, name: "Persona", role: "superadmin", passwordHash: await hashPassword("Clave-inicial-2026"), mustChangePassword: false, createdBy: null });
const HOY = new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());
const hace = (n: number) => new Date(Date.parse(`${HOY}T00:00:00Z`) - n * 86_400_000).toISOString().slice(0, 10);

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
});
afterAll(async () => { await closeDb(); });

describe("cambio de infractor", () => {
  it("decide si un comparendo se puede trasladar y cuánto descuento queda", () => {
    const base = { electronico: true, figura: true, codigo: "C29", estado: "Pendiente", resolucion: null, coactivo: null, notificacion: "2026-11-03", fecha: "2026-10-20" };
    // Notificado el martes 3/11/2026: el día 11 hábil es el 19/11 (el 16 es festivo) y el 26 hábil, el 11/12.
    expect([sumarHabiles("2026-11-03", 11), sumarHabiles("2026-11-03", 26)]).toEqual(["2026-11-19", "2026-12-11"]);
    expect(elegibilidad(base, "2026-11-12")).toEqual({ elegible: true, motivo: null, tramo: "50", hasta: "2026-11-19", dias: 4, base: "notificacion" });
    expect(elegibilidad(base, "2026-11-19")).toMatchObject({ tramo: "50", dias: 0 });
    expect(elegibilidad(base, "2026-11-20")).toMatchObject({ elegible: true, tramo: "25", hasta: "2026-12-11" });
    expect(elegibilidad(base, "2026-12-14")).toMatchObject({ elegible: true, tramo: "sin_descuento", hasta: null, dias: null });
    expect(elegibilidad({ ...base, notificacion: "1900-01-01" }, "2026-10-22")).toMatchObject({ tramo: "50", base: "infraccion" });
    for (const [cambio, texto] of [[{ figura: false }, "Ya no está pendiente"], [{ electronico: false }, "cámara"], [{ codigo: "D02" }, "seguro obligatorio"], [{ codigo: "c35" }, "seguro obligatorio"], [{ resolucion: "R-1" }, "resolución"], [{ coactivo: "C-1" }, "resolución"], [{ estado: "Sancionado" }, "resolución"], [{ fecha: null }, "fecha"], [{ fecha: "2025-01-01" }, "un año"]] as const) {
      const e = elegibilidad({ ...base, ...cambio }, "2026-11-12");
      expect([cambio, e.elegible, e.motivo?.includes(texto)]).toEqual([cambio, false, true]);
    }
    expect(elegibilidad({ ...base, estado: "Pendiente Curso" }, "2026-11-12").elegible).toBe(true);
    expect([valorConDescuento(633_200, "50"), valorConDescuento(633_200, "25"), valorConDescuento(633_200, "sin_descuento")]).toEqual([316_600, 474_900, 633_200]);
  });

  it("lista los comparendos por situación y lleva el trámite sin guardar datos del conductor", async () => {
    await db().query(
      `INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, fecha_notificacion, estado_comparendo, valor_pagar, valor_infraccion, electronico, figura, numero_resolucion) VALUES
       (1, 'T-NUEVO', 'AAA111', 'Cali', 'C29', $1, $2, 'Pendiente', 600, 600, true, true, NULL),
       (1, 'T-MEDIO', 'AAA111', 'Cali', 'C14', $3, $4, 'Pendiente', 800, 800, true, true, NULL),
       (1, 'T-VIEJO', 'AAA222', 'Bello', 'C29', $5, $5, 'Pendiente', 600, 600, true, true, NULL),
       (1, 'T-SOAT', 'AAA222', 'Bello', 'D02', $1, $2, 'Pendiente', 900, 900, true, true, NULL),
       (1, 'T-RESOL', 'AAA222', 'Bello', 'C29', $1, $2, 'Pendiente', 900, 900, true, true, 'R-9'),
       (1, 'T-VIA', 'AAA222', 'Bello', 'C02', $1, $2, 'Pendiente', 900, 900, false, true, NULL),
       (2, 'T-AJENO', 'ZZZ999', 'Cali', 'C29', $1, $2, 'Pendiente', 600, 600, true, true, NULL)`,
      [hace(4), hace(2), hace(40), hace(25), hace(120)],
    );
    await db().query("INSERT INTO contratos (empresa_id, placa, referencia, desde) VALUES (1, 'AAA111', 'L-100', '2020-01-01')");
    const user = await make("uno@kyverum.com");
    const api = caller(user);
    const inicio = await api.traslados.lista({});
    expect(Object.fromEntries(Object.entries(inicio.cifras).map(([clave, value]) => [clave, value.n]))).toEqual({ con50: 1, con25: 1, sin_descuento: 1, tramite: 0, trasladados: 0, rechazados: 0 });
    expect(inicio.filas[0]).toMatchObject({ numero: "T-NUEVO", contrato: "L-100", tramo: "50", sancion: 600, conDescuento: 300, base: "notificacion", estado: null });
    expect(inicio).toMatchObject({ total: 1, valor: 600, ahorro: 300 });
    expect((await api.traslados.lista({ ver: "con25" })).filas[0]).toMatchObject({ numero: "T-MEDIO", conDescuento: 600 });
    expect((await api.traslados.lista({ ver: "sin_descuento" })).filas[0]).toMatchObject({ numero: "T-VIEJO", tramo: "sin_descuento", dias: null });
    expect((await api.traslados.lista({ q: "l-100" })).total).toBe(1);
    expect((await api.traslados.lista({ q: "bello" })).total).toBe(0);
    expect((await tareasDe(1, true)).find(item => item.clave === "traslado")).toMatchObject({ cifra: 1, valor: 300, href: "/cambio-de-infractor" });
    expect((await api.flota.detalle({ numero: "T-NUEVO" })).traslado).toMatchObject({ elegible: true, tramo: "50", estado: null });
    expect((await api.flota.detalle({ numero: "T-SOAT" })).traslado).toMatchObject({ elegible: false });

    // Solo se registran los comparendos de cámara propios.
    expect(await api.traslados.registrar({ numeros: ["T-NUEVO", "T-MEDIO", "T-VIA", "T-AJENO", "NADA"], estado: "solicitado", nota: "Radicado en línea" })).toEqual({ cambiados: 2 });
    expect(await api.traslados.registrar({ numeros: ["T-MEDIO"], estado: "aceptado" })).toEqual({ cambiados: 1 });
    const tramite = await api.traslados.lista({ ver: "tramite" });
    expect(tramite.filas.map(item => [item.numero, item.estado, item.nota]).sort()).toEqual([["T-MEDIO", "aceptado", "Radicado en línea"], ["T-NUEVO", "solicitado", "Radicado en línea"]]);
    expect((await api.traslados.lista({})).total).toBe(0);
    expect((await tareasDe(1, true)).find(item => item.clave === "traslado")).toBeUndefined();
    // Si el comparendo deja de figurar a nombre de la empresa con la solicitud en curso, se da por trasladado.
    await db().query("UPDATE cartera SET figura = false WHERE numero = 'T-NUEVO'");
    await api.traslados.registrar({ numeros: ["T-MEDIO"], estado: "rechazado" });
    expect((await api.traslados.lista({ ver: "trasladados" })).filas.map(item => [item.numero, item.estado])).toEqual([["T-NUEVO", "trasladado"]]);
    expect((await api.traslados.lista({ ver: "rechazados" })).filas.map(item => item.numero)).toEqual(["T-MEDIO"]);
    expect(await api.traslados.registrar({ numeros: ["T-MEDIO"], estado: "quitar" })).toEqual({ cambiados: 1 });
    expect((await api.traslados.lista({ ver: "con25" })).total).toBe(1);
    expect((await api.flota.detalle({ numero: "T-NUEVO" })).traslado.estado).toBe("solicitado");
    // La otra empresa solo ve lo suyo, y en la base no queda ningún dato del conductor.
    expect((await caller(await make("dos@kyverum.com"), 2).traslados.lista({})).filas.map(item => item.numero)).toEqual(["T-AJENO"]);
    expect((await db().query("SELECT column_name FROM information_schema.columns WHERE table_name = 'traslados' ORDER BY 1")).rows.map(row => row.column_name)).toEqual(["actualizado_at", "actualizado_por", "carta_id", "empresa_id", "estado", "nota", "numero", "solicitado_at", "via"]);
  });

  it("arma la carta con la solicitud de la empresa y la aceptación del conductor, una por autoridad", async () => {
    const fila = (numero: string, secretaria: string) => ({ numero, placa: "AAA111", secretaria, codigo: "C29", fecha: "2026-10-20", notificacion: "2026-11-03", contrato: "L-100", oficial: null, direccion: null, ciudad: null, correo: null });
    const bytes = await cartaPdf({
      empresa: { nombre: "EMPRESA UNO", nit: "890903938", peticionario: { firmante: "Quien Firma", calidad: "Representante legal", ciudad: "Medellín" } },
      comparendos: [fila("T-1", "Cali"), fila("T-2", "Cali"), fila("T-3", "Bello")],
      conductor: { nombre: "Conductor De Prueba", tipo: "CC", documento: "1000000001", licencia: "1000000001", categoria: "B1", correo: "", telefono: "", direccion: "" }, papeleria: SIN_PAPELERIA,
    });
    const pdf = bytes.toString("latin1");
    expect(pdf.slice(0, 5)).toBe("%PDF-");
    expect((pdf.match(/\/Type \/Page\b/g) ?? []).length).toBeGreaterThanOrEqual(2);
  });
});

describe("carta de cambio de infractor guardada con el trámite", () => {
  let server: Server;
  let base = "";
  beforeAll(async () => {
    process.env.PII_KEY = crypto.randomBytes(32).toString("base64");
    const app = express();
    registerTraslados(app);
    server = app.listen(0, "127.0.0.1");
    await new Promise(resolve => server.once("listening", resolve));
    base = `http://127.0.0.1:${(server.address() as AddressInfo).port}`;
  });
  afterAll(async () => { await new Promise(resolve => server.close(resolve)); delete process.env.PII_KEY; });
  const cuenta = async (email: string, role: User["role"], empresaId: number) => {
    const user = await insertUser({ email, name: "Persona", role, passwordHash: await hashPassword("Clave-inicial-2026"), mustChangePassword: false, createdBy: null });
    await db().query("UPDATE users SET empresa_id = $2 WHERE id = $1", [user.id, empresaId]);
    return { user: { ...user, empresaId }, cookie: `${SESSION_COOKIE}=${await signSession({ userId: user.id, tokenVersion: user.tokenVersion })}` };
  };
  const generar = (cookie: string, numeros: string) => fetch(`${base}/api/traslados/carta.pdf`, {
    method: "POST", headers: { cookie, origin: base, "Content-Type": "application/x-www-form-urlencoded" },
    body: new URLSearchParams({ numeros, nombre: "Conductor De Prueba", tipo: "CC", documento: "1000000001", licencia: "1000000001" }),
  });

  it("guarda la carta cifrada, la une al trámite en cualquier orden y solo la abre quien gestiona", async () => {
    await db().query(
      `INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, fecha_notificacion, estado_comparendo, valor_pagar, valor_infraccion, electronico, figura) VALUES
       (1, 'T-PRIMERO', 'AAA111', 'Cali', 'C29', $1, $2, 'Pendiente', 600, 600, true, true),
       (1, 'T-DESPUES', 'AAA222', 'Cali', 'C29', $1, $2, 'Pendiente', 600, 600, true, true)`,
      [hace(4), hace(2)],
    );
    const gestor = await cuenta("gestor@kyverum.com", "admin", 1);
    const api = caller(gestor.user);

    // Primero la carta y después el registro: el trámite queda con la carta.
    const respuesta = await generar(gestor.cookie, "T-PRIMERO");
    expect([respuesta.status, respuesta.headers.get("content-type")]).toEqual([200, "application/pdf"]);
    const original = Buffer.from(await respuesta.arrayBuffer());
    const carta = Number(respuesta.headers.get("x-carta"));
    expect(original.subarray(0, 5).toString()).toBe("%PDF-");
    expect(carta).toBeGreaterThan(0);
    const { rows: [guardada] } = await db().query<{ pdf: Buffer; numeros: string[] }>("SELECT pdf, numeros FROM traslado_cartas WHERE id = $1", [carta]);
    expect(guardada.numeros).toEqual(["T-PRIMERO"]);
    expect(guardada.pdf.subarray(0, 5).toString()).not.toBe("%PDF-");
    expect((await api.traslados.lista({})).filas.find(item => item.numero === "T-PRIMERO")?.carta).toBe(carta);
    await api.traslados.registrar({ numeros: ["T-PRIMERO"], estado: "solicitado" });
    expect((await db().query("SELECT carta_id FROM traslados WHERE numero = 'T-PRIMERO'")).rows[0].carta_id).toBe(carta);
    expect((await api.traslados.lista({ ver: "tramite" })).filas.map(item => [item.numero, item.carta])).toEqual([["T-PRIMERO", carta]]);

    // Primero el registro y después la carta: la carta se une al trámite que ya existía.
    await api.traslados.registrar({ numeros: ["T-DESPUES"], estado: "solicitado" });
    expect((await db().query("SELECT carta_id FROM traslados WHERE numero = 'T-DESPUES'")).rows[0].carta_id).toBeNull();
    const otra = Number((await generar(gestor.cookie, "T-DESPUES")).headers.get("x-carta"));
    expect((await db().query("SELECT carta_id FROM traslados WHERE numero = 'T-DESPUES'")).rows[0].carta_id).toBe(otra);

    // Un cambio de estado posterior no pierde la carta; quitar y volver a registrar la une de nuevo.
    await api.traslados.registrar({ numeros: ["T-PRIMERO"], estado: "aceptado" });
    await api.traslados.registrar({ numeros: ["T-PRIMERO"], estado: "quitar" });
    await api.traslados.registrar({ numeros: ["T-PRIMERO"], estado: "solicitado" });
    expect((await db().query("SELECT carta_id FROM traslados WHERE numero = 'T-PRIMERO'")).rows[0].carta_id).toBe(carta);

    // Se abre de nuevo idéntica, y la lectura queda en auditoría.
    const abierta = await fetch(`${base}/api/traslados/carta/${carta}.pdf`, { headers: { cookie: gestor.cookie } });
    expect(abierta.status).toBe(200);
    expect(Buffer.from(await abierta.arrayBuffer()).equals(original)).toBe(true);
    expect((await db().query("SELECT count(*)::int AS n FROM audit_log WHERE action = 'traslado.carta_abierta'")).rows[0].n).toBe(1);

    // Una cuenta de consulta no la abre, otra empresa no la encuentra y sin sesión no hay carta.
    const consulta = await cuenta("consulta@kyverum.com", "usuario", 1);
    const ajena = await cuenta("ajena@kyverum.com", "admin", 2);
    expect((await fetch(`${base}/api/traslados/carta/${carta}.pdf`, { headers: { cookie: consulta.cookie } })).status).toBe(403);
    expect((await fetch(`${base}/api/traslados/carta/${carta}.pdf`, { headers: { cookie: ajena.cookie } })).status).toBe(404);
    expect((await fetch(`${base}/api/traslados/carta/${carta}.pdf`)).status).toBe(401);
    expect((await fetch(`${base}/api/traslados/carta/abc.pdf`, { headers: { cookie: gestor.cookie } })).status).toBe(404);
  });
});

describe("orden de los estados del cambio de infractor", () => {
  it("no aprueba lo que no se solicitó ni traslada seguro obligatorio", async () => {
    await db().query(
      `INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, fecha_notificacion, estado_comparendo, valor_pagar, valor_infraccion, electronico, figura) VALUES
       (1, 'T-ORDEN', 'AAA111', 'Cali', 'C29', $1, $2, 'Pendiente', 600, 600, true, true),
       (1, 'T-D02', 'AAA111', 'Cali', 'D02', $1, $2, 'Pendiente', 900, 900, true, true)`, [hace(4), hace(2)]);
    const api = caller(await make("orden@kyverum.com"));
    await expect(api.traslados.registrar({ numeros: ["T-ORDEN"], estado: "aprobado" })).rejects.toThrow("no corresponde al estado actual");
    await expect(api.traslados.registrar({ numeros: ["T-D02"], estado: "solicitado" })).rejects.toThrow("no aplica: el seguro obligatorio");
    expect(await api.traslados.registrar({ numeros: ["T-ORDEN"], estado: "solicitado" })).toEqual({ cambiados: 1 });
    await expect(api.traslados.registrar({ numeros: ["T-ORDEN"], estado: "solicitado" })).rejects.toThrow("no corresponde");
    await expect(api.traslados.registrar({ numeros: ["T-ORDEN"], estado: "aprobado" })).rejects.toThrow("no corresponde");
    expect(await api.traslados.registrar({ numeros: ["T-ORDEN"], estado: "aceptado" })).toEqual({ cambiados: 1 });
    expect(await api.traslados.registrar({ numeros: ["T-ORDEN"], estado: "aprobado" })).toEqual({ cambiados: 1 });
    await expect(api.traslados.registrar({ numeros: ["T-ORDEN"], estado: "quitar" })).rejects.toThrow("no corresponde");
    expect(await api.traslados.registrar({ numeros: ["T-ORDEN"], estado: "aceptado" })).toEqual({ cambiados: 1 });
  });
});

