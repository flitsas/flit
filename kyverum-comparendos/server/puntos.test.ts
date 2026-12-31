import { afterAll, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import fs from "node:fs";
import { PassThrough } from "node:stream";
import type { Response } from "express";
import type { Ubicacion } from "@shared/autorizacion";
import { deFuente } from "@shared/autorizacionFuente";
import { parecido, puntoDe } from "@shared/lugar";
import { hashPassword } from "./auth/passwords";
import { guardarRegistro, olvidarRegistro } from "./camaras";
import { closeDb, db, insertUser, type User } from "./db";
import { papeleriaDe, tipoDeImagen } from "./papeleria";
import { peticionPdf } from "./peticionPdf";
import { olvidarPuntos } from "./puntos";
import { appRouter } from "./routers";
import { tareasDe } from "./tareas";
import type { Context } from "./trpc";

process.env.DATABASE_URL = process.env.TEST_DATABASE_URL ?? "postgres:///comparendos_test";
process.env.SESSION_SECRET = "x".repeat(48);
function caller(user: User, empresaId = 1) {
  const ctx: Context = { req: { ip: "10.0.0.1", socket: {} as never, headers: {} }, res: { cookie: vi.fn() as never, clearCookie: vi.fn() as never }, user, empresaId };
  return appRouter.createCaller(ctx);
}
const make = async (email: string, role: User["role"]) => insertUser({ email, name: "Persona", role, passwordHash: await hashPassword("Clave-inicial-2026"), mustChangePassword: false, createdBy: null });
const u = (id: number, extra: Partial<Ubicacion>): Ubicacion => ({
  id, solicitud: `SOL${id}`, codigoUnico: `CU${id}`, departamento: "ANTIOQUIA", municipio: "MEDELLIN", jurisdiccion: "Municipal", solicitante: "SECRETARIA DE MOVILIDAD DE MEDELLIN", direccion: `Calle ${id}`, codigo: null,
  tecnologia: "Radar", estadoOperacion: "Operando", infracciones: [], aprobada: "2020-01-10", inicio: "2020-03-01", vence: "2030-01-09", prorroga: null, latitud: 6.2 + id / 100, longitud: -75.6, velocidad: "50", ...extra,
});
const PNG = Buffer.from("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==", "base64");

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
  olvidarRegistro(); olvidarPuntos();
});
afterAll(async () => { await closeDb(); });

