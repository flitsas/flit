import { afterAll, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import fs from "node:fs";
import { nivelPesv, pasoAplica, tasaSiniestros } from "@shared/pesv";
import { hashPassword } from "./auth/passwords";
import { closeDb, db, insertUser, type User } from "./db";
import { appRouter } from "./routers";
import type { Context } from "./trpc";

process.env.DATABASE_URL = process.env.TEST_DATABASE_URL ?? "postgres:///comparendos_test";
process.env.SESSION_SECRET = "x".repeat(48);
function caller(user: User, empresaId = 1) {
  const ctx: Context = { req: { ip: "10.0.0.1", socket: {} as never, headers: {} }, res: { cookie: vi.fn() as never, clearCookie: vi.fn() as never }, user, empresaId };
  return appRouter.createCaller(ctx);
}
const make = async (email: string, role: User["role"] = "superadmin") => insertUser({ email, name: "Persona", role, passwordHash: await hashPassword("Clave-inicial-2026"), mustChangePassword: false, createdBy: null });
const A = 2026;

beforeAll(async () => {
  await db().query("DROP VIEW IF EXISTS comparendos_valor");
  await db().query("DROP FUNCTION IF EXISTS clave_autoridad(text) CASCADE");
  await db().query("DROP FUNCTION IF EXISTS pago_conocido(integer, text) CASCADE");
  await db().query("DROP TABLE IF EXISTS pesv_config, pesv_pasos, pesv_metas, pesv_actividades, pesv_mediciones, pesv_hallazgos, siniestros, mantenimientos, lecturas_odometro, papeleria_versiones, sede_credenciales, traslado_conductores, traslado_preparados, traslado_cartas, impuestos, asignaciones, conductores, enlaces_locatario, sesiones_cerradas, traslados, empresa_papeleria, contratos, recobros, camaras_autorizadas, camaras_cargas, api_claves, avisos, solicitudes_pago, resumenes_enviados, peticion_insistencias, cursos, pagos_registrados CASCADE");
  await db().query("DROP TABLE IF EXISTS autoridades, peticion_items, peticiones, cartera, vehiculos, consultas, corridas, envios, comparendos, derechos_peticion, importaciones, audit_log, users, empresas CASCADE");
  for (const file of fs.readdirSync("migrations").sort()) await db().query(fs.readFileSync(`migrations/${file}`, "utf8"));
});
beforeEach(async () => {
  await db().query("TRUNCATE pesv_config, pesv_pasos, pesv_metas, pesv_actividades, pesv_mediciones, pesv_hallazgos, siniestros, lecturas_odometro, asignaciones, conductores, cartera, vehiculos, audit_log, users, empresas RESTART IDENTITY CASCADE");
  await db().query("INSERT INTO empresas (nit, nombre) VALUES ('890903938', 'EMPRESA UNO'), ('900123456', 'EMPRESA DOS')");
  await db().query("INSERT INTO vehiculos (empresa_id, placa) SELECT 1, 'AAA' || lpad(g::text, 3, '0') FROM generate_series(1, 12) g");
  await db().query("INSERT INTO vehiculos (empresa_id, placa, estado_activo) VALUES (1, 'BBB001', 'vendido')");
});
afterAll(async () => closeDb());

describe("PESV", () => {
  it("define el nivel por tamaño y los pasos que aplican", () => {
    expect(nivelPesv(2, 10, 1)).toBeNull();
    expect(nivelPesv(2, 11, 0)).toBe("basico");
    expect(nivelPesv(2, 3, 2)).toBe("basico");
    expect(nivelPesv(2, 50, 0)).toBe("estandar");
    expect(nivelPesv(2, 100, 100)).toBe("estandar");
    expect(nivelPesv(2, 101, 0)).toBe("avanzado");
    expect(nivelPesv(1, 20, 0)).toBe("estandar");
    expect(nivelPesv(1, 0, 51)).toBe("avanzado");
    expect([2, 11, 13, 21].map(paso => pasoAplica(paso, "basico"))).toEqual([false, false, false, false]);
    expect([2, 11, 13, 21].map(paso => pasoAplica(paso, "avanzado"))).toEqual([true, true, true, true]);
    expect(tasaSiniestros(2, 1_000_000)).toBe(10);
    expect(tasaSiniestros(2, 0)).toBeNull();
  });

  it("lleva el avance de los pasos con el nivel que da la flota", async () => {
    const api = caller(await make("uno@kyverum.com"));
    const inicio = await api.pesv.tablero({ anio: A });
    // 12 vehículos en el inventario (el vendido no cuenta): nivel básico, misionalidad 2 por defecto.
    expect(inicio).toMatchObject({ vehiculos: 12, nivel: "basico", configurado: false, avance: { cumplidos: 0, aplicables: 18 } });
    expect(inicio.pasos.find(paso => paso.n === 2)).toMatchObject({ aplica: false, estado: "no_aplica" });
    await api.pesv.guardarPaso({ anio: A, paso: 1, estado: "cumplido", evidencia: "Acta de designación", responsable: "Jefe de flota", revisado: "2026-02-01" });
    await api.pesv.guardarPaso({ anio: A, paso: 3, estado: "en_curso", evidencia: "", responsable: "", revisado: null });
    expect((await api.pesv.tablero({ anio: A })).avance).toEqual({ cumplidos: 1, enCurso: 1, aplicables: 18 });
    // Con 60 conductores en misionalidad 1 pasa a avanzado y aplican los 24 pasos.
    await api.pesv.guardarConfig({ misionalidad: 1, conductores: 60, colaboradores: 200, contratistas: 3, vehiculos: null, cargoLider: "Director de seguridad vial" });
    expect(await api.pesv.tablero({ anio: A })).toMatchObject({ nivel: "avanzado", conductores: 60, cargoLider: "Director de seguridad vial", avance: { aplicables: 24 } });
    // Otra empresa no ve el avance de esta.
    const otra = caller(await make("dos@kyverum.com"), 2);
    expect(await otra.pesv.tablero({ anio: A })).toMatchObject({ vehiculos: 0, nivel: null, avance: { cumplidos: 0 } });
  });

  it("calcula los indicadores con los datos de la plataforma y valida los manuales", async () => {
    const api = caller(await make("uno@kyverum.com"));
    await db().query(
      `INSERT INTO siniestros (empresa_id, placa, ocurrido, tipo, heridos, costo_directo, costo_indirecto, origen) VALUES
       (1, 'AAA001', '2026-02-10', 'solo_danos', 0, 1000, 500, 'empresa'), (1, 'AAA002', '2026-03-05', 'heridos_leves', 1, 2000, NULL, 'empresa'),
       (1, 'AAA003', '2026-02-11', 'hurto', 0, 9000, NULL, 'empresa'), (2, 'AAA001', '2026-02-10', 'fatalidad', 0, 5, NULL, 'empresa')`);
    await db().query(
      `INSERT INTO lecturas_odometro (empresa_id, placa, leido, kilometraje, origen) VALUES
       (1, 'AAA001', '2025-12-20', 10000, 'empresa'), (1, 'AAA001', '2026-03-30', 210000, 'empresa'),
       (1, 'AAA002', '2026-01-15', 5000, 'empresa'), (1, 'AAA002', '2026-03-15', 805000, 'empresa')`);
    const metas = [await api.pesv.crearMeta({ anio: A, descripcion: "Reducir siniestros 10 %", indicador: 1 }), await api.pesv.crearMeta({ anio: A, descripcion: "Formar a todos los conductores", indicador: 12 })];
    await api.pesv.marcarMeta({ id: metas[0].id, alcanzada: true });
    const a1 = await api.pesv.crearActividad({ anio: A, paso: 10, tipo: "formacion", descripcion: "Curso de manejo defensivo", responsable: "Talento humano", programada: "2026-01-20" });
    await api.pesv.crearActividad({ anio: A, paso: 17, tipo: "mantenimiento", descripcion: "Preventivo trimestral", responsable: "", programada: "2026-02-15" });
    await api.pesv.crearActividad({ anio: A, paso: 9, tipo: "general", descripcion: "Actividad futura", responsable: "", programada: "2026-12-30" });
    await expect(api.pesv.crearActividad({ anio: A, paso: null, tipo: "general", descripcion: "Otro año", responsable: "", programada: "2025-05-01" })).rejects.toThrow("año del plan");
    await api.pesv.ejecutarActividad({ id: a1.id, ejecutada: "2026-01-21" });
    const h = await api.pesv.crearHallazgo({ anio: A, origen: "auditoria", descripcion: "Sin plan de emergencias", accion: "Elaborarlo", responsable: "Líder", vence: "2026-06-30" });
    await api.pesv.crearHallazgo({ anio: A, origen: "auditoria", descripcion: "Actas sin firma", accion: "", responsable: "", vence: null });
    await api.pesv.cerrarHallazgo({ id: h.id, cerrado: "2026-05-01" });

    const { indicadores } = await api.pesv.indicadores({ anio: A });
    const de = (ind: number, periodo: string) => indicadores[ind - 1].valores.find(v => v.periodo === periodo);
    // Indicador 1: 2 siniestros viales (el hurto no cuenta) en 1.000.000 km del primer trimestre: 2 × 5.000.000 / 1.000.000.
    expect(de(1, "T1")).toMatchObject({ valor: 10 });
    expect(de(1, "T1")!.detalle).toContain("2 siniestros en 1.000.000 km");
    expect(de(2, "T1")).toMatchObject({ valor: 3500 });
    expect(de(4, "A")).toMatchObject({ valor: 50 });
    // Plan: de lo programado hasta hoy (las dos de enero y febrero), una ejecutada.
    expect(de(5, "A")).toMatchObject({ valor: 50 });
    expect(de(11, "A")).toMatchObject({ valor: 100 });
    expect(de(10, "A")).toMatchObject({ valor: 0 });
    expect(de(13, "A")).toMatchObject({ valor: 50 });

    await expect(api.pesv.guardarMedicion({ anio: A, indicador: 1, periodo: "T1", numerador: 1, denominador: 1, nota: "" })).rejects.toThrow("lo calcula el sistema");
    await expect(api.pesv.guardarMedicion({ anio: A, indicador: 9, periodo: "M01", numerador: 5, denominador: null, nota: "" })).rejects.toThrow("denominador");
    await expect(api.pesv.guardarMedicion({ anio: A, indicador: 9, periodo: "M01", numerador: 15, denominador: 10, nota: "" })).rejects.toThrow("mayor que el denominador");
    await api.pesv.guardarMedicion({ anio: A, indicador: 9, periodo: "M01", numerador: 9, denominador: 12, nota: "Preoperacional por celular" });
    expect((await api.pesv.indicadores({ anio: A })).indicadores[8].manuales).toEqual([{ periodo: "M01", numerador: 9, denominador: 12, nota: "Preoperacional por celular", valor: 75 }]);

    // Una cuenta de consulta mira pero no registra; otra empresa no toca lo de esta.
    const consulta = caller(await make("consulta@kyverum.com", "usuario"));
    await expect(consulta.pesv.crearMeta({ anio: A, descripcion: "Meta", indicador: null })).rejects.toThrow("de consulta");
    const otra = caller(await make("dos@kyverum.com"), 2);
    await expect(otra.pesv.quitar({ que: "hallazgo", id: h.id })).rejects.toThrow("Ya no existe");
    expect((await otra.pesv.indicadores({ anio: A })).indicadores[1].valores.find(v => v.periodo === "A")).toMatchObject({ valor: 5 });
  });

  it("cuenta las infracciones del año por código para el literal k", async () => {
    const api = caller(await make("uno@kyverum.com"));
    await db().query(
      `INSERT INTO cartera (empresa_id, numero, placa, codigo_infraccion, descripcion_infraccion, fecha_comparendo, valor_infraccion, figura) VALUES
       (1, 'K1', 'AAA001', 'C29', 'exceso de velocidad', '2026-03-01', 600, true), (1, 'K2', 'AAA002', 'C29', 'exceso de velocidad', '2026-04-01', 600, false),
       (1, 'K3', 'AAA001', 'C02', 'estacionar en sitio prohibido', '2026-05-01', 300, true), (1, 'K4', 'AAA001', 'C02', 'ESTACIONAR', '2025-05-01', 300, true),
       (2, 'K5', 'AAA001', 'C29', 'EXCESO', '2026-03-01', 600, true)`);
    await db().query("INSERT INTO conductores (empresa_id, codigo) VALUES (1, 'C-1')");
    await db().query("INSERT INTO asignaciones (empresa_id, placa, conductor, desde) VALUES (1, 'AAA001', 'C-1', '2026-01-01')");
    expect(await api.pesv.infracciones({ anio: A })).toEqual([
      { codigo: "C29", descripcion: "Exceso de velocidad", n: 2, conConductor: 1, valor: 1200 },
      { codigo: "C02", descripcion: "Estacionar en sitio prohibido", n: 1, conConductor: 1, valor: 300 },
    ]);
  });
});
