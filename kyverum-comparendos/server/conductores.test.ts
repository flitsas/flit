import { afterAll, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import fs from "node:fs";
import crypto from "node:crypto";
import { codigoDeCelda, conductoresDeTabla } from "@shared/conductores";
import { tenedorDe } from "./conductores";
import { hashPassword } from "./auth/passwords";
import { closeDb, db, insertUser, type User } from "./db";
import { appRouter } from "./routers";
import type { Context } from "./trpc";

process.env.DATABASE_URL = process.env.TEST_DATABASE_URL ?? "postgres:///comparendos_test";
process.env.SESSION_SECRET = "x".repeat(48);
process.env.PII_KEY = crypto.randomBytes(32).toString("base64");
function caller(user: User, empresaId = 1) {
  const ctx: Context = { req: { ip: "10.0.0.1", socket: {} as never, headers: {} }, res: { cookie: vi.fn() as never, clearCookie: vi.fn() as never }, user, empresaId };
  return appRouter.createCaller(ctx);
}
const make = async (email: string) => insertUser({ email, name: "Persona", role: "superadmin", passwordHash: await hashPassword("Clave-inicial-2026"), mustChangePassword: false, createdBy: null });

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
  await db().query("INSERT INTO vehiculos (empresa_id, placa) VALUES (1, 'AAA111'), (1, 'AAA222'), (2, 'AAA111')");
  await db().query(
    `INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, valor_pagar, valor_infraccion, figura) VALUES
     (1, 'C-ANTES', 'AAA111', 'Cali', 'C29', '2023-12-31', 100, 100, true),
     (1, 'C-PRIMERO', 'AAA111', 'Cali', 'C29', '2024-06-30', 500, 400, true),
     (1, 'C-SEGUNDO', 'AAA111', 'Cali', 'C02', '2025-03-01', 700, 700, true),
     (1, 'C-RESUELTO', 'AAA111', 'Cali', 'C02', '2025-04-01', NULL, 300, false),
     (1, 'C-OTRA', 'AAA222', 'Cali', 'C02', '2025-04-01', 900, 900, true),
     (1, 'C-SINFECHA', 'AAA111', 'Cali', 'C02', NULL, 50, 50, true),
     (2, 'C-AJENO', 'AAA111', 'Cali', 'C02', '2025-03-01', 800, 800, true)`,
  );
});