describe("puntos de fotodetección", () => {
  it("toma del registro las coordenadas y la velocidad, y descarta las imposibles", () => {
    const { ubicaciones } = deFuente({ results: [{ codigo_solicitud: "S1", departamento: "ANTIOQUIA", municipio: "MEDELLIN", ubicaciones: [
      { id: 1, latitud: 6.2433, longitud: -75.6025, velocidad_maxima_permitida: "60" }, { id: 2, latitud: 0, longitud: 75.6, velocidad_maxima_permitida: "None" }, { id: 3, latitud: 62.4, longitud: -756 },
    ] }] });
    expect(ubicaciones.map(item => [item.latitud, item.longitud, item.velocidad])).toEqual([[6.2433, -75.6025, "60"], [null, null, null], [null, null, null]]);
  });

  it("reconoce el punto por el lugar de la infracción aunque esté escrito distinto", () => {
    const puntos = [{ direccion: "Autopista Sur por Calle 4 Sur, calzada occidental (vía distribuidora), sentido norte - sur" }, { direccion: "Av. Regional por Calle 17A Sur calzada oriental, sentido sur - norte" }, { direccion: "Av. Regional por Calle 18 calzada occidental, sentido sur - norte" }, { direccion: "Carrera 52 Calle 85" }];
    expect(puntoDe("AUT SUR CL 4 SUR OCCIDENTAL", puntos)).toBe(puntos[0]);
    expect(puntoDe("AV REGIONAL CON CLL 17A SUR", puntos)).toBe(puntos[1]);
    expect(puntoDe("CR 52 CL 85", puntos)).toBe(puntos[3]);
    // Sin número en común, o con dos puntos igual de parecidos, no se atribuye.
    expect(puntoDe("AVENIDA REGIONAL", puntos)).toBeNull();
    expect(puntoDe("CALLE 99 CON CARRERA 1", puntos)).toBeNull();
    expect(puntoDe("AV REGIONAL SENTIDO SUR NORTE CALZADA", [puntos[1], puntos[2]])).toBeNull();
    expect(parecido("", "Calle 1")).toBe(0);
    // Casos del QA: misma palabra y número, pero otra vía, otro número o sin sentido.
    const qa = (lugar: string, direccion: string) => puntoDe(lugar, [{ direccion }]);
    expect(qa("KM 19 VIA BOGOTA - CHIA", "Vía Guaymaral_47CN19 Chía–Balsa (Límite Bogotá) a 0.657 KM del puente")).toBeNull();
    expect(qa("CALLE 80 AVENIDA 35", "Avenida 80 por Calle 35")).toBeNull();
    expect(qa("CL 100 CR 40", "Calle 10 por Carrera 40")).toBeNull();
    expect(qa("CL 10 CR 43", "Carrera 43F")).toBeNull();
    expect(qa("CR 52 CL 12", "Calle 12 Sur")).toBeNull();
    expect(qa("CL 17 A SUR CR 48", "Calle 17A Sur con Carrera 48")).not.toBeNull();
  });

  it("agrupa los comparendos de cámara por autoridad y los atribuye a sus puntos", async () => {
    const client = await db().connect();
    try { await guardarRegistro(client, [u(1, { infracciones: ["C29"] }), u(2, {}), u(3, { municipio: "BELLO", solicitante: "SECRETARIA DE BELLO" })], new Date("2026-11-12T10:00:00Z")); } finally { client.release(); }
    await db().query(
      `INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, descripcion_infraccion, fecha_comparendo, valor_pagar, valor_infraccion, electronico, figura, nro_coactivo, senales) VALUES
       (1, 'M-1', 'AAA111', 'Medellin', 'C29', 'Exceso de velocidad', '2026-09-01', 700, 600, true, true, 'COA-1', '{}'),
       (1, 'M-2', 'AAA111', 'Medellin', 'C29', 'Exceso de velocidad', '2026-09-02', 700, 600, true, true, NULL, '{"impreso": true}'),
       (1, 'M-3', 'AAA222', 'Medellin', 'D04', 'Semáforo en rojo', '2026-10-02', 900, 800, true, false, NULL, '{}'),
       (1, 'B-1', 'AAA222', 'Bello', 'C29', 'Exceso de velocidad', '2026-10-05', 700, 600, true, true, NULL, '{}'),
       (1, 'O-1', 'AAA333', 'Obando', 'C29', 'Exceso de velocidad', '2026-10-05', 700, 600, true, true, NULL, '{}'),
       (1, 'V-1', 'AAA333', 'Medellin', 'C02', 'En vía', '2026-10-05', 500, 500, false, true, NULL, '{}'),
       (2, 'X-1', 'ZZZ999', 'Medellin', 'C29', 'Exceso de velocidad', '2026-10-05', 700, 600, true, true, NULL, '{}')`,
    );
    const api = caller(await make("uno@kyverum.com", "superadmin"));
    const r = await api.puntos.resumen();
    expect(r).toMatchObject({ total: 5, valor: 3200, placas: 3, puntos: 3 });
    expect(r.autoridades.map(item => [item.clave, item.total, item.pendientes, item.puntos, item.sinPunto])).toEqual([["Medellin", 3, 2, 2, 0], ["Bello", 1, 1, 1, 0], ["Obando", 1, 1, 0, 1]]);
    // C29 en Medellín: dos puntos lo podían detectar (uno lo lista, el otro no restringe). D04: solo el punto sin lista.
    expect(r.destacados.map(item => [item.autoridad, item.direccion, item.seguros, item.estimado, item.latitud])).toEqual([["Medellin", "Calle 2", 1, 2, 6.22], ["Medellin", "Calle 1", 0, 1, 6.21], ["Bello", "Calle 3", 1, 1, 6.23]]);
    const m = (await api.puntos.autoridad({ clave: "Medellin" }))!;
    expect(m.infracciones).toEqual([{ codigo: "C29", n: 2, descripcion: "Exceso de velocidad" }, { codigo: "D04", n: 1, descripcion: "Semáforo en rojo" }]);
    expect(m.vehiculos).toEqual([{ placa: "AAA111", n: 2 }, { placa: "AAA222", n: 1 }]);
    expect(m.meses).toHaveLength(12);
    expect(await api.puntos.autoridad({ clave: "No existe" })).toBeNull();
    // Con el lugar de la infracción, el comparendo va completo a su punto y deja de repartirse.
    expect(r.conLugar).toBe(0);
    await db().query("UPDATE cartera SET direccion = 'CL 1' WHERE numero = 'M-1'");
    await db().query("UPDATE camaras_autorizadas SET direccion = 'Calle 1 con Carrera 80' WHERE id = 1");
    await db().query("UPDATE camaras_autorizadas SET direccion = 'Avenida 33 con Carrera 65' WHERE id = 2");
    await db().query("UPDATE cartera SET direccion = 'CL 1 CON CR 80' WHERE numero = 'M-1'");
    olvidarRegistro(); olvidarPuntos();
    const conLugar = await api.puntos.resumen();
    expect(conLugar.conLugar).toBe(1);
    expect(conLugar.destacados.filter(item => item.autoridad === "Medellin").map(item => [item.direccion, item.seguros, item.estimado]).sort()).toEqual([["Avenida 33 con Carrera 65", 1, 1.5], ["Calle 1 con Carrera 80", 1, 1.5]]);

    // El «Ver» de cobro coactivo y el de pago en curso llevan a una lista que sí filtra.
    const tareas = await tareasDe(1, true);
    expect(tareas.find(item => item.clave === "cobro")).toMatchObject({ cifra: 1, href: "/flota?ver=cobro" });
    expect(tareas.find(item => item.clave === "enPago")).toMatchObject({ cifra: 1, href: "/flota?ver=en_pago" });
    expect((await api.flota.cartera({ ver: "cobro" })).filas.map(item => item.numero)).toEqual(["M-1"]);
    expect((await api.flota.cartera({ ver: "en_pago" })).filas.map(item => item.numero)).toEqual(["M-2"]);
    expect((await api.flota.cartera({})).total).toBe(5);
  });
});

