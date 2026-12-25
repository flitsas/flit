import { afterAll, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import fs from "node:fs";
import { recomendar, type DatosRecomendacion } from "@shared/recomendacion";
import { hashPassword } from "./auth/passwords";
import { resetThrottle } from "./auth/throttle";
import { closeDb, db, insertUser, type User } from "./db";
import { appRouter } from "./routers";
import { tareasDe } from "./tareas";
import type { Context } from "./trpc";

process.env.DATABASE_URL = process.env.TEST_DATABASE_URL ?? "postgres:///comparendos_test";
process.env.SESSION_SECRET = "x".repeat(48);

function caller(user: User) {
  const ctx: Context = { req: { ip: "10.0.0.1", socket: {} as never, headers: {} }, res: { cookie: vi.fn() as never, clearCookie: vi.fn() as never }, user, empresaId: user.empresaId ?? 1 };
  return appRouter.createCaller(ctx);
}
const make = async (email: string, role: User["role"]) => insertUser({ email, name: `Persona ${email.split("@")[0]}`, role, passwordHash: await hashPassword("Clave-inicial-2026"), mustChangePassword: false, createdBy: null });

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
  await db().query("TRUNCATE impuestos, asignaciones, conductores, enlaces_locatario, solicitudes_pago, resumenes_enviados, cursos, pagos_registrados, autoridades, peticion_items, peticiones, cartera, vehiculos, consultas, envios, comparendos, derechos_peticion, importaciones, audit_log, users, empresas RESTART IDENTITY CASCADE");
  await db().query("INSERT INTO empresas (nit, nombre) VALUES ('890903938', 'EMPRESA UNO'), ('900123456', 'EMPRESA DOS')");
  await db().query(
    `INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, valor_pagar, electronico) VALUES
       (1, '11001000000000000001', 'AAA111', 'Bogota D.C.', 'C29', '2026-09-01', 600000, true),
       (1, '11001000000000000002', 'AAA222', 'Bogota D.C.', 'C02', '2019-03-01', 400000, false),
       (1, '05001000000000000004', 'AAA444', 'Medellin', 'C29', '2026-09-15', 600000, true),
       (1, '05001000000000000005', 'AAA555', 'Medellin', 'D02', '2026-10-15', 900000, false),
       (2, '11001000000000000009', 'ZZZ999', 'Bogota D.C.', 'C29', '2026-09-01', 600000, true)`,
  );
});
afterAll(() => closeDb());

describe("recomendación por comparendo", () => {
  const base: DatosRecomendacion = { figura: true, argumentos: [], codigo: "C29", enCobro: false, pagoParcial: false, peticion: "ninguna", habiles: null, respondida: false };
  it("ordena la acción por el estado de la gestión y la solidez del caso", () => {
    expect(recomendar({ ...base, figura: false })).toBeNull();
    expect(recomendar({ ...base, argumentos: ["prescripcion", "notificacion"] })).toMatchObject({ accion: "pedir", fuerza: "alta", urgente: false });
    expect(recomendar({ ...base, argumentos: ["culpa", "notificacion"], enCobro: true })).toMatchObject({ accion: "pedir", fuerza: "media", urgente: true });
    expect(recomendar({ ...base, codigo: "D02", argumentos: ["notificacion"] })).toMatchObject({ accion: "evaluar_pago", fuerza: "baja" });
    expect(recomendar({ ...base, codigo: "d02" })).toMatchObject({ accion: "evaluar_pago" });
    expect(recomendar({ ...base, argumentos: ["notificacion"] })).toMatchObject({ accion: "pedir", fuerza: "baja", titulo: "Pedir los documentos" });
    expect(recomendar(base)).toMatchObject({ accion: "esperar", urgente: false });
    // En cobro coactivo y sin argumentos no se dice «sin acción» con la marca de urgente: la acción es revisar el pago.
    expect(recomendar({ ...base, enCobro: true })).toMatchObject({ accion: "evaluar_pago", titulo: "Revisar el cobro coactivo", urgente: true });
    expect(recomendar({ ...base, pagoParcial: true })).toMatchObject({ accion: "reclamar", fuerza: "alta" });
    expect(recomendar({ ...base, argumentos: ["culpa"], peticion: "generada" })).toMatchObject({ accion: "pedir", titulo: "Enviar el derecho de petición" });
    // Enviada: en término se espera; vencida sin respuesta se insiste; respondida vuelve a evaluarse por sus datos.
    expect(recomendar({ ...base, argumentos: ["culpa"], peticion: "enviada", habiles: 4 })).toMatchObject({ accion: "seguir", urgente: false });
    expect(recomendar({ ...base, argumentos: ["culpa"], peticion: "enviada", habiles: -2 })).toMatchObject({ accion: "insistir", urgente: true });
    expect(recomendar({ ...base, argumentos: ["culpa"], peticion: "enviada", habiles: -2, respondida: true })).toMatchObject({ accion: "seguir", titulo: "Revisar la respuesta" });
    // Con el pago aprobado no se recomienda insistir; con el pago registrado, tampoco pagar.
    expect(recomendar({ ...base, argumentos: ["culpa"], peticion: "enviada", habiles: -2, pago: "aprobado" })).toMatchObject({ accion: "seguir", titulo: "Hacer el pago aprobado", urgente: false });
    expect(recomendar({ ...base, codigo: "D02", enCobro: true, pago: "registrado" })).toMatchObject({ accion: "seguir", titulo: "Esperar que se confirme el pago", urgente: false });
  });

  it("la ficha y el listado de la flota traen la recomendación de cada comparendo", async () => {
    const api = caller(await make("admin@flit.test", "admin"));
    expect((await api.flota.detalle({ numero: "11001000000000000002" })).recomendacion).toMatchObject({ accion: "pedir", fuerza: "alta" });
    expect((await api.flota.detalle({ numero: "05001000000000000005" })).recomendacion).toMatchObject({ accion: "evaluar_pago" });
    const lista = await api.flota.cartera({});
    expect(Object.fromEntries(lista.filas.map(row => [row.numero, row.recomendacion?.accion]))).toEqual({
      "11001000000000000001": "pedir", "11001000000000000002": "pedir", "05001000000000000004": "pedir", "05001000000000000005": "evaluar_pago",
    });
    expect(lista.total).toBe(4);
  });
});

