import { afterAll, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import fs from "node:fs";
import { activosDeTabla, kilometrajeDeCelda, mantenimientosDeTabla, riesgoDelActivo, siniestrosDeTabla, tipoSiniestroDe, type DatosRiesgo } from "@shared/activos";
import { valorDeCelda } from "@shared/impuestos";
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
const hoy = new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());
const correr = (dias: number) => new Date(Date.parse(`${hoy}T12:00:00Z`) + dias * 86_400_000).toISOString().slice(0, 10);

beforeAll(async () => {
  await db().query("DROP VIEW IF EXISTS comparendos_valor");
  await db().query("DROP FUNCTION IF EXISTS clave_autoridad(text) CASCADE");
  await db().query("DROP FUNCTION IF EXISTS pago_conocido(integer, text) CASCADE");
  await db().query("DROP TABLE IF EXISTS pesv_config, pesv_pasos, pesv_metas, pesv_actividades, pesv_mediciones, pesv_hallazgos, siniestros, mantenimientos, lecturas_odometro, papeleria_versiones, sede_credenciales, traslado_conductores, traslado_preparados, traslado_cartas, impuestos, asignaciones, conductores, enlaces_locatario, sesiones_cerradas, traslados, empresa_papeleria, contratos, recobros, camaras_autorizadas, camaras_cargas, api_claves, avisos, solicitudes_pago, resumenes_enviados, peticion_insistencias, cursos, pagos_registrados CASCADE");
  await db().query("DROP TABLE IF EXISTS autoridades, peticion_items, peticiones, cartera, vehiculos, consultas, corridas, envios, comparendos, derechos_peticion, importaciones, audit_log, users, empresas CASCADE");
  for (const file of fs.readdirSync("migrations").sort()) await db().query(fs.readFileSync(`migrations/${file}`, "utf8"));
});
beforeEach(async () => {
  await db().query("TRUNCATE siniestros, mantenimientos, lecturas_odometro, impuestos, asignaciones, conductores, contratos, recobros, cartera, vehiculos, audit_log, users, empresas RESTART IDENTITY CASCADE");
  await db().query("INSERT INTO empresas (nit, nombre) VALUES ('890903938', 'EMPRESA UNO'), ('900123456', 'EMPRESA DOS')");
  await db().query(
    `INSERT INTO vehiculos (empresa_id, placa, soat_vence, rtm_vence, documentos_resultado) VALUES
     (1, 'AAA111', $1, $2, 'ok'), (1, 'AAA222', $3, $3, 'ok'), (1, 'AAA333', NULL, NULL, 'otro_propietario'), (2, 'AAA111', NULL, NULL, NULL)`,
    [correr(-3), correr(200), correr(300)],
  );
  await db().query(
    `INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, valor_pagar, valor_infraccion, figura, nro_coactivo) VALUES
     (1, 'C-1', 'AAA111', 'Cali', 'C29', $1, 500, 500, true, 'MC-9'),
     (1, 'C-2', 'AAA111', 'Cali', 'C02', $1, 300, 300, true, NULL),
     (1, 'C-3', 'AAA222', 'Cali', 'C02', $2, NULL, 200, false, NULL)`,
    [correr(-20), correr(-500)],
  );
  await db().query("INSERT INTO contratos (empresa_id, placa, referencia, desde) VALUES (1, 'AAA111', 'LEA-1', '2024-01-01'), (1, 'AAA222', 'LEA-1', '2024-01-01')");
});
afterAll(async () => closeDb());

const base: DatosRiesgo = { estado: "activo", otroPropietario: false, soat: null, rtm: null, hoy: "2026-11-18", pendientes: 0, valorPendiente: 0, enCobroCoactivo: 0, impuestoMora: 0, impuestoCobro: 0, siniestros12: 0, siniestrosGraves12: 0, usaContratos: false, contratoVigente: false };

