import { afterAll, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import fs from "node:fs";
import { impuestosDeTabla, valorDeCelda, vigenciaDeCelda } from "@shared/impuestos";
import { hashPassword } from "./auth/passwords";
import { closeDb, db, insertUser, type User } from "./db";
import { CONECTORES, consultarImpuesto } from "./impuestos/consultar";
import { fechaPortal, leerHistorico, leerListado, pesos, unirVigencias } from "./impuestos/cundinamarca";
import { adaptadorDe, tieneConector } from "./impuestos/portales";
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
  await db().query("TRUNCATE impuestos, vehiculos, empresas RESTART IDENTITY CASCADE");
  await db().query("INSERT INTO empresas (nit, nombre) VALUES ('890903938', 'EMPRESA UNO'), ('900123456', 'EMPRESA DOS')");
  await db().query(`INSERT INTO vehiculos (empresa_id, placa, departamento_matricula, servicio) VALUES
    (1, 'AAA111', 'ANTIOQUIA', 'Particular'), (1, 'AAA222', 'ANTIOQUIA', 'Público'),
    (1, 'BBB111', 'BOLIVAR', 'Particular'), (1, 'CCC111', NULL, 'Particular'), (2, 'AAA111', 'ANTIOQUIA', 'Particular')`);
});
afterAll(async () => { await closeDb(); });

