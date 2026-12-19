import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import fs from "node:fs";
import { hashPassword } from "../auth/passwords";
import { closeDb, db, insertUser, type User } from "../db";
import { appRouter } from "../routers";
import type { Context } from "../trpc";
import { SedeError, estadoDeSolicitud, motivoParaLaEmpresa, sede } from "./cliente";
import { guardarSesion, olvidarSesion, sesionDe } from "./sesion";

process.env.DATABASE_URL = process.env.TEST_DATABASE_URL ?? "postgres:///comparendos_test";
process.env.SESSION_SECRET = "x".repeat(48);
function caller(user: User, empresaId = 1) {
  const ctx: Context = { req: { ip: "10.0.0.1", socket: {} as never, headers: {} }, res: { cookie: vi.fn() as never, clearCookie: vi.fn() as never }, user, empresaId };
  return appRouter.createCaller(ctx);
}
const make = async (email: string, role: User["role"] = "superadmin") => insertUser({ email, name: "Persona", role, passwordHash: await hashPassword("Clave-inicial-2026"), mustChangePassword: false, createdBy: null });
const NUMERO = "76001000000012345678";
type Pedido = { method: string; path: string; body: unknown; auth: string | null };
let pedidos: Pedido[] = [];
/** Simula la sede: responde por ruta y guarda lo que recibió. */
function simular(respuestas: Record<string, { status?: number; body: unknown }>) {
  vi.stubGlobal("fetch", vi.fn(async (url: string, init: RequestInit) => {
    const path = String(url).split("/CIASCambioInfractorMS/")[1];
    pedidos.push({ method: init.method ?? "GET", path, body: init.body ? JSON.parse(String(init.body)) : null, auth: (init.headers as Record<string, string>).Authorization ?? null });
    const r = respuestas[`${init.method} ${path}`] ?? { status: 404, body: { descripcionRespuesta: "No existe." } };
    return new Response(JSON.stringify(r.body), { status: r.status ?? 200 });
  }));
}
const INFRACCION = { numeroComparendo: NUMERO, estadoComparendo: "PENDIENTE", placaVehiculo: "AAA111", autoridad: "CALI", codigoInfraccion: "C29", direccionComparendo: "Calle 5 con Carrera 80", fechaComparendo: "20/10/2026", fechaNotificacion: "2026-11-03T00:00:00", fechaRevocatoria: null, total: 633200 };

beforeAll(async () => {
  await db().query("DROP VIEW IF EXISTS comparendos_valor");
  await db().query("DROP FUNCTION IF EXISTS clave_autoridad(text) CASCADE");
  await db().query("DROP FUNCTION IF EXISTS pago_conocido(integer, text) CASCADE");
  await db().query("DROP TABLE IF EXISTS pesv_config, pesv_pasos, pesv_metas, pesv_actividades, pesv_mediciones, pesv_hallazgos, siniestros, mantenimientos, lecturas_odometro, papeleria_versiones, sede_credenciales, traslado_conductores, traslado_preparados, traslado_cartas, impuestos, asignaciones, conductores, enlaces_locatario, sesiones_cerradas, traslados, empresa_papeleria, contratos, recobros, camaras_autorizadas, camaras_cargas, api_claves, avisos, solicitudes_pago, resumenes_enviados, peticion_insistencias, cursos, pagos_registrados CASCADE");
  await db().query("DROP TABLE IF EXISTS autoridades, peticion_items, peticiones, cartera, vehiculos, consultas, corridas, envios, comparendos, derechos_peticion, importaciones, audit_log, users, empresas CASCADE");
  for (const file of fs.readdirSync("migrations").sort()) await db().query(fs.readFileSync(`migrations/${file}`, "utf8"));
});
beforeEach(async () => {
  pedidos = [];
  await db().query("TRUNCATE impuestos, asignaciones, conductores, enlaces_locatario, traslados, empresa_papeleria, contratos, recobros, camaras_autorizadas, camaras_cargas, api_claves, avisos, solicitudes_pago, resumenes_enviados, cursos, pagos_registrados, autoridades, peticion_items, peticiones, cartera, vehiculos, consultas, envios, comparendos, derechos_peticion, importaciones, audit_log, users, empresas RESTART IDENTITY CASCADE");
  await db().query("INSERT INTO empresas (nit, nombre) VALUES ('890903938', 'EMPRESA UNO'), ('900123456', 'EMPRESA DOS')");
  await db().query("INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, valor_pagar, electronico, figura) VALUES (1, $1, 'AAA111', 'Cali', 'C29', '2026-10-20', 633200, true, true)", [NUMERO]);
});
afterEach(() => { vi.unstubAllGlobals(); delete process.env.SEDE_ELECTRONICA; });
afterAll(async () => { await closeDb(); });