describe("aprobaciones", () => {
  it("un documento que supera el valor de la regla no se envía hasta que otra persona lo aprueba", async () => {
    const admin = await make("admin@flit.test", "admin"), otro = await make("otro@flit.test", "admin"), lector = await make("lector@flit.test", "usuario");
    const api = caller(admin);
    await api.peticiones.generar({});
    await db().query("UPDATE peticiones SET created_at = created_at - interval '400 days' WHERE created_at > now() - interval '1 minute'");
    const docs = (await api.peticiones.lista({ estado: "generado" })).filas;
    const bogota = docs.find(row => row.secretaria === "Bogota D.C.")!, medellin = docs.find(row => row.secretaria === "Medellin")!;
    expect([bogota.valor, medellin.valor]).toEqual([1_000_000, 600_000]);
    expect(docs.every(row => !row.espera)).toBe(true);

    await expect(caller(lector).aprobaciones.regla({ desde: 800_000 })).rejects.toThrow("no puede cambiar la regla de aprobación");
    await api.aprobaciones.regla({ desde: 800_000 });
    const estado = await api.aprobaciones.estado();
    expect(estado).toMatchObject({ desde: 800_000, puedeAprobar: true });
    expect(estado.documentos.map(row => [row.id, row.aprobable])).toEqual([[bogota.id, false]]);
    expect((await api.peticiones.lista({ estado: "generado" })).filas.map(row => [row.secretaria, row.espera]).sort()).toEqual([["Bogota D.C.", true], ["Medellin", false]]);
    expect((await tareasDe(1, true)).find(item => item.clave === "aprobar")).toMatchObject({ cifra: 1, href: "/aprobaciones" });
    expect((await tareasDe(1, false)).some(item => item.clave === "aprobar")).toBe(false);

    // Sin aprobación no sale, ni solo ni dentro de un lote: el lote completo se devuelve.
    await expect(api.peticiones.marcarEnviado({ ids: [medellin.id, bogota.id], fecha: "2026-11-10", canal: "Correo electrónico" })).rejects.toThrow("necesita aprobación");
    expect((await db().query("SELECT count(*)::int AS n FROM peticiones WHERE estado = 'enviado'")).rows[0].n).toBe(0);
    // Quien lo generó no lo aprueba; la otra empresa tampoco.
    await expect(api.aprobaciones.aprobarEnvios({ ids: [bogota.id] })).rejects.toThrow("tú mismo generaste");
    await expect(caller({ ...otro, empresaId: 2 }).aprobaciones.aprobarEnvios({ ids: [bogota.id] })).rejects.toThrow();
    await expect(caller(lector).aprobaciones.aprobarEnvios({ ids: [bogota.id] })).rejects.toThrow("no puede aprobar");
    await expect(caller(otro).aprobaciones.aprobarEnvios({ ids: [bogota.id] })).resolves.toEqual({ aprobados: 1 });
    const fila = (await db().query("SELECT aprobado_por, aprobado_at IS NOT NULL AS listo FROM peticiones WHERE id = $1", [bogota.id])).rows[0];
    expect(fila).toEqual({ aprobado_por: otro.id, listo: true });
    expect((await api.aprobaciones.estado()).documentos).toEqual([]);
    await expect(api.peticiones.marcarEnviado({ ids: [medellin.id, bogota.id], fecha: "2026-11-10", canal: "Correo electrónico" })).resolves.toMatchObject({ documentos: 2 });
  });

  it("el superusuario aprueba aunque lo haya generado él, y quitar la regla no libera lo que ya la exigía", async () => {
    const jefe = await make("jefe@flit.test", "superadmin");
    const api = caller(jefe);
    await api.peticiones.generar({});
    await db().query("UPDATE peticiones SET created_at = created_at - interval '400 days' WHERE created_at > now() - interval '1 minute'");
    await api.aprobaciones.regla({ desde: 0 });
    expect((await api.aprobaciones.estado()).documentos.map(row => row.aprobable)).toEqual([true, true]);
    await api.aprobaciones.regla({ desde: null });
    // Quitar la regla no libera los documentos que ya la exigían: así nadie se salta la aprobación aflojándola.
    expect((await api.aprobaciones.estado()).documentos).toHaveLength(2);
    await api.aprobaciones.aprobarEnvios({ ids: (await api.aprobaciones.estado()).documentos.map(row => row.id) });
    const ids = (await api.peticiones.lista({ estado: "generado" })).filas.map(row => row.id);
    await expect(api.peticiones.marcarEnviado({ ids, fecha: "2026-11-10", canal: "Correo electrónico" })).resolves.toMatchObject({ documentos: 2 });
  });

  it("el pago de un comparendo se pide una sola vez y lo decide otra persona", async () => {
    const admin = await make("admin@flit.test", "admin"), lector = await make("lector@flit.test", "usuario");
    const pide = caller(lector), decide = caller(admin);
    await expect(pide.aprobaciones.solicitarPago({ numero: "11001000000000000009" })).rejects.toThrow("no está pendiente");
    await pide.aprobaciones.solicitarPago({ numero: "05001000000000000005", motivo: "El propietario responde por el seguro." });
    await expect(decide.aprobaciones.solicitarPago({ numero: "05001000000000000005" })).rejects.toThrow("ya tiene una solicitud");
    expect((await pide.flota.detalle({ numero: "05001000000000000005" })).solicitudPago).toBe("pendiente");
    const estado = await decide.aprobaciones.estado();
    expect(estado.pagos).toMatchObject([{ numero: "05001000000000000005", placa: "AAA555", valor: 900_000, aprobable: true, autor: "Persona lector" }]);
    expect((await pide.aprobaciones.estado()).puedeAprobar).toBe(false);
    await expect(pide.aprobaciones.decidirPago({ id: estado.pagos[0].id, aprobar: true })).rejects.toThrow("no puede aprobar");
    // Rechazada: se puede volver a pedir. Aprobada: queda en el historial y no se pide de nuevo.
    await decide.aprobaciones.decidirPago({ id: estado.pagos[0].id, aprobar: false, nota: "Primero el derecho de petición." });
    await expect(decide.aprobaciones.decidirPago({ id: estado.pagos[0].id, aprobar: true })).rejects.toThrow("ya fue decidida");
    // Quien pidió el pago ve en la ficha la decisión y la nota.
    expect((await pide.flota.detalle({ numero: "05001000000000000005" })).decisionPago).toMatchObject({ estado: "rechazada", nota: "Primero el derecho de petición.", quien: "Persona admin" });
    await decide.aprobaciones.solicitarPago({ numero: "05001000000000000005" });
    const propia = (await decide.aprobaciones.estado()).pagos[0];
    expect(propia.aprobable).toBe(false);
    await expect(decide.aprobaciones.decidirPago({ id: propia.id, aprobar: true })).rejects.toThrow("solicitud tuya");
    await caller(await make("otro@flit.test", "admin")).aprobaciones.decidirPago({ id: propia.id, aprobar: true });
    const fin = await decide.aprobaciones.estado();
    expect(fin.pagos).toEqual([]);
    expect(fin.recientes.map(row => row.estado)).toEqual(["aprobada", "rechazada"]);
    const aprobada = await decide.flota.detalle({ numero: "05001000000000000005" });
    expect(aprobada).toMatchObject({ solicitudPago: "aprobada", decisionPago: { estado: "aprobada" }, recomendacion: { titulo: "Hacer el pago aprobado" } });
    // Registrado el pago por la empresa, la ficha lo dice y ya no se recomienda pagarlo.
    await decide.pagos.registrar({ texto: "05001000000000000005 10/11/2026 900000" });
    expect(await decide.flota.detalle({ numero: "05001000000000000005" })).toMatchObject({ pagoRegistrado: { fecha: "2026-11-10", valor: 900_000 }, recomendacion: { accion: "seguir", urgente: false } });
    await expect(pide.aprobaciones.solicitarPago({ numero: "05001000000000000005" })).rejects.toThrow("ya tiene una solicitud");
  });
});