describe("impuesto vehicular", () => {
  it("lee las vigencias de un archivo sin tomar datos de personas", () => {
    expect([vigenciaDeCelda("2024"), vigenciaDeCelda("2024.0"), vigenciaDeCelda("2024-05-01"), vigenciaDeCelda("24"), vigenciaDeCelda("3000")]).toEqual([2024, 2024, 2024, null, null]);
    expect([valorDeCelda("$ 1.234.567"), valorDeCelda("1,234,567"), valorDeCelda("0"), valorDeCelda("texto"), valorDeCelda("")]).toEqual([1234567, 1234567, 0, null, null]);
    const leido = impuestosDeTabla([
      ["Estado de cuenta"],
      ["Placa", "Propietario", "Cédula", "Vigencia", "Valor a pagar", "Estado", "Fecha límite"],
      ["AAA111", "Ana", "52000111", "2024", "$ 1.200.000", "En mora", "2024-06-30"],
      ["AAA111", "Ana", "52000111", "2025", "0", "Al día", ""],
      ["AAA111", "Ana", "52000111", "2026", "900.000", "Cobro coactivo", "2026-07-31"],
      ["ZZZ999", "", "", "", "", "", ""],
    ]);
    expect(leido.filas).toEqual([
      { placa: "AAA111", vigencia: 2024, valor: 1200000, estado: "en_mora", vence: "2024-06-30" },
      { placa: "AAA111", vigencia: 2025, valor: 0, estado: "al_dia", vence: null },
      { placa: "AAA111", vigencia: 2026, valor: 900000, estado: "en_cobro", vence: "2026-07-31" },
    ]);
    expect(leido).toMatchObject({ incompletas: 1, columnas: { vigencia: "Vigencia", valor: "Valor a pagar" } });
    expect(JSON.stringify(leido)).not.toMatch(/Ana|52000111/);
  });

  it("clasifica el portal de cada departamento", () => {
    expect(adaptadorDe("BOLIVAR")).toMatchObject({ estado: "automatico" });
    expect(adaptadorDe("Antioquia")).toMatchObject({ estado: "captcha" });
    expect(adaptadorDe("VALLE")).toMatchObject({ estado: "captcha" });
    expect(adaptadorDe("TOLIMA")).toMatchObject({ estado: "colombia" });
    expect(adaptadorDe("CHOCO")).toMatchObject({ estado: "manual" });
    expect(adaptadorDe("PAIS INVENTADO")).toBeNull();
    expect([tieneConector("BOGOTA D.C."), tieneConector("BOGOTA"), tieneConector("BOLIVAR"), tieneConector("CUNDINAMARCA"), tieneConector("ANTIOQUIA"), tieneConector("VALLE"), tieneConector("ATLANTICO")]).toEqual([true, true, true, true, true, true, false]);
  });

  it("cada portal exige lo suyo antes de salir a la red, y sin conector no consulta", async () => {
    const api = caller(await make("uno@kyverum.com"));
    delete process.env.CAPSOLVER_KEY;
    delete process.env.IMPUESTO_PROXY;
    await db().query("INSERT INTO vehiculos (empresa_id, placa, departamento_matricula, servicio) VALUES (1, 'DDD111', 'BOGOTA D.C.', 'Particular'), (1, 'EEE111', 'CUNDINAMARCA', 'Particular'), (1, 'GGG111', 'ATLANTICO', 'Particular')");
    await expect(api.impuestos.consultar({ placa: "DDD111" })).rejects.toThrow(/no está disponible en este momento/);
    await expect(api.impuestos.consultar({ placa: "EEE111" })).rejects.toThrow(/no está disponible en este momento/);
    await expect(api.impuestos.consultar({ placa: "AAA111" })).rejects.toThrow(/no está disponible en este momento/);
    await expect(api.impuestos.consultar({ placa: "GGG111" })).rejects.toThrow(/carga el estado de cuenta desde un archivo/);
    // Ningún mensaje que llega a la empresa dice cómo ni dónde se obtiene el dato.
    for (const placa of ["DDD111", "EEE111", "AAA111", "GGG111"]) {
      const mensaje = await api.impuestos.consultar({ placa }).then(() => "", (e: Error) => e.message);
      expect(mensaje).not.toMatch(/capsolver|proxy|captcha|portal|colombia|IMPUESTO_|CAPSOLVER_/i);
    }
    await expect(api.impuestos.consultar({ placa: "AAA222" })).rejects.toThrow(/servicio público/);
  });

  it("guarda lo que el portal afirma: vigencias, «sin registro» o error, y la pantalla no inventa «al día»", async () => {
    const api = caller(await make("uno@kyverum.com"));
    process.env.IMPUESTO_PROXY = "http://prueba:prueba@127.0.0.1:9";
    const original = CONECTORES.CUNDINAMARCA;
    await db().query("INSERT INTO vehiculos (empresa_id, placa, departamento_matricula, servicio) VALUES (1, 'FFF111', 'CUNDINAMARCA', 'Particular'), (1, 'FFF222', 'CUNDINAMARCA', 'Particular'), (1, 'FFF333', 'CUNDINAMARCA', 'Particular')");
    try {
      CONECTORES.CUNDINAMARCA = async () => ({ vigencias: [{ vigencia: 2025, valor: 850_500, estado: "en_mora", vence: null }, { vigencia: 2026, valor: 0, estado: "al_dia", vence: null }] });
      await expect(api.impuestos.consultar({ placa: "FFF111" })).resolves.toMatchObject({ vigencias: 2, debe: 1, resultado: "portal" });
      CONECTORES.CUNDINAMARCA = async () => ({ vigencias: [] });
      await expect(api.impuestos.consultar({ placa: "FFF222" })).resolves.toMatchObject({ vigencias: 0, resultado: "sin_registro" });
      // Una placa que ya tenía vigencias y ahora vuelve vacía no pasa a «sin registro»: queda como intento fallido.
      await db().query("INSERT INTO vehiculos (empresa_id, placa, departamento_matricula, servicio) VALUES (1, 'FFF444', 'CUNDINAMARCA', 'Particular')");
      CONECTORES.CUNDINAMARCA = async () => ({ vigencias: [{ vigencia: 2026, valor: null, estado: "en_mora", vence: null }] });
      await consultarImpuesto(1, "FFF444", null);
      CONECTORES.CUNDINAMARCA = async () => ({ vigencias: [] });
      await expect(consultarImpuesto(1, "FFF444", null)).rejects.toThrow(/No fue posible actualizar/);
      expect((await db().query("SELECT impuesto_resultado, impuesto_at IS NOT NULL AS con_fecha FROM vehiculos WHERE placa = 'FFF444'")).rows[0]).toEqual({ impuesto_resultado: "error", con_fecha: true });
      CONECTORES.CUNDINAMARCA = async () => { throw new Error("tiempo agotado"); };
      await expect(api.impuestos.consultar({ placa: "FFF333" })).rejects.toThrow(/No fue posible actualizar el impuesto de esta placa/);
      await expect(api.impuestos.consultar({ placa: "FFF333" })).rejects.not.toThrow(/tiempo agotado/);
    } finally { CONECTORES.CUNDINAMARCA = original; delete process.env.IMPUESTO_PROXY; }
    const filas = (await api.impuestos.lista({ departamento: "CUNDINAMARCA" })).filas;
    const de = (placa: string) => filas.find(f => f.placa === placa)!;
    expect(de("FFF111")).toMatchObject({ deuda: 850_500, pendientes: 1, vigencias: 2, sinRegistro: false, fallo: false });
    expect(de("FFF222")).toMatchObject({ deuda: 0, pendientes: 0, vigencias: 0, sinRegistro: true });
    // El error no marca la fecha de actualización: no se lee como actualizado ni como «al día».
    expect(de("FFF333")).toMatchObject({ vigencias: 0, fallo: true, actualizado: null });
    // La respuesta no expone de dónde vino el dato.
    expect(JSON.stringify(filas)).not.toMatch(/portal|resultado|fuente/);
  });

  it("lee el histórico de pagos de Cundinamarca y lo une con lo adeudado", () => {
    // Estructura real de KFZ871 del 13/11/2026 (valores reales de la flota, sin datos de personas).
    const html = `<table><tr><td>Placa:</td><td>KFZ871</td></tr><tr><td>Modelo:</td><td>2022</td></tr></table>
      <table><tr><th>Vigencia</th><th>Formulario</th><th>Fecha</th><th>Valor Pago</th><th>Avaluo</th><th>Estado Proceso</th><th>Detalle</th></tr>
      <tr><td>2021</td><td>217446697551</td><td>2021-08-20</td><td>1.110.400</td><td>$104.201.681</td><td></td><td></td></tr>
      <tr><td>2026</td><td>78030177739213</td><td>26-04-2026</td><td>2.945.700</td><td>$119.702.000</td><td></td><td></td></tr></table>`;
    const pagadas = leerHistorico(html)!;
    expect(pagadas).toEqual([
      { vigencia: 2021, valor: 0, estado: "al_dia", vence: null, fechaPago: "2021-08-20", valorPagado: 1_110_400, avaluo: 104_201_681, formulario: "217446697551", proceso: null },
      { vigencia: 2026, valor: 0, estado: "al_dia", vence: null, fechaPago: "2026-04-26", valorPagado: 2_945_700, avaluo: 119_702_000, formulario: "78030177739213", proceso: null },
    ]);
    expect(leerHistorico("<p>sin tabla</p>")).toBeNull();
    expect([fechaPortal("2025-04-23"), fechaPortal("26-03-2026"), fechaPortal("")]).toEqual(["2025-04-23", "2026-03-26", null]);
    // Una vigencia con deuda manda; conserva el pago parcial y el avalúo del histórico.
    const unidas = unirVigencias(pagadas, [{ vigencia: 2026, valor: 300_000, estado: "en_mora", vence: null }, { vigencia: 2024, valor: 900_000, estado: "en_cobro", vence: null }]);
    expect(unidas.map(v => [v.vigencia, v.estado, v.valor, v.valorPagado, v.avaluo])).toEqual([
      [2026, "en_mora", 300_000, 2_945_700, 119_702_000],
      [2024, "en_cobro", 900_000, null, null],
      [2021, "al_dia", 0, 1_110_400, 104_201_681],
    ]);
  });

  it("lee la liquidación de Cundinamarca por el título de las columnas", () => {
    const titulos = "<tr><th>Vigencia</th><th>Fecha Pago</th><th>Valor Impuesto</th><th>Descuentos Ingreso</th><th>Descuentos ProntoP</th><th>Impuesto Real</th><th>Mora Real</th><th>Sancion Real</th><th>Otros Descuentos</th><th>Mora</th><th>Sancion</th><th>Gastos Admin.</th><th>Costas</th><th>Aporte Voluntario</th><th>Sub Total</th><th>Total Pagar</th><th>Avaluo</th></tr>";
    const fila = (anio: string, total: string) => `<tr><td>${anio}</td><td>31/07/${anio}</td><td>900.000</td><td>0</td><td>0</td><td>900.000</td><td>0</td><td>0</td><td>0</td><td>120.000</td><td>0</td><td>0</td><td>0</td><td>0</td><td>1.020.000</td><td>${total}</td><td>60.000.000</td></tr>`;
    const totales = "<tr><td>TOTALES</td><td>0</td><td>0</td></tr>";
    const pagina = (cuerpo: string) => `<table>${titulos}<tr><td colspan=17>Se&ntilde;or Contribuyente ... PARA EL PAGO DE LA VIGENCIA 2021 ...</td></tr>${cuerpo}${totales}</table>`;
    // Caso real del 13/11/2026 (POS724 y otros): sin vigencias con deuda y totales en cero.
    expect(leerListado(pagina("<tr><td>VIGENCIAS CON PROCESO FISCAL O COACTIVO ABIERTO</td></tr><tr><td>VIGENCIAS SIN PROCESO Y CON DEUDA</td></tr>"), 2026))
      .toEqual([{ vigencia: 2026, valor: 0, estado: "al_dia", vence: null }]);
    // Con deuda en las tres secciones.
    expect(leerListado(pagina(`<tr><td>VIGENCIAS CON PROCESO FISCAL O COACTIVO ABIERTO</td></tr>${fila("2022", "1.020.000")}<tr><td>VIGENCIAS SIN PROCESO Y CON DEUDA</td></tr>${fila("2025", "$ 850.500")}<tr><td>VIGENCIAS SIN PARAMETRIZACION Y CON DEUDA</td></tr><tr><td>VIGENCIA</td></tr><tr><td>2019</td></tr>`), 2026)).toEqual([
      { vigencia: 2022, valor: 1_020_000, estado: "en_cobro", vence: null },
      { vigencia: 2025, valor: 850_500, estado: "en_mora", vence: null },
      { vigencia: 2019, valor: null, estado: "en_mora", vence: null },
    ]);
    // Una página sin la tabla esperada no se interpreta como «al día».
    expect(leerListado("<html><body>Mantenimiento</body></html>", 2026)).toBeNull();
    expect([pesos("1.234.567"), pesos("$ 1.234.567"), pesos("1,234,567"), pesos("1.234.567,00"), pesos("0"), pesos("")]).toEqual([1_234_567, 1_234_567, 1_234_567, 1_234_567, 0, null]);
  });

  it("carga solo placas de la flota, agrupa por departamento y lista por deuda", async () => {
    const api = caller(await make("uno@kyverum.com"));
    expect(await api.impuestos.cargar({ filas: [
      { placa: "AAA111", vigencia: 2026, valor: 1_200_000, estado: "en_mora", vence: "2026-07-31" },
      { placa: "AAA111", vigencia: 2025, valor: 0, estado: "al_dia", vence: null },
      { placa: "BBB111", vigencia: 2026, valor: 300_000, estado: "en_cobro", vence: null },
      { placa: "ZZZ000", vigencia: 2026, valor: 999, estado: "en_mora", vence: null },
    ] })).toEqual({ recibidas: 4, cargadas: 3, ajenas: 1 });
    expect(await api.impuestos.resumen()).toEqual({
      anio: expect.any(Number), particulares: 2, publicos: 1, deben: 2, deuda: 1_500_000, debenSinValor: 0, coactivo: 1, alDia: 0, sinInfo: 0, pagadoAnio: 0, pagaronAnio: 0,
      departamentos: [{ departamento: "ANTIOQUIA", vehiculos: 2, particulares: 1 }, { departamento: "BOLIVAR", vehiculos: 1, particulares: 1 }],
    });
    expect(await api.impuestos.resumen({ departamento: "BOLIVAR" })).toMatchObject({ particulares: 1, publicos: 0, deben: 1, deuda: 300_000, coactivo: 1 });
    const lista = await api.impuestos.lista({});
    // CCC111 queda fuera: no tiene departamento de matrícula. Primero el cobro coactivo, luego la deuda; los públicos al final.
    expect(lista.filas.map(item => [item.placa, item.deuda, item.publico])).toEqual([
      ["BBB111", 300_000, false], ["AAA111", 1_200_000, false], ["AAA222", 0, true],
    ]);
    expect((await api.impuestos.lista({ ver: "publicos" })).filas.map(i => i.placa)).toEqual(["AAA222"]);
    expect((await api.impuestos.lista({ ver: "deben" })).filas.map(i => i.placa)).toEqual(["BBB111", "AAA111"]);
    expect((await api.impuestos.lista({ ver: "coactivo" })).filas.map(i => i.placa)).toEqual(["BBB111"]);
    expect((await api.impuestos.lista({ departamento: "BOLIVAR" })).filas.map(i => i.placa)).toEqual(["BBB111"]);
    expect((await api.impuestos.vigencias({ placa: "aaa111" })).map(i => [i.vigencia, i.estado])).toEqual([[2026, "en_mora"], [2025, "al_dia"]]);
    // Un vehículo sin departamento ni servicio conocidos (cargado por archivo antes de verificarlo) cuenta en las cifras y
    // en los filtros: antes «no es público» daba nulo con el servicio vacío y lo dejaba fuera de todo.
    await db().query("INSERT INTO vehiculos (empresa_id, placa) VALUES (1, 'DDD111')");
    await api.impuestos.cargar({ filas: [{ placa: "DDD111", vigencia: 2026, valor: 50_000, estado: "en_mora", vence: null }] });
    expect(await api.impuestos.resumen()).toMatchObject({ deben: 3, deuda: 1_550_000 });
    expect((await api.impuestos.lista({ ver: "deben" })).filas.map(i => i.placa)).toContain("DDD111");
    // Otra empresa no ve ni carga sobre la flota de esta.
    const otra = caller(await make("dos@kyverum.com"), 2);
    expect((await otra.impuestos.lista({})).filas.every(i => i.deuda === 0)).toBe(true);
  });
});