describe("sede electrónica: cambio de infractor en línea", () => {
  it("habla con la sede como lo hace su pantalla y entiende sus respuestas", async () => {
    simular({
      [`GET infraccion/simit/${NUMERO}`]: { body: [INFRACCION] }, "POST persona/validacion/cu00416": { body: { primerNombre: "ANA", primerApellido: "PEREZ" } },
      "POST cambio-infractor/validaciones": { status: 400, body: { descripcionRespuesta: "La solicitud supera la fecha máxima de traspaso." } }, "POST cambio-infractor": { body: 4521 },
      "GET parametros/LIMITE_NUMERO_COMPARENDO_SEMESTRAL": { body: { valor: "3" } }, "GET solicitud/solicitudes": { status: 401, body: {} },
    });
    const nuevo = { tipoDocumento: "C", numeroDocumento: "1000000001" };
    const infraccion = (await sede.infraccion("TOKEN", NUMERO))!;
    expect(infraccion.direccionComparendo).toBe("Calle 5 con Carrera 80");
    expect(await sede.parametro("TOKEN", "LIMITE_NUMERO_COMPARENDO_SEMESTRAL")).toBe("3");
    await expect(sede.validar("TOKEN", infraccion, nuevo)).rejects.toThrow("supera la fecha máxima de traspaso");
    expect(await sede.radicar("TOKEN", infraccion, nuevo)).toBe("4521");
    expect(await sede.solicitudDe("TOKEN", NUMERO)).toBeNull();
    await expect(sede.solicitudes("TOKEN")).rejects.toMatchObject({ name: "SedeError", status: 401 });
    const radicado = pedidos.find(item => item.method === "POST" && item.path === "cambio-infractor")!;
    expect(radicado.auth).toBe("Bearer TOKEN");
    expect(radicado.body).toMatchObject({ infractorNuevo: nuevo, infraccion: { numeroComparendo: NUMERO, fechaComparendo: "2026-10-20", fechaNotificacion: "2026-11-03", fechaRevocatoria: null } });
    expect(["SOLICITADO", "Asumido por el nuevo infractor", "APROBADA", "Rechazada por el organismo", "Desistido", "otra cosa", undefined].map(estadoDeSolicitud)).toEqual(["solicitado", "aceptado", "aprobado", "rechazado", "rechazado", null, null]);
    expect(new SedeError("x", 401).status).toBe(401);
    // El motivo de negocio llega a la empresa; el texto técnico no.
    expect(motivoParaLaEmpresa("La solicitud supera la fecha máxima de traspaso.")).toBe("La solicitud supera la fecha máxima de traspaso.");
    for (const tecnico of ["Error interno del servidor", "NullPointerException at co.gov.runt", "El RUNT no respondió", "Código 500: fallo en la sede", "{\"error\":1}", "", null, 42])
      expect(motivoParaLaEmpresa(tecnico)).toBeNull();
  });

  it("solo radica con la función habilitada, con sesión de la misma empresa y con confirmación expresa", async () => {
    const jefe = await make("jefe@kyverum.com"), api = caller(jefe);
    const conductor = { numero: NUMERO, tipoDocumento: "C", numeroDocumento: "1000000001" };
    expect(await api.sede.estado()).toMatchObject({ disponible: false, conectada: false });
    await expect(api.sede.preparar(conductor)).rejects.toThrow("no está habilitada");
    process.env.SEDE_ELECTRONICA = "plataforma";
    expect((await api.sede.estado()).disponible).toBe(true);
    const deEmpresa = await make("gestor@empresa.com", "admin");
    await db().query("UPDATE users SET empresa_id = 1 WHERE id = $1", [deEmpresa.id]);
    expect((await caller({ ...deEmpresa, empresaId: 1 }).sede.estado()).disponible).toBe(false);
    await expect(api.sede.preparar(conductor)).rejects.toThrow("activa la radicación");
    await expect(api.sede.ingresar({ usuario: "900123456", clave: "x", captcha: "abcd" })).rejects.toThrow("NIT de la empresa que estás viendo");

    guardarSesion(`1:${jefe.id}`, { token: "TOKEN", hasta: Date.now() + 600_000, usuario: "890903938" });
    simular({
      [`GET infraccion/simit/${NUMERO}`]: { body: [INFRACCION] }, [`GET solicitud/${NUMERO}`]: { status: 404, body: { descripcionRespuesta: "Sin solicitud." } },
      "POST persona/validacion/cu00416": { body: { primerNombre: "ANA", segundoNombre: null, primerApellido: "PEREZ", segundoApellido: "RUIZ" } }, "POST cambio-infractor/validaciones": { body: {} },
      "GET parametros/PARAMETRO_GRAVEDAD_JURAMENTADA": { body: { valor: "Declaro bajo la gravedad de juramento." } }, "POST cambio-infractor/aceptacion": { body: {} }, "POST cambio-infractor": { body: 4521 },
      "GET solicitud/solicitudes": { body: [{ idSolicitud: 4521, estadoSolicitud: "APROBADO", numeroComparendo: NUMERO }, { idSolicitud: 9, estadoSolicitud: "SOLICITADO", numeroComparendo: "11001000000099999999" }] },
    });
    expect(await api.sede.preparar(conductor)).toEqual({ comparendo: { estado: "PENDIENTE", placa: "AAA111", autoridad: "CALI", codigo: "C29", direccion: "Calle 5 con Carrera 80", fecha: "20/10/2026", notificacion: "2026-11-03T00:00:00", total: 633200 }, conductor: "ANA PEREZ RUIZ", yaSolicitado: false, juramento: "Declaro bajo la gravedad de juramento." });
    expect(pedidos.some(item => item.method === "POST" && item.path === "cambio-infractor")).toBe(false);
    await expect(api.sede.radicar({ ...conductor, declaro: false as never })).rejects.toThrow();
    await expect(api.sede.radicar({ ...conductor, numero: "11001000000099999999", declaro: true })).rejects.toThrow("no es un comparendo de cámara pendiente de la empresa");
    expect(pedidos.some(item => item.method === "POST" && item.path === "cambio-infractor")).toBe(false);
    expect(await api.sede.radicar({ ...conductor, declaro: true })).toEqual({ solicitud: "4521" });
    expect(pedidos.filter(item => item.method === "POST").map(item => item.path).slice(-3)).toEqual(["cambio-infractor/aceptacion", "cambio-infractor/validaciones", "cambio-infractor"]);
    // Queda el seguimiento, sin ningún dato del conductor en la base.
    expect((await db().query("SELECT numero, estado, via, nota FROM traslados")).rows).toEqual([{ numero: NUMERO, estado: "solicitado", via: "linea", nota: "Solicitud 4521" }]);
    expect(JSON.stringify((await db().query("SELECT detail FROM audit_log")).rows)).not.toContain("1000000001");
    // El lugar de la infracción quedó guardado al validar.
    expect((await db().query("SELECT direccion FROM cartera WHERE numero = $1", [NUMERO])).rows[0].direccion).toBe("Calle 5 con Carrera 80");
    // La sede informa la solicitud del propietario comparendo por comparendo.
    simular({ [`GET solicitud/${NUMERO}`]: { body: [{ idSolicitud: 4521, estadoSolicitud: "APROBADO", numeroComparendo: NUMERO }] } });
    expect(await api.sede.sincronizar()).toEqual({ solicitudes: 1, actualizadas: 1, estados: ["APROBADO"] });
    expect(pedidos.at(-1)?.path).toBe(`solicitud/${NUMERO}`);
    expect((await db().query("SELECT estado, nota FROM traslados")).rows).toEqual([{ estado: "aprobado", nota: "Solicitud 4521: APROBADO" }]);
    // Sesión vencida: la sede responde 401 y la plataforma pide volver a conectar.
    // Lugares: se consultan los comparendos de cámara pendientes que aún no lo tienen.
    await db().query("INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, electronico, figura) VALUES (1, '76001000000000000002', 'AAA222', 'Cali', 'C29', '2026-10-21', true, true), (1, '76001000000000000003', 'AAA222', 'Cali', 'C29', '2026-10-22', true, true)");
    simular({ "GET infraccion/simit/76001000000000000002": { body: [{ direccionComparendo: "Avenida 3 Norte con Calle 44" }] }, "GET infraccion/simit/76001000000000000003": { status: 400, body: { descripcionRespuesta: "El comparendo no está pendiente." } } });
    expect(await api.sede.lugares()).toEqual({ consultados: 2, guardados: 1, faltan: 0 });
    expect((await db().query("SELECT numero, direccion FROM cartera WHERE direccion IS NOT NULL ORDER BY numero")).rows.map(row => row.direccion)).toEqual(["Avenida 3 Norte con Calle 44", "Calle 5 con Carrera 80"]);
    await db().query("UPDATE traslados SET estado = 'solicitado'");
    await db().query("UPDATE cartera SET direccion_at = NULL WHERE numero = '76001000000000000003'");
    simular({});
    vi.stubGlobal("fetch", vi.fn(async () => new Response("{}", { status: 401 })));
    await expect(api.sede.sincronizar()).rejects.toThrow("La radicación venció");
    await expect(api.sede.lugares()).rejects.toThrow("La radicación venció");
    guardarSesion(`1:${jefe.id}`, { token: "T", hasta: Date.now() + 30_000, usuario: "890903938" });
    expect(sesionDe(`1:${jefe.id}`)).toBeNull();
    olvidarSesion(`1:${jefe.id}`);
  });
});