describe("riesgo del activo y lectura de archivos", () => {
  it("clasifica el riesgo con sus motivos, lo alto primero", () => {
    expect(riesgoDelActivo(base)).toEqual({ nivel: "bajo", motivos: [] });
    expect(riesgoDelActivo({ ...base, soat: "2026-11-30" })).toMatchObject({ nivel: "medio", motivos: [{ texto: "El seguro obligatorio vence en 12 días" }] });
    const alto = riesgoDelActivo({ ...base, rtm: "2026-11-17", pendientes: 3, enCobroCoactivo: 1, siniestros12: 2, siniestrosGraves12: 1 });
    expect(alto.nivel).toBe("alto");
    expect(alto.motivos.map(item => item.texto)).toEqual([
      "La revisión técnico-mecánica venció hace 1 día", "1 comparendo en cobro coactivo", "1 siniestro grave en los últimos 12 meses", "2 comparendos pendientes", "1 siniestro en los últimos 12 meses",
    ]);
    expect(riesgoDelActivo({ ...base, otroPropietario: true }).motivos[0]).toMatchObject({ nivel: "alto" });
    // Conciliado como vendido, deja de contar el registro de tránsito y los documentos; los comparendos sí.
    expect(riesgoDelActivo({ ...base, estado: "vendido", otroPropietario: true, soat: "2020-01-01", pendientes: 2 })).toEqual({ nivel: "medio", motivos: [{ clave: "fuera_con_pendientes", nivel: "medio", texto: "Salió del inventario y tiene 2 comparendos pendientes" }] });
    expect(riesgoDelActivo({ ...base, usaContratos: true }).motivos[0].texto).toMatch(/No tiene contrato vigente/);
  });

  it("lee centavos y kilometrajes sin inflar las cifras", () => {
    expect(["$ 1.234.567", "1,234,567", "1.234.567,50", "1234567.5", "45.300", "abc"].map(valorDeCelda)).toEqual([1234567, 1234567, 1234568, 1234568, 45300, null]);
    expect(["45.300", "45300 km", "1,200", "12.5", "-3"].map(kilometrajeDeCelda)).toEqual([45300, 45300, 1200, null, null]);
  });

  it("lee datos del activo, mantenimientos y siniestros sin tomar datos de personas", () => {
    const activos = activosDeTabla([
      ["Placa", "Marca", "Línea", "Número de chasis", "Fecha de entrega", "Valor comercial", "Kilometraje"],
      ["aaa-111", "Renault", "Duster", "9FBHSRAJBGM123456", "15/03/2024", "$ 85.000.000", "45.300"],
      ["AAA222", "Chevrolet", "", "123", "", "", ""],
      ["", "", "", "", "", "", ""],
    ]);
    expect(activos.filas).toEqual([
      { placa: "AAA111", marca: "Renault", linea: "Duster", vin: "9FBHSRAJBGM123456", entregado: "2024-03-15", valor: 85000000, kilometraje: 45300 },
      { placa: "AAA222", marca: "Chevrolet", linea: null, vin: null, entregado: null, valor: null, kilometraje: null },
    ]);
    expect(activos.vinInvalidos).toBe(1);
    const mant = mantenimientosDeTabla([
      ["Placa", "Fecha", "Kilometraje", "Trabajo realizado", "Taller", "Valor"],
      ["AAA111", "2026-10-01", "40.000", "Mantenimiento preventivo de 40.000 km", "Taller Uno", "650.000"],
      ["AAA111", "2026-10-15", "", "Reparación de frenos", "", ""],
      ["AAA111", "2026-10-20", "", "Lavado", "", ""],
      ["AAA111", "", "", "Correctivo", "", ""],
    ]);
    expect(mant.filas.map(item => [item.fecha, item.tipo, item.kilometraje, item.costo])).toEqual([["2026-10-01", "preventivo", 40000, 650000], ["2026-10-15", "correctivo", null, null]]);
    expect(mant).toMatchObject({ sinTipo: 1, incompletas: 1 });
    const sin = siniestrosDeTabla([
      ["Póliza", "Placa", "Fecha del siniestro", "Amparo", "Lesionados", "Nombre del conductor", "Cédula lesionado", "Ciudad", "Valor reclamado", "Valor pagado", "Estado"],
      ["P-1", "AAA111", "01/09/2026", "Responsabilidad civil", "2", "Ana Pérez", "52000111", "Medellín", "4.500.000", "", "En trámite"],
      ["P-1", "AAA222", "02/09/2026", "Pérdida parcial por daños", "0", "Luis", "79000222", "Cali", "1.200.000", "1.000.000", "Pagado"],
      ["P-1", "AAA222", "03/09/2026", "Asistencia", "", "", "", "", "", "", ""],
    ]);
    expect(sin.filas.map(item => [item.placa, item.tipo, item.heridos, item.costoDirecto, item.indemnizado, item.reclamo])).toEqual([["AAA111", "heridos_leves", 2, 4500000, null, "en_tramite"], ["AAA222", "solo_danos", 0, 1200000, 1000000, "pagado"]]);
    expect(sin.sinTipo).toBe(1);
    expect(JSON.stringify(sin)).not.toMatch(/Ana|Luis|52000111|79000222/);
    expect(tipoSiniestroDe("", 0, 1)).toBe("fatalidad");
    expect(tipoSiniestroDe("Hurto total", 0, 0)).toBe("hurto");
  });
});