describe("conductores y licencias", () => {
  it("lee códigos internos y descarta nombres y cédulas", () => {
    expect(["C-014", "cond7", "014", " 12.0 ", "Pedro Pérez", "PEDRO", "1012345678", "1.012.345", "C 14"].map(codigoDeCelda)).toEqual(["C-014", "COND7", "014", "12", null, null, null, null, null]);
    const leido = conductoresDeTabla([
      ["Reporte de asignaciones"],
      ["Placa", "Código conductor", "Nombre conductor", "Cédula", "Fecha asignación", "Fecha devolución", "Categoría", "Vencimiento licencia"],
      ["AAA111", "C-1", "Ana", "52000111", "01/01/2024", "31/12/2024", "B1", "2026-12-01"],
      ["AAA111", "C-2", "Luis", "79000222", "2025-01-01", "", "C2", "10/11/2026"],
      ["AAA222", "Juan Gómez", "Juan", "1", "2025-01-01", "", "", ""],
      ["AAA222", "C-3", "", "", "", "", "", ""],
    ]);
    expect(leido.asignaciones).toEqual([{ placa: "AAA111", conductor: "C-1", desde: "2024-01-01", hasta: "2024-12-31" }, { placa: "AAA111", conductor: "C-2", desde: "2025-01-01", hasta: null }]);
    expect(leido.licencias).toEqual([{ conductor: "C-1", categoria: "B1", vence: "2026-12-01" }, { conductor: "C-2", categoria: "C2", vence: "2026-11-10" }]);
    expect(conductoresDeTabla([["Placa", "Código conductor", "Fecha inicio", "Fecha fin"], ["AAA111", "C-1", "01/02/2025", "01/01/2025"]])).toMatchObject({ asignaciones: [], incompletas: 0, finAntes: 1 });
    expect(leido).toMatchObject({ descartadas: 1, incompletas: 1, finAntes: 0, columnas: { conductor: "Código conductor", licencia: "Vencimiento licencia" } });
    expect(JSON.stringify(leido)).not.toMatch(/Ana|Luis|52000111|79000222/);
    expect(conductoresDeTabla([["Placa", "Nombre"], ["AAA111", "Ana"]])).toMatchObject({ asignaciones: [], licencias: [], columnas: { conductor: null } });
  });

  it("atribuye cada comparendo al conductor que tenía el vehículo ese día y avisa las licencias", async () => {
    const api = caller(await make("uno@kyverum.com"));
    await expect(api.conductores.cargar({ asignaciones: [{ placa: "AAA111", conductor: "1012345678", desde: "2024-01-01", hasta: null }], licencias: [] })).rejects.toThrow();
    await db().query("UPDATE cartera SET electronico = true WHERE numero = 'C-SEGUNDO'");
    expect(await api.conductores.cargar({
      asignaciones: [{ placa: "AAA111", conductor: "C-1", desde: "2024-01-01", hasta: "2024-12-31" }, { placa: "AAA111", conductor: "C-2", desde: "2025-01-01", hasta: null }],
      licencias: [{ conductor: "C-1", categoria: "B1", vence: "2020-01-01" }, { conductor: "C-2", categoria: "C2", vence: null }, { conductor: "C-9", categoria: null, vence: "2099-01-01" }],
    })).toEqual({ conductoresNuevos: 3, licencias: 3, asignaciones: 2 });
    expect(await api.conductores.resumen()).toMatchObject({ conductores: 3, vencidas: 1, sinLicencia: 1, asignados: 1, atribuidos: 3, atribuidosPendientes: 2, sinConductor: 2 });
    const lista = await api.conductores.lista({});
    expect(lista.filas.map(item => [item.codigo, item.total, item.pendientes, item.valor, item.estado, item.placas])).toEqual([
      ["C-2", 2, 1, 700, "sin_dato", ["AAA111"]],
      ["C-1", 1, 1, 500, "vencida", []],
      ["C-9", 0, 0, 0, "vigente", []],
    ]);
    expect(lista.filas[0]).toMatchObject({ camara: 1, infraccion: "C02", ultimo: "2025-04-01" });
    expect((await api.conductores.lista({ ver: "vencida" })).filas.map(item => item.codigo)).toEqual(["C-1"]);
    expect((await api.conductores.lista({ q: "aaa1" })).filas.map(item => item.codigo)).toEqual(["C-2", "C-1"]);
    expect((await api.conductores.comparendos({ codigo: "c-2" })).map(item => item.numero)).toEqual(["C-SEGUNDO", "C-RESUELTO"]);
    // Otra empresa no ve los conductores de esta.
    const otra = caller(await make("dos@kyverum.com"), 2);
    expect((await otra.conductores.lista({})).total).toBe(0);
    await expect(otra.conductores.quitar({ codigo: "C-1" })).rejects.toThrow("ya no está cargado");
    await api.conductores.quitar({ codigo: "C-2" });
    expect(await api.conductores.resumen()).toMatchObject({ conductores: 2, atribuidos: 1 });
    expect((await db().query("SELECT count(*)::int AS n FROM asignaciones")).rows[0].n).toBe(1);
  });

  it("guarda el tenedor cifrado, lo descifra solo al usarlo y lo borra; nunca queda en texto plano", async () => {
    const api = caller(await make("uno@kyverum.com"));
    await api.conductores.cargar({ asignaciones: [{ placa: "AAA111", conductor: "C-7", desde: "2025-01-01", hasta: null }], licencias: [] });
    const puesto = await api.conductores.tenedor({ codigo: "C-7", tipo: "CC", documento: "1012345678", nombre: "Juan Perez" });
    expect(puesto.tenedor).toEqual({ tipo: "CC", documento: "····5678" });
    const fila = (await db().query<{ doc: Buffer; nombre: Buffer; tipo: string }>("SELECT tenedor_doc AS doc, tenedor_nombre AS nombre, tenedor_tipo AS tipo FROM conductores WHERE codigo = 'C-7'")).rows[0];
    expect(fila.tipo).toBe("CC");
    expect(fila.doc.toString("utf8")).not.toContain("1012345678");
    expect(fila.nombre.toString("utf8")).not.toContain("Juan");
    await expect(tenedorDe(1, "C-7", 1)).resolves.toEqual({ tipo: "CC", documento: "1012345678", nombre: "Juan Perez" });
    expect((await api.conductores.lista({ q: "C-7" })).filas[0]).toMatchObject({ codigo: "C-7", tieneTenedor: true });
    await expect(api.conductores.tenedor({ codigo: "C-7", tipo: "CC", documento: null, nombre: "X" })).rejects.toThrow(/tipo, documento y nombre/);
    // Con puntos o espacios se guarda el mismo número; cada campo inválido tiene su propio mensaje.
    expect((await api.conductores.tenedor({ codigo: "C-7", tipo: "CC", documento: "1.012.345 678", nombre: "Juan Perez" })).tenedor).toEqual({ tipo: "CC", documento: "····5678" });
    await expect(tenedorDe(1, "C-7", 1)).resolves.toMatchObject({ documento: "1012345678" });
    await expect(api.conductores.tenedor({ codigo: "C-7", tipo: "CC", documento: "1/2", nombre: "Juan Perez" })).rejects.toThrow("número de documento del tenedor");
    await expect(api.conductores.tenedor({ codigo: "C-7", tipo: "CC", documento: "1012345678", nombre: "J" })).rejects.toThrow("nombre del tenedor");
    await expect(tenedorDe(2, "C-7", 1)).resolves.toBeNull();
    await api.conductores.tenedor({ codigo: "C-7", tipo: null, documento: null, nombre: null });
    await expect(tenedorDe(1, "C-7", 1)).resolves.toBeNull();
    expect((await db().query("SELECT tenedor_doc FROM conductores WHERE codigo = 'C-7'")).rows[0].tenedor_doc).toBeNull();
  });
});