describe("plantilla de los derechos de petición", () => {
  it("guarda la papelería por empresa y la pone en el documento", async () => {
    expect([tipoDeImagen(PNG), tipoDeImagen(Buffer.from([0xff, 0xd8, 0xff, 0xe0, 0])), tipoDeImagen(Buffer.from("<svg onload=alert(1)>")), tipoDeImagen(Buffer.alloc(0))]).toEqual(["image/png", "image/jpeg", null, null]);
    const jefe = caller(await make("jefe@kyverum.com", "superadmin"));
    const lector = caller(await make("lector@kyverum.com", "usuario"));
    expect(await jefe.papeleria.estado()).toMatchObject({ membrete: false, firma: false, pie: "", muestra: null, puedeEditar: true });
    await expect(lector.papeleria.guardarPie({ pie: "x" })).rejects.toThrow("no puede cambiar");
    await expect(jefe.papeleria.guardarPie({ pie: "dos\nlíneas" })).rejects.toThrow();
    await jefe.papeleria.guardarPie({ pie: "Carrera 1 # 2-3, Medellín" });
    await db().query("UPDATE empresa_papeleria SET membrete = $1, firma = $1 WHERE empresa_id = 1", [PNG]);
    expect(await jefe.papeleria.estado()).toMatchObject({ membrete: true, firma: true, pie: "Carrera 1 # 2-3, Medellín" });
    expect(await lector.papeleria.estado()).toMatchObject({ membrete: true, puedeEditar: false });
    expect(await caller(await make("otra@kyverum.com", "superadmin"), 2).papeleria.estado()).toMatchObject({ membrete: false, pie: "" });

    await db().query("INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, valor_pagar, electronico) VALUES (1, '05001000000000000002', 'AAA222', 'Medellin', 'C29', '2020-09-01', 600000, true)");
    await jefe.peticiones.generar({});
    const id = (await jefe.peticiones.lista({ estado: "generado" })).filas[0].id;
    expect((await jefe.papeleria.estado()).muestra).toMatchObject({ id });
    const render = async (conPapeleria: boolean) => {
      const out = new PassThrough(); const trozos: Buffer[] = [];
      out.on("data", chunk => trozos.push(chunk as Buffer));
      const res = Object.assign(out, { setHeader: vi.fn() }) as unknown as Response;
      const fin = new Promise(resolve => out.on("end", resolve));
      const data = await jefe.peticiones.detalle({ id });
      if (conPapeleria) peticionPdf(data, res, await papeleriaDe(1)); else peticionPdf(data, res);
      await fin;
      return Buffer.concat(trozos);
    };
    const [sin, con] = [await render(false), await render(true)];
    expect(sin.subarray(0, 5).toString()).toBe("%PDF-");
    expect(con.subarray(0, 5).toString()).toBe("%PDF-");
    expect(con.toString("latin1")).toContain("/Subtype /Image");
    expect(sin.toString("latin1")).not.toContain("/Subtype /Image");
    // Una imagen dañada no tumba el documento.
    await db().query("UPDATE empresa_papeleria SET membrete = $1 WHERE empresa_id = 1", [Buffer.concat([PNG.subarray(0, 20), Buffer.from("roto")])]);
    expect((await render(true)).subarray(0, 5).toString()).toBe("%PDF-");
  });
});