describe("control del activo", () => {
  it("ordena la flota por riesgo y arma la ficha con todo lo del vehículo", async () => {
    const api = caller(await make("uno@kyverum.com"));
    const riesgo = await api.activos.riesgo({});
    expect(riesgo.filas.map(item => [item.placa, item.nivel])).toEqual([["AAA111", "alto"], ["AAA333", "alto"], ["AAA222", "bajo"]]);
    expect(riesgo.filas[0].motivos.map(item => item.texto)).toEqual(["El seguro obligatorio venció hace 3 días", "1 comparendo en cobro coactivo", "1 comparendo pendiente"]);
    // AAA333 no tiene contrato, pero ya es alto por no figurar a nombre de la empresa.
    expect(riesgo.filas[1].motivos.map(item => item.texto)).toEqual(["Ya no figura a nombre de la empresa en el registro de tránsito y no se ha conciliado", "No tiene contrato vigente cargado: no se sabe a quién cobrarle lo que genere"]);

    await api.hojaVida.guardarSiniestro({ datos: { placa: "AAA222", ocurrido: correr(-10), tipo: "solo_danos", origen: "aseguradora", costoDirecto: 1_000_000, indemnizado: 800_000, municipio: "Cali" } });
    await api.hojaVida.guardarMantenimiento({ placa: "AAA222", fecha: correr(-61), kilometraje: 20_000, tipo: "preventivo", descripcion: "Cambio de aceite", costo: 300_000 });
    await api.hojaVida.guardarLectura({ placa: "AAA222", leido: correr(-1), kilometraje: 23_000 });
    await api.activos.guardarDatos({ placa: "AAA222", marca: "Renault", linea: "", vin: "9fbhs-rajbgm123456", entregado: "2024-01-01", valor: 80_000_000 });
    const ficha = await api.activos.ficha({ placa: "aaa222" });
    expect(ficha.vehiculo).toMatchObject({ marca: "Renault", linea: null, vin: "9FBHSRAJBGM123456", valor: 80_000_000 });
    expect(ficha.situacion).toMatchObject({ nivel: "medio", contrato: { referencia: "LEA-1" }, costo: { siniestros: 200_000, mantenimiento: 300_000, multas: 0, total: 500_000 } });
    expect(ficha.situacion.motivos.map(item => item.texto)).toEqual(["1 siniestro en los últimos 12 meses"]);
    expect(ficha.odometro).toMatchObject({ ultima: { kilometraje: 23_000 }, kmMes: 1_522 });
    expect(ficha.comparendos).toMatchObject({ total: 1 });
    await expect(api.activos.ficha({ placa: "ZZZ999" })).rejects.toThrow("no está en la flota");

    const resumen = await api.activos.resumen();
    expect(resumen).toMatchObject({ vehiculos: 3, alto: 2, medio: 1, bajo: 0, porConciliar: 1, siniestros12: 1, costo: { multas: 800, siniestros: 200_000, mantenimiento: 300_000 } });
    expect(resumen.motivos[0]).toMatchObject({ nivel: "alto" });
    // Indicadores de la gerencia: tres vehículos en el inventario; AAA111 con comparendos y seguro vencido; AAA333 sin conciliar.
    expect(resumen.indicadores).toMatchObject({
      exposicion: { vehiculos: 1, base: 3 }, siniestralidad: { siniestros: 1, base: 3 },
      documentos: { vencidos: 1, base: 3 }, sinControl: { vehiculos: 1, base: 3 }, contratosEnCausal: 1, contratos: 1,
    });
    // Cada indicador filtra lo que cuenta: el grupo trae los mismos vehículos.
    expect((await api.activos.riesgo({ motivo: "documentos_vencidos" })).filas.map(item => item.placa)).toEqual(["AAA111"]);
    expect((await api.activos.riesgo({ motivo: "con_pendientes" })).total).toBe(resumen.indicadores.exposicion.vehiculos);
  });

  it("agrupa el cumplimiento por contrato con lo que falta cobrar", async () => {
    const api = caller(await make("uno@kyverum.com"));
    await db().query("INSERT INTO recobros (empresa_id, numero, estado) VALUES (1, 'C-2', 'cobrado')");
    const cumplimiento = await api.activos.cumplimiento({});
    expect(cumplimiento).toMatchObject({ total: 1, sinContrato: 1 });
    expect(cumplimiento.filas[0]).toMatchObject({ referencia: "LEA-1", placas: ["AAA111", "AAA222"], nivel: "alto", pendientes: 2, valor: 800, documentosVencidos: 1, porCobrar: { n: 2, valor: 700 } });
    expect(cumplimiento.filas[0].motivos[0]).toBe("AAA111: El seguro obligatorio venció hace 3 días");
    expect((await api.activos.cumplimiento({ q: "aaa2" })).total).toBe(1);
    expect((await api.activos.cumplimiento({ nivel: "bajo" })).total).toBe(0);
  });

  it("concilia el inventario con fecha y deja rastro", async () => {
    const api = caller(await make("uno@kyverum.com"));
    expect((await api.activos.conciliacion({})).filas.map(item => item.placa)).toEqual(["AAA333"]);
    await expect(api.activos.estado({ placas: ["AAA333"], estado: "vendido" })).rejects.toThrow("desde qué fecha");
    expect(await api.activos.estado({ placas: ["AAA333"], estado: "vendido", desde: "2026-01-15", nota: "Venta al locatario" })).toEqual({ cambiados: 1 });
    const conciliacion = await api.activos.conciliacion({ ver: "fuera" });
    expect(conciliacion.cuentas).toEqual({ porConciliar: 0, porAclarar: 0, fuera: 1 });
    expect(conciliacion.filas[0]).toMatchObject({ placa: "AAA333", estado: "vendido", desde: "2026-01-15", nota: "Venta al locatario" });
    expect((await api.activos.riesgo({ q: "AAA333" })).filas[0]).toMatchObject({ nivel: "bajo" });
    // De vuelta en la flota, la fecha se borra.
    await api.activos.estado({ placas: ["AAA333"], estado: "activo", desde: "2026-01-15" });
    expect((await db().query("SELECT estado_desde FROM vehiculos WHERE placa = 'AAA333'")).rows[0].estado_desde).toBeNull();
    expect((await db().query("SELECT count(*)::int AS n FROM audit_log WHERE action = 'activos.estado'")).rows[0].n).toBe(2);
  });

  it("registra siniestros y mantenimientos solo con números y códigos, por empresa y con permisos", async () => {
    const api = caller(await make("uno@kyverum.com"));
    await expect(api.hojaVida.guardarSiniestro({ datos: { placa: "AAA111", ocurrido: correr(-1), tipo: "fatalidad", origen: "locatario" } })).rejects.toThrow("número de fallecidos");
    await expect(api.hojaVida.guardarSiniestro({ datos: { placa: "AAA111", ocurrido: correr(-1), tipo: "heridos_leves", origen: "locatario", heridos: 1, conductor: "1012345678" } })).rejects.toThrow("código interno");
    await expect(api.hojaVida.guardarSiniestro({ datos: { placa: "AAA111", ocurrido: correr(2), tipo: "solo_danos", origen: "locatario" } })).rejects.toThrow("futura");
    const { id } = await api.hojaVida.guardarSiniestro({ datos: { placa: "AAA111", ocurrido: correr(-1), tipo: "heridos_leves", origen: "locatario", heridos: 1, conductor: "c-7" } });
    const lista = await api.hojaVida.siniestros({});
    expect(lista.filas[0]).toMatchObject({ id, placa: "AAA111", conductor: "C-7", contrato: "LEA-1" });
    expect(lista.ultimoAnio).toMatchObject({ siniestros: 1, heridos: 1, graves: 0 });
    await api.hojaVida.guardarSiniestro({ id, datos: { placa: "AAA111", ocurrido: correr(-1), tipo: "heridos_graves", origen: "locatario", heridos: 1 } });
    expect((await api.hojaVida.siniestros({})).ultimoAnio.graves).toBe(1);

    // Carga de la aseguradora: no repite el que ya estaba, avisa los de fuera de la flota.
    const carga = { origen: "aseguradora" as const, filas: [
      { placa: "AAA111", ocurrido: correr(-1), tipo: "heridos_graves" as const, heridos: 1, fallecidos: 0, municipio: null, costoDirecto: null, indemnizado: null, reclamo: "en_tramite" as const },
      { placa: "AAA222", ocurrido: correr(-5), tipo: "solo_danos" as const, heridos: 0, fallecidos: 0, municipio: "Cali", costoDirecto: 100, indemnizado: null, reclamo: "sin_reclamo" as const },
      { placa: "ZZZ999", ocurrido: correr(-5), tipo: "hurto" as const, heridos: 0, fallecidos: 0, municipio: null, costoDirecto: null, indemnizado: null, reclamo: "sin_reclamo" as const },
    ] };
    expect(await api.hojaVida.cargarSiniestros(carga)).toEqual({ nuevos: 1, yaEstaban: 1, fueraDeFlota: 1 });
    expect(await api.hojaVida.cargarSiniestros(carga)).toEqual({ nuevos: 0, yaEstaban: 2, fueraDeFlota: 1 });

    // El mantenimiento con kilometraje deja lectura; el odómetro no retrocede.
    await api.hojaVida.guardarMantenimiento({ placa: "AAA111", fecha: correr(-60), kilometraje: 30_000, tipo: "preventivo" });
    await expect(api.hojaVida.guardarMantenimiento({ placa: "AAA111", fecha: correr(-60), kilometraje: 30_000, tipo: "preventivo" })).rejects.toThrow("ya está registrado");
    await expect(api.hojaVida.guardarLectura({ placa: "AAA111", leido: correr(-1), kilometraje: 29_000 })).rejects.toThrow("no retrocede");
    // Un mantenimiento posterior con menos kilómetros tampoco entra (antes se aceptaba y la ficha mostraba menos km).
    await expect(api.hojaVida.guardarMantenimiento({ placa: "AAA111", fecha: correr(-30), kilometraje: 5_000, tipo: "correctivo" })).rejects.toThrow("no retrocede");
    expect(await api.hojaVida.cargarMantenimientos({ filas: [
      { placa: "AAA111", fecha: correr(-60), tipo: "preventivo", kilometraje: 30_000, descripcion: null, taller: null, costo: null },
      { placa: "AAA111", fecha: correr(-10), tipo: "correctivo", kilometraje: 31_000, descripcion: "Frenos", taller: "Taller", costo: 400_000 },
    ] })).toEqual({ nuevos: 1, fueraDeFlota: 0, yaEstaban: 1 });
    expect((await api.hojaVida.mantenimientos({})).ultimoAnio).toMatchObject({ preventivos: 1, correctivos: 1, costo: 400_000, vehiculos: 1 });
    expect((await api.activos.ficha({ placa: "AAA111" })).odometro.lecturas.map(item => item.kilometraje)).toEqual([31_000, 30_000]);

    // Otra empresa no ve ni toca lo de esta; una cuenta de consulta no registra.
    const otra = caller(await make("dos@kyverum.com"), 2);
    expect((await otra.hojaVida.siniestros({})).total).toBe(0);
    await expect(otra.hojaVida.quitarSiniestro({ id })).rejects.toThrow("ya no está registrado");
    await expect(otra.hojaVida.guardarSiniestro({ datos: { placa: "AAA333", ocurrido: correr(-1), tipo: "solo_danos", origen: "empresa" } })).rejects.toThrow("no está en la flota");
    const consulta = caller(await make("consulta@kyverum.com", "usuario"));
    await expect(consulta.hojaVida.quitarSiniestro({ id })).rejects.toThrow("de consulta");
    await expect(consulta.activos.estado({ placas: ["AAA111"], estado: "baja", desde: "2026-01-01" })).rejects.toThrow("de consulta");
    expect((await consulta.hojaVida.siniestros({})).total).toBe(2);
    await api.hojaVida.quitarSiniestro({ id });
    expect((await api.hojaVida.siniestros({})).total).toBe(1);
  });

  it("carga los datos del activo por archivo sin borrar lo que ya estaba", async () => {
    const api = caller(await make("uno@kyverum.com"));
    await api.activos.guardarDatos({ placa: "AAA111", marca: "Mazda", linea: "CX-30", vin: "", entregado: null, valor: null });
    expect(await api.activos.cargarDatos({ filas: [
      { placa: "AAA111", marca: null, linea: null, vin: "9FBHSRAJBGM123456", entregado: "2024-03-15", valor: 90_000_000, kilometraje: 12_000 },
      { placa: "ZZZ999", marca: "Kia", linea: null, vin: null, entregado: null, valor: null, kilometraje: null },
    ] })).toEqual({ actualizados: 1, lecturas: 1, fuera: 1 });
    expect((await api.activos.ficha({ placa: "AAA111" })).vehiculo).toMatchObject({ marca: "Mazda", linea: "CX-30", vin: "9FBHSRAJBGM123456", entregado: "2024-03-15", valor: 90_000_000 });
    await expect(api.activos.guardarDatos({ placa: "AAA111", marca: "", linea: "", vin: "123", entregado: null, valor: null })).rejects.toThrow("17 letras");
  });
});
