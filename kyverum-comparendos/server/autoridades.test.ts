import { afterAll, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import fs from "node:fs";
import { hashPassword } from "./auth/passwords";
import { closeDb, db, insertUser, type User } from "./db";
import { destinos } from "./peticiones";
import { appRouter } from "./routers";
import { tareasDe } from "./tareas";
import type { Context } from "./trpc";

process.env.DATABASE_URL = process.env.TEST_DATABASE_URL ?? "postgres:///comparendos_test";
process.env.SESSION_SECRET = "x".repeat(48);
function caller(user: User) {
  const ctx: Context = { req: { ip: "10.0.0.1", socket: {} as never, headers: {} }, res: { cookie: vi.fn() as never, clearCookie: vi.fn() as never }, user, empresaId: 1 };
  return appRouter.createCaller(ctx);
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
  await db().query("TRUNCATE impuestos, asignaciones, conductores, enlaces_locatario, traslados, empresa_papeleria, contratos, recobros, camaras_autorizadas, camaras_cargas, api_claves, avisos, solicitudes_pago, resumenes_enviados, cursos, pagos_registrados, autoridades, peticion_items, peticiones, cartera, vehiculos, consultas, envios, comparendos, derechos_peticion, importaciones, audit_log, users, empresas RESTART IDENTITY CASCADE");
  await db().query("INSERT INTO empresas (nit, nombre) VALUES ('890903938', 'EMPRESA UNO')");
});
afterAll(async () => { await closeDb(); });

describe("correos propios de las oficinas de tránsito", () => {
  it("arma los destinatarios: el de peticiones primero y los de tránsito en copia, sin repetir", () => {
    expect(destinos("Contacto@Alcaldia.gov.co", [{ correo: "pqrs@transito.gov.co" }, { correo: "contacto@alcaldia.gov.co" }, { correo: "PQRS@transito.gov.co" }])).toEqual({ correo: "contacto@alcaldia.gov.co", copias: ["pqrs@transito.gov.co"] });
    expect(destinos("", [{ correo: "pqrs@transito.gov.co" }, { correo: "cobro@transito.gov.co" }])).toEqual({ correo: "pqrs@transito.gov.co", copias: ["cobro@transito.gov.co"] });
    expect(destinos(null, null)).toEqual({ correo: "", copias: [] });
  });

  it("los guarda en el directorio y los usa al preparar el correo de cada documento", async () => {
    await db().query("INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, valor_pagar, electronico) VALUES (1, '05360000000000000001', 'AAA111', 'Itaguí', 'C29', '2020-09-01', 600000, true)");
    const jefe = caller(await insertUser({ email: "jefe@kyverum.com", name: "Persona", role: "superadmin", passwordHash: await hashPassword("Clave-inicial-2026"), mustChangePassword: false, createdBy: null }));
    const antes = (await jefe.autoridades.lista({})).filas[0];
    expect(antes).toMatchObject({ nombre: "Itaguí", correosTransito: [], codigoRunt: null });
    await jefe.peticiones.generar({});
    expect((await tareasDe(1, true)).some(item => item.clave === "sinContacto")).toBe(true);
    const base = { id: antes.id, nombreOficial: "", correoPeticiones: "", correoNotificaciones: "", ventanillaUrl: "", direccion: "", ciudad: "", telefono: "", sitioWeb: "", canalIndicado: "", notas: "", verificada: false };
    await expect(jefe.autoridades.guardar({ ...base, correosTransito: [{ correo: "no-es-correo", uso: "pqrs", fuente: "" }] })).rejects.toThrow("correo válido");
    await jefe.autoridades.guardar({ ...base, correosTransito: [{ correo: "Contravenciones@TransitoItagui.gov.co", uso: "comparendos", fuente: "https://www.transitoitagui.gov.co/contacto" }, { correo: "cobro@transitoitagui.gov.co", uso: "cobro_coactivo", fuente: "" }] });
    // Con solo el buzón de notificaciones y la dirección no hay a dónde enviar la petición: el filtro y el rótulo dicen lo mismo.
    await jefe.autoridades.guardar({ ...base, correoNotificaciones: "judicial@itagui.gov.co", direccion: "Calle 1", telefono: "195; +57 (604) 373 7676 ext. 2; WhatsApp 300 000 0000", correosTransito: [] });
    expect((await jefe.autoridades.lista({ ver: "sin_contacto" })).filas[0]).toMatchObject({ tieneCanal: false, correoNotificaciones: "judicial@itagui.gov.co", telefono: "195; +57 (604) 373 7676 ext. 2; WhatsApp 300 000 0000" });
    await jefe.autoridades.guardar({ ...base, correosTransito: [{ correo: "Contravenciones@TransitoItagui.gov.co", uso: "comparendos", fuente: "https://www.transitoitagui.gov.co/contacto" }, { correo: "cobro@transitoitagui.gov.co", uso: "cobro_coactivo", fuente: "" }] });
    const despues = (await jefe.autoridades.lista({ ver: "con_contacto" })).filas[0];
    expect(despues.tieneCanal).toBe(true);
    expect(despues.correosTransito).toEqual([{ correo: "contravenciones@transitoitagui.gov.co", uso: "comparendos", fuente: "https://www.transitoitagui.gov.co/contacto" }, { correo: "cobro@transitoitagui.gov.co", uso: "cobro_coactivo", fuente: "" }]);
    // Con solo correos de tránsito la autoridad ya tiene a dónde enviarle.
    expect((await tareasDe(1, true)).some(item => item.clave === "sinContacto")).toBe(false);
    expect((await jefe.peticiones.lista({ estado: "generado" })).filas[0]).toMatchObject({ correo: "contravenciones@transitoitagui.gov.co", copias: ["cobro@transitoitagui.gov.co"] });
    // El código del organismo sale de los propios comparendos.
    await db().query("UPDATE autoridades a SET codigo_runt = (SELECT left(numero, 8) FROM cartera WHERE clave_autoridad(secretaria) = a.clave LIMIT 1)");
    expect((await jefe.autoridades.lista({})).filas[0].codigoRunt).toBe("05360000");
    // La empresa ve los correos, pero no el código del organismo, las notas ni de dónde salió cada dato.
    await db().query(`UPDATE autoridades SET notas = 'nota interna', fuentes = '["https://fuente.example"]'::jsonb`);
    const banco = caller(await insertUser({ email: "banco@kyverum.com", name: "Banco", role: "admin", passwordHash: await hashPassword("Clave-inicial-2026"), mustChangePassword: false, createdBy: null, empresaId: 1 }));
    const vista = await banco.autoridades.lista({});
    expect(vista.puedeEditar).toBe(false);
    expect(vista.filas[0]).toMatchObject({ codigoRunt: null, nombreRunt: "", fuentes: [], notas: "" });
    expect(vista.filas[0].correosTransito.map(item => item.correo)).toEqual(["contravenciones@transitoitagui.gov.co", "cobro@transitoitagui.gov.co"]);
    expect(JSON.stringify(vista)).not.toMatch(/fuente\.example|transitoitagui\.gov\.co\/contacto|nota interna|05360000/);
  });
});
