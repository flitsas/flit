import { afterAll, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import fs from "node:fs";
import { EJEMPLO_CONTRATOS, contratosDeTabla, referenciaDeCelda } from "@shared/contratos";
import { hashPassword } from "./auth/passwords";
import { closeDb, db, insertUser, type User } from "./db";
import { portalDe } from "./locatario";
import { appRouter } from "./routers";
import type { Context } from "./trpc";

process.env.DATABASE_URL = process.env.TEST_DATABASE_URL ?? "postgres:///comparendos_test";
process.env.SESSION_SECRET = "x".repeat(48);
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
afterAll(async () => { await closeDb(); });

const FILAS = [
  { placa: "AAA111", referencia: "L-100", desde: "2024-01-01", hasta: "2024-12-31" },
  { placa: "AAA111", referencia: "L-200", desde: "2025-01-01", hasta: null },
];

describe("contratos y recobro", () => {
  it("lee los contratos de una tabla sin tomar nombres ni documentos", () => {
    const con = contratosDeTabla([
      ["Base de contratos"], ["Placa", "Nombre locatario", "Identificación", "No. Contrato", "Estado contrato", "Fecha inicio", "Fecha terminación"],
      ["aaa-111", "Persona Uno", "1020304050", "180-123456", "Terminado", "01/01/2024", "31/12/2024"], ["AAA111", "Persona Dos", "900111222", "180123999.0", "Vigente", "45658", ""],
      ["AAA222", "Persona Tres", "52000111", "", "Vigente", "01/01/2025", ""], ["AAA333", "Persona", "1", "X-1", "Vigente", "01/02/2025", "01/01/2025"], ["TOTAL", "4"],
    ]);
    expect(con.columnas).toEqual({ referencia: "No. Contrato", desde: "Fecha inicio", hasta: "Fecha terminación" });
    expect(con.filas).toEqual([{ placa: "AAA111", referencia: "180-123456", desde: "2024-01-01", hasta: "2024-12-31" }, { placa: "AAA111", referencia: "180123999", desde: "2025-01-01", hasta: null }]);
    // La fila sin contrato es incompleta; la de fin anterior al inicio tiene su propio conteo.
    expect(con).toMatchObject({ incompletas: 1, finAntes: 1, repetidas: 0 });
    expect(contratosDeTabla([["Placa", "Contrato", "Inicio"], ["AAA111", "L-1", "01/01/2024"], ["AAA111", "L-1", "01/02/2024"]])).toMatchObject({ filas: [{ placa: "AAA111", referencia: "L-1", desde: "2024-02-01" }], repetidas: 1 });
    expect(JSON.stringify(con)).not.toMatch(/Persona|1020304050|900111222/);
    // Sin fila de títulos no se adivina: podría tomar una cédula como número de contrato.
    const sin = contratosDeTabla([["AAA111", "1020304050", "L-100", "01/01/2024", "31/12/2024"]]);
    expect(sin).toMatchObject({ filas: [], conTitulos: false });
    // «Placa del vehículo» es un título de placa, y la columna de cédula nunca se toma como contrato.
    const raro = contratosDeTabla([["Cliente", "Cédula", "PLACA DEL VEHÍCULO", "N° OBLIGACIÓN", "F. DESEMBOLSO", "F. TERMINACIÓN"], ["Persona Uno", "71234567", "CDZ301", "LS-3001", "01/02/2024", ""]]);
    expect(raro.filas).toEqual([{ placa: "CDZ301", referencia: "LS-3001", desde: "2024-02-01", hasta: null }]);
    const soloCedula = contratosDeTabla([["Placa vehículo", "Nombre", "Cédula locatario", "Inicio"], ["CDZ301", "Persona", "71234567", "01/02/2024"]]);
    expect(soloCedula).toMatchObject({ filas: [], columnas: { referencia: null } });
    expect([referenciaDeCelda("  A  1 "), referenciaDeCelda("=1+1"), referenciaDeCelda("x".repeat(41)), referenciaDeCelda("")]).toEqual(["A 1", null, null, null]);
  });

  it("el archivo de ejemplo que se ofrece para descargar se carga tal cual", () => {
    const ejemplo = contratosDeTabla(EJEMPLO_CONTRATOS);
    expect(ejemplo).toMatchObject({ conTitulos: true, incompletas: 0, finAntes: 0, columnas: { referencia: "No. Contrato", desde: "Fecha inicio", hasta: "Fecha terminación" } });
    expect(ejemplo.filas).toEqual([{ placa: "AAA000", referencia: "EJEMPLO-1", desde: "2025-02-01", hasta: "2028-01-31" }, { placa: "ZZZ999", referencia: "EJEMPLO-2", desde: "2026-03-15", hasta: null }]);
  });

  it("atribuye cada comparendo al contrato vigente el día de la infracción", async () => {
    const api = caller(await make("uno@kyverum.com"));
    expect(await api.contratos.cargar({ filas: FILAS })).toEqual({ nuevos: 2, actualizados: 0, agregados: 0, fueraDeFlota: [] });
    // Una placa que no está en la flota se avisa y no cuenta como vehículo.
    expect(await api.contratos.cargar({ filas: [{ placa: "QQQ111", referencia: "L-900", desde: "2025-01-01", hasta: null }] })).toEqual({ nuevos: 1, actualizados: 0, agregados: 0, fueraDeFlota: ["QQQ111"] });
    expect(await api.contratos.resumen()).toMatchObject({ contratos: 3, placas: 1, fueraDeFlota: 1 });
    await db().query("DELETE FROM contratos WHERE placa = 'QQQ111'");
    expect(await api.contratos.cargar({ filas: [{ ...FILAS[0], hasta: "2024-11-30" }, { placa: "ZZZ999", referencia: "L-300", desde: "2025-01-01", hasta: null }], agregar: true })).toEqual({ nuevos: 1, actualizados: 1, agregados: 1, fueraDeFlota: [] });
    const r = await api.contratos.resumen();
    expect(r).toMatchObject({ contratos: 3, placas: 2, fueraDeFlota: 0, vigentes: 2, porCobrar: { n: 3, valor: 1500 }, sinContrato: { n: 3, valor: 1050 }, cobrado: { n: 0, valor: 0 } });
    const lista = await api.contratos.recobro({});
    expect(lista.filas.map(item => [item.numero, item.referencia, item.valor, item.situacion])).toEqual([["C-PRIMERO", "L-100", 500, "Pendiente"], ["C-RESUELTO", "L-200", 300, "Ya no está pendiente"], ["C-SEGUNDO", "L-200", 700, "Pendiente"]]);
    expect((await api.contratos.recobro({ q: "l-200" })).total).toBe(2);
    expect((await api.contratos.recobro({ estado: "sin_contrato" })).filas.map(item => item.numero).sort()).toEqual(["C-ANTES", "C-OTRA", "C-SINFECHA"]);
    const contratos = await api.contratos.lista({});
    expect(contratos.contratos.map(item => [item.referencia, item.comparendos, item.valor, item.vigente])).toEqual([["L-200", 2, 1000, true], ["L-100", 1, 500, false], ["L-300", 0, 0, true]]);
    expect((await api.flota.detalle({ numero: "C-SEGUNDO" })).contrato).toEqual({ referencia: "L-200", desde: "2025-01-01", hasta: null, recobro: "por_cobrar" });
    expect((await api.flota.detalle({ numero: "C-ANTES" })).contrato).toBeNull();
  });

  it("lleva el estado del recobro solo de los comparendos propios y con contrato", async () => {
    const api = caller(await make("uno@kyverum.com"));
    await api.contratos.cargar({ filas: FILAS });
    expect(await api.contratos.marcar({ numeros: ["C-PRIMERO", "C-SEGUNDO", "C-ANTES", "C-AJENO", "NO-EXISTE"], estado: "cobrado", nota: "Cuenta de cobro 12" })).toEqual({ cambiados: 2 });
    expect(await api.contratos.marcar({ numeros: ["C-SEGUNDO"], estado: "recuperado" })).toEqual({ cambiados: 1 });
    expect(await api.contratos.resumen()).toMatchObject({ porCobrar: { n: 1, valor: 300 }, cobrado: { n: 1, valor: 500 }, recuperado: { n: 1, valor: 700 } });
    expect((await api.contratos.recobro({ estado: "cobrado" })).filas[0]).toMatchObject({ numero: "C-PRIMERO", nota: "Cuenta de cobro 12" });
    expect((await api.flota.detalle({ numero: "C-SEGUNDO" })).contrato?.recobro).toBe("recuperado");
    expect(await api.contratos.marcar({ numeros: ["C-PRIMERO"], estado: "por_cobrar" })).toEqual({ cambiados: 1 });
    // El servidor respeta los pasos de la pantalla: de «Por cobrar» no se salta a «Recuperado».
    expect(await api.contratos.marcar({ numeros: ["C-PRIMERO"], estado: "recuperado" })).toEqual({ cambiados: 0 });
    // En lote por búsqueda: todos los del contrato que están en ese estado.
    expect(await api.contratos.marcar({ filtro: { estado: "por_cobrar", q: "L-200" }, estado: "no_aplica" })).toEqual({ cambiados: 1 });
    expect(await api.contratos.marcar({ filtro: { estado: "no_aplica", q: "l-200" }, estado: "por_cobrar" })).toEqual({ cambiados: 1 });
    await expect(api.contratos.marcar({ estado: "cobrado" })).rejects.toThrow();
    // En lote por búsqueda: todos los del contrato que están en ese estado.
    expect(await api.contratos.marcar({ filtro: { estado: "por_cobrar", q: "L-200" }, estado: "no_aplica" })).toEqual({ cambiados: 1 });
    expect(await api.contratos.marcar({ filtro: { estado: "no_aplica", q: "l-200" }, estado: "por_cobrar" })).toEqual({ cambiados: 1 });
    await expect(api.contratos.marcar({ estado: "cobrado" })).rejects.toThrow();
    expect((await db().query("SELECT numero, estado FROM recobros ORDER BY numero")).rows).toEqual([{ numero: "C-SEGUNDO", estado: "recuperado" }]);
    // La otra empresa no ve nada de esto ni puede quitar un contrato ajeno.
    const otra = caller(await make("dos@kyverum.com"), 2);
    expect(await otra.contratos.resumen()).toMatchObject({ contratos: 0, sinContrato: { n: 1, valor: 800 } });
    await expect(otra.contratos.quitar({ id: 1 })).rejects.toThrow("El contrato no existe.");
    await api.contratos.quitar({ id: 2 });
    expect(await api.contratos.resumen()).toMatchObject({ contratos: 1, porCobrar: { n: 1, valor: 500 }, recuperado: { n: 0, valor: 0 } });
    await expect(api.contratos.cargar({ filas: [{ placa: "AAA111", referencia: "L-9", desde: "2025-02-01", hasta: "2025-01-01" }] })).rejects.toThrow();
  });

  it("el enlace del locatario muestra solo los comparendos de su contrato y deja de abrir al revocarlo o vencer", async () => {
    const api = caller(await make("uno@kyverum.com"));
    await api.contratos.cargar({ filas: FILAS });
    await expect(api.locatario.crear({ referencia: "NO-EXISTE", dias: 30 })).rejects.toThrow("no está cargado");
    await expect(api.locatario.crear({ referencia: "L-200", dias: 7 })).rejects.toThrow("vigencia");
    const lector = caller(await insertUser({ email: "lector@kyverum.com", name: "Lector", role: "usuario", passwordHash: await hashPassword("Clave-inicial-2026"), mustChangePassword: false, createdBy: null }));
    await expect(lector.locatario.crear({ referencia: "L-200", dias: 30 })).rejects.toThrow("consulta");
    const { ruta, id } = await api.locatario.crear({ referencia: "L-200", dias: 30 });
    const token = ruta.replace("/locatario/", "");
    expect(token).toMatch(/^loc_[A-Za-z0-9_-]{43}$/);
    // La base guarda la huella, nunca el enlace.
    expect((await db().query("SELECT count(*)::int AS n FROM enlaces_locatario WHERE huella = $1 OR prefijo = $1", [token])).rows[0].n).toBe(0);
    const portal = await portalDe(token);
    expect(portal).toMatchObject({ empresa: "EMPRESA UNO", referencia: "L-200", vehiculos: [{ placa: "AAA111", desde: "2025-01-01", hasta: null }], resumen: { total: 2, pendientes: 1, valorPendiente: 700 } });
    expect(portal!.comparendos.map(item => [item.numero, item.situacion, item.recobro])).toEqual([["C-SEGUNDO", "Pendiente", "Por cobrar"], ["C-RESUELTO", "Ya no está pendiente", "Por cobrar"]]);
    expect(JSON.stringify(portal)).not.toContain("C-AJENO");
    expect(JSON.stringify(portal)).not.toContain("C-PRIMERO");
    await expect(api.locatario.enlaces({ referencia: "L-200" })).resolves.toMatchObject([{ id, usos: 1, vigente: true }]);
    // Otra empresa no lo ve ni lo revoca; un enlace mal formado o inventado no abre.
    const otra = caller(await make("dos@kyverum.com"), 2);
    await expect(otra.locatario.enlaces({ referencia: "L-200" })).resolves.toEqual([]);
    await expect(otra.locatario.revocar({ id })).rejects.toThrow("ya no está vigente");
    expect(await portalDe("loc_" + "A".repeat(43))).toBeNull();
    expect(await portalDe("../../etc")).toBeNull();
    await api.locatario.revocar({ id });
    expect(await portalDe(token)).toBeNull();
    // Vencido tampoco abre, y una empresa desactivada deja de mostrarse.
    const otro = await api.locatario.crear({ referencia: "L-100", dias: 30 });
    const tokenOtro = otro.ruta.replace("/locatario/", "");
    expect(await portalDe(tokenOtro)).not.toBeNull();
    await db().query("UPDATE empresas SET activa = false WHERE id = 1");
    expect(await portalDe(tokenOtro)).toBeNull();
    await db().query("UPDATE empresas SET activa = true WHERE id = 1");
    await db().query("UPDATE enlaces_locatario SET vence = now() - interval '1 minute' WHERE id = $1", [otro.id]);
    expect(await portalDe(tokenOtro)).toBeNull();
    // A lo sumo cinco enlaces vigentes por contrato.
    for (let i = 0; i < 5; i += 1) await api.locatario.crear({ referencia: "L-200", dias: 30 });
    await expect(api.locatario.crear({ referencia: "L-200", dias: 30 })).rejects.toThrow("Revoca uno");
  });

  it("la carpeta PESV del locatario trae documentos, impuesto, siniestros, mantenimiento y el literal k, solo del contrato", async () => {
    await db().query("TRUNCATE siniestros, mantenimientos, lecturas_odometro");
    const api = caller(await make("uno@kyverum.com"));
    await api.contratos.cargar({ filas: FILAS });
    await db().query("UPDATE vehiculos SET marca = 'RENAULT', linea = 'DUSTER', modelo = 2024, soat_vence = (now() AT TIME ZONE 'America/Bogota')::date - 3, rtm_vence = (now() AT TIME ZONE 'America/Bogota')::date + 200 WHERE empresa_id = 1 AND placa = 'AAA111'");
    await db().query(`INSERT INTO impuestos (empresa_id, placa, vigencia, departamento, valor, estado) VALUES
      (1, 'AAA111', 2023, 'Valle', 100, 'al_dia'), (1, 'AAA111', 2025, 'Valle', 300, 'en_mora'), (2, 'AAA111', 2025, 'Ajeno', 999, 'en_cobro')`);
    await db().query(`INSERT INTO siniestros (empresa_id, placa, ocurrido, municipio, tipo, heridos, fallecidos, conductor, origen) VALUES
      (1, 'AAA111', '2025-02-10', 'Cali', 'heridos_leves', 1, 0, 'C-001', 'aseguradora'), (1, 'AAA111', '2024-05-01', 'Cali', 'solo_danos', 0, 0, NULL, 'locatario'),
      (2, 'AAA111', '2025-02-10', 'Ajeno', 'fatalidad', 0, 1, NULL, 'empresa')`);
    await db().query(`INSERT INTO mantenimientos (empresa_id, placa, fecha, kilometraje, tipo, descripcion, taller, costo, origen) VALUES
      (1, 'AAA111', '2025-03-01', 12000, 'preventivo', 'Cambio de aceite', 'Taller Uno', 350000, 'archivo'), (1, 'AAA111', '2024-03-01', 5000, 'correctivo', 'Frenos', 'Taller Uno', 100, 'archivo')`);
    await db().query("INSERT INTO lecturas_odometro (empresa_id, placa, leido, kilometraje, origen) VALUES (1, 'AAA111', '2024-06-01', 6000, 'empresa'), (1, 'AAA111', '2025-03-01', 12000, 'mantenimiento')");
    const { ruta } = await api.locatario.crear({ referencia: "L-200", dias: 30 });
    const portal = (await portalDe(ruta.replace("/locatario/", "")))!;
    const { carpeta } = portal;
    expect(carpeta.documentos).toMatchObject([{ placa: "AAA111", vehiculo: "RENAULT DUSTER 2024", soat: { estado: "vencido" }, rtm: { estado: "vigente" }, odometro: { kilometraje: 12000, leido: "2025-03-01" } }]);
    // Del contrato que empezó en 2025: ni la vigencia 2023, ni lo de 2024, ni lo de otra empresa.
    expect(carpeta.impuestos).toMatchObject([{ vigencia: 2025, estado: "en_mora", valor: 300 }]);
    expect(carpeta.siniestros).toEqual([{ placa: "AAA111", ocurrido: "2025-02-10", municipio: "Cali", tipo: "heridos_leves", texto: expect.any(String), heridos: 1, fallecidos: 0, laboral: null, reclamo: "Sin reclamación" }]);
    expect(carpeta.mantenimientos).toMatchObject([{ fecha: "2025-03-01", kilometraje: 12000, tipo: "Preventivo", taller: "Taller Uno" }]);
    expect(carpeta.infracciones).toEqual([{ anio: 2025, codigo: "C02", descripcion: null, n: 2, valor: 1000 }]);
    expect(portal.resumen).toMatchObject({ documentosVencidos: 1, impuestoPendiente: 1, siniestros: 1 });
    // Ni costos de la empresa ni códigos de conductor llegan al locatario.
    const texto = JSON.stringify(portal);
    for (const ajeno of ["C-001", "350000", "Ajeno", "Frenos"]) expect(texto).not.toContain(ajeno);
  });
});
