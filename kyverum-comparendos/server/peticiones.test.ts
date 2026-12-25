import { correspondeInsistir, esHabil } from "@shared/habiles";
import { impuestosDeTabla } from "@shared/impuestos";
import { papeleriaDelDocumento } from "./papeleria";
import { afterAll, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import fs from "node:fs";
import { hashPassword } from "./auth/passwords";
import { SESSION_COOKIE, verifySession } from "./auth/session";
import { resetThrottle } from "./auth/throttle";
import { closeDb, db, getUserByEmail, getUserById, insertUser, type User } from "./db";
import { argumentosDe } from "@shared/argumentos";
import { resumen } from "./correo";
import { leerPagos } from "./pagos";
import { MOTIVO_DE_SALIDA, SIN_SEGUIMIENTO_POR_NIT, aplicarPagos, seguirPorNit } from "./registro";
import { senales } from "./simit";
import { appRouter } from "./routers";
import { tareasDe } from "./tareas";
import type { Context } from "./trpc";

// Base propia de pruebas: TEST_DATABASE_URL (por defecto, comparendos_test en el PostgreSQL local).
process.env.DATABASE_URL = process.env.TEST_DATABASE_URL ?? "postgres:///comparendos_test";
process.env.SESSION_SECRET = "x".repeat(48);

const KEY = "Clave-inicial-2026";

function caller(user: User | null, ip = "10.0.0.1") {
  const cookies: Record<string, string> = {};
  const ctx: Context = {
    req: { ip, socket: {} as never, headers: {} },
    res: { cookie: vi.fn((name: string, value: string) => { cookies[name] = value; }) as never, clearCookie: vi.fn() as never },
    user,
    empresaId: user ? user.empresaId ?? 1 : null,
  };
  return { api: appRouter.createCaller(ctx), cookies, ctx };
}

async function make(email: string, role: User["role"], extra: { mustChangePassword?: boolean } = {}) {
  return insertUser({ email, name: `Persona ${role}`, role, passwordHash: await hashPassword(KEY), mustChangePassword: extra.mustChangePassword ?? false, createdBy: null });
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
  resetThrottle();
  await db().query("TRUNCATE impuestos, asignaciones, conductores, enlaces_locatario, resumenes_enviados, cursos, pagos_registrados, autoridades, peticion_items, peticiones, cartera, vehiculos, consultas, envios, comparendos, derechos_peticion, importaciones, audit_log, users, empresas RESTART IDENTITY CASCADE");
  await db().query("INSERT INTO empresas (nit, nombre) VALUES ('890903938', 'EMPRESA UNO'), ('900123456', 'EMPRESA DOS')");
});
afterAll(() => closeDb());

describe("derechos de petición", () => {
  const base = { fecha: null, codigo: "C29", electronico: null, resolucion: null, fechaResolucion: null, coactivo: null, fechaCoactivo: null };
  const hoy = new Date("2026-11-12T12:00:00-05:00");

  it("decide los argumentos por los datos del comparendo", () => {
    expect(argumentosDe({ ...base, fecha: "2026-10-01", electronico: false }, hoy)).toEqual([]);
    // Velocidad por cámara: culpa no probada, notificación, equipo y calibración; estacionar: propietario no infractor.
    expect(argumentosDe({ ...base, fecha: "2026-10-01", electronico: true }, hoy)).toEqual(["culpa", "notificacion", "equipo", "calibracion"]);
    expect(argumentosDe({ ...base, codigo: "C02", fecha: "2026-10-01", electronico: true }, hoy)).toEqual(["propietario", "notificacion", "equipo"]);
    // Seguro y revisión técnico-mecánica: el propietario responde; solo quedan los argumentos de procedimiento.
    expect(argumentosDe({ ...base, codigo: "D02", fecha: "2026-10-01", electronico: true }, hoy)).toEqual(["notificacion", "equipo"]);
    // Antes de la Ley 2161 no existía el deber del propietario.
    expect(argumentosDe({ ...base, codigo: "D02", fecha: "2021-06-01", electronico: true, resolucion: "R1", fechaResolucion: "2021-08-01", coactivo: "M1", fechaCoactivo: "2025-01-10" }, hoy)).toEqual(["prescripcion", "propietario", "notificacion", "equipo"]);
    // Tres años exactos aún no prescriben; al día siguiente sí.
    expect(argumentosDe({ ...base, fecha: "2023-11-12", resolucion: "R1", fechaResolucion: "2024-01-10" }, hoy)).toEqual([]);
    expect(argumentosDe({ ...base, fecha: "2023-11-10", resolucion: "R1", fechaResolucion: "2024-01-10" }, hoy)).toEqual(["prescripcion"]);
    // Un mandamiento dentro de los tres años interrumpe la prescripción; uno posterior no.
    expect(argumentosDe({ ...base, fecha: "2022-01-10", resolucion: "R1", fechaResolucion: "2022-06-01", coactivo: "M1", fechaCoactivo: "2024-06-01" }, hoy)).toEqual([]);
    // Tres años después del mandamiento prescribe el cobro.
    expect(argumentosDe({ ...base, fecha: "2020-01-10", resolucion: "R1", fechaResolucion: "2020-06-01", coactivo: "M1", fechaCoactivo: "2022-06-01" }, hoy)).toEqual(["prescripcion-cobro"]);
    // Hechos anteriores al 14 de julio de 2017: la caducidad era de seis meses.
    expect(argumentosDe({ ...base, fecha: "2017-01-10", resolucion: "R1", fechaResolucion: "2017-09-01", coactivo: "M1", fechaCoactivo: "2025-01-10" }, hoy)).toEqual(["prescripcion", "caducidad"]);
    expect(argumentosDe({ ...base, fecha: "2020-01-10", resolucion: "R1", fechaResolucion: "2020-06-01", coactivo: "M1", fechaCoactivo: "2024-06-01" }, hoy)).toEqual(["prescripcion"]);
    // Más de un año sin resolución, o con resolución tardía: caducidad.
    expect(argumentosDe({ ...base, fecha: "2025-06-01" }, hoy)).toEqual(["caducidad"]);
    expect(argumentosDe({ ...base, fecha: "2025-06-01", resolucion: "R1", fechaResolucion: "2025-09-01" }, hoy)).toEqual([]);
    expect(argumentosDe({ ...base, fecha: "2025-06-01", resolucion: "R1", fechaResolucion: "2026-08-01" }, hoy)).toEqual(["caducidad"]);
  });

  async function cartera() {
    await db().query(
      `INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, valor_pagar, electronico) VALUES
         (1, '11001000000000000001', 'AAA111', 'Bogota D.C.', 'C29', '2026-09-01', 600000, true),
         (1, '11001000000000000002', 'AAA222', 'Bogota D.C.', 'C02', '2019-03-01', 400000, false),
         (1, '11001000000000000003', 'AAA333', 'Bogota D.C.', 'C02', '2026-10-01', 100000, false),
         (1, '05001000000000000004', 'AAA444', 'Medellin', 'C29', '2026-09-15', 600000, true),
         (2, '11001000000000000009', 'ZZZ999', 'Bogota D.C.', 'C29', '2026-09-01', 600000, true)`,
    );
  }

  it("genera un documento por autoridad solo con los comparendos que tienen argumento, sin repetirlos", async () => {
    await cartera();
    const admin = await make("admin@flit.test", "admin");
    const { api } = caller(admin);
    const antes = await api.peticiones.resumen();
    expect(antes.porGenerar).toMatchObject({ comparendos: 3, secretarias: 2, sinArgumento: 1, valor: 1_600_000 });
    await expect(caller(await make("lector@flit.test", "usuario")).api.peticiones.generar({})).rejects.toThrow("no puede generar");
    await db().query("UPDATE peticiones SET created_at = created_at - interval '400 days' WHERE created_at > now() - interval '1 minute'");
    await expect(api.peticiones.generar({})).resolves.toEqual({ documentos: 2, comparendos: 3 });
    await db().query("UPDATE peticiones SET created_at = created_at - interval '400 days' WHERE created_at > now() - interval '1 minute'");
    await expect(api.peticiones.generar({})).rejects.toThrow("No hay comparendos pendientes");
    await db().query("UPDATE peticiones SET created_at = created_at - interval '400 days' WHERE created_at > now() - interval '1 minute'");
    const lista = await api.peticiones.lista({ estado: "generado" });
    expect(lista.filas.map(row => [row.secretaria, row.comparendos, row.causales])).toEqual(expect.arrayContaining([
      ["Bogota D.C.", 2, ["prescripcion", "caducidad", "culpa", "notificacion", "equipo", "calibracion"]],
      ["Medellin", 1, ["culpa", "notificacion", "equipo", "calibracion"]],
    ]));
    expect((await api.peticiones.resumen()).porGenerar.comparendos).toBe(0);
    // La otra empresa no ve estos documentos y conserva su propio pendiente.
    const otra = caller({ ...admin, empresaId: 2 });
    expect((await otra.api.peticiones.lista({ estado: "generado" })).total).toBe(0);
    expect((await otra.api.peticiones.resumen()).porGenerar.comparendos).toBe(1);
    await expect(otra.api.peticiones.detalle({ id: lista.filas[0].id })).rejects.toThrow("no existe");
  });

  it("al registrar el envío pasa los comparendos al seguimiento y ya no deja anular", async () => {
    await cartera();
    const admin = await make("admin@flit.test", "admin");
    const { api } = caller(admin);
    await api.peticiones.generar({ secretaria: "Bogota D.C." });
    await db().query("UPDATE peticiones SET created_at = created_at - interval '400 days' WHERE created_at > now() - interval '1 minute'");
    const [doc] = (await api.peticiones.lista({ estado: "generado" })).filas;
    await expect(api.peticiones.marcarEnviado({ ids: [doc.id], fecha: "2099-01-01", canal: "Correo electrónico" })).rejects.toThrow("no puede ser futura");
    await expect(api.peticiones.marcarEnviado({ ids: [doc.id], fecha: "2026-02-30", canal: "Correo electrónico" })).rejects.toThrow("fecha válida");
    await expect(api.peticiones.marcarEnviado({ ids: [doc.id], fecha: "2020-01-01", canal: "Correo electrónico" })).rejects.toThrow("anterior a la fecha en que se generó");
    await expect(api.peticiones.marcarEnviado({ ids: [doc.id], fecha: "2026-11-10", canal: "Correo electrónico", radicado: "RAD-1" })).resolves.toEqual({ documentos: 1, comparendos: 2 });
    const { rows } = await db().query("SELECT c.numero, c.estado, d.codigo, (SELECT count(*)::int FROM envios e WHERE e.comparendo_id = c.id) AS envios FROM comparendos c JOIN derechos_peticion d ON d.id = c.derecho_id ORDER BY 1");
    expect(rows).toEqual([
      { numero: "11001000000000000001", estado: "vigente", codigo: doc.codigo, envios: 1 },
      { numero: "11001000000000000002", estado: "vigente", codigo: doc.codigo, envios: 1 },
    ]);
    await expect(api.peticiones.anular({ ids: [doc.id] })).rejects.toThrow("ya fue enviado");
    await expect(api.peticiones.marcarEnviado({ ids: [doc.id], fecha: "2026-11-10", canal: "Correo electrónico" })).rejects.toThrow("ya fue enviado");
    expect(await api.peticiones.resumen()).toMatchObject({ enviados: { documentos: 1, comparendos: 2 }, enviadosAntes: 0 });
    // Un envío que la empresa ya había hecho por su cuenta (cargado de su registro de envíos) no es un documento del módulo, pero se informa aparte.
    await db().query("INSERT INTO derechos_peticion (codigo, fecha_envio_inicial) VALUES ('PREVIO-1', '2026-09-01 12:00-05')");
    await db().query("INSERT INTO comparendos (empresa_id, numero, placa, secretaria, codigo_infraccion, descripcion_infraccion, fecha_infraccion, infractor, derecho_id) SELECT 1, '11001000000000000077', 'AAA111', 'BOGOTA', 'C29', 'x', now(), 'X', id FROM derechos_peticion WHERE codigo = 'PREVIO-1'");
    expect(await api.peticiones.resumen()).toMatchObject({ enviados: { documentos: 1, comparendos: 2 }, enviadosAntes: 1 });
    // Un documento sin enviar sí se anula y sus comparendos vuelven a quedar por generar.
    await api.peticiones.generar({ secretaria: "Medellin" });
    await db().query("UPDATE peticiones SET created_at = created_at - interval '400 days' WHERE created_at > now() - interval '1 minute'");
    const [otro] = (await api.peticiones.lista({ estado: "generado" })).filas;
    await api.peticiones.anular({ ids: [otro.id] });
    expect((await api.peticiones.resumen()).porGenerar.comparendos).toBe(1);
  });

  it("sigue por NIT los comparendos enviados desde la plataforma y avisa cuáles ya no aparecen", async () => {
    await cartera();
    await db().query("UPDATE cartera SET origen = 'nit'");
    const { api } = caller(await make("admin@flit.test", "admin"));
    await api.peticiones.generar({ secretaria: "Bogota D.C." });
    await db().query("UPDATE peticiones SET created_at = created_at - interval '400 days' WHERE created_at > now() - interval '1 minute'");
    const [doc] = (await api.peticiones.lista({ estado: "generado" })).filas;
    await api.peticiones.marcarEnviado({ ids: [doc.id], fecha: "2026-11-10", canal: "Correo electrónico" });
    // La pasada por placa ya no los recorre.
    expect((await db().query(`SELECT c.numero FROM comparendos c WHERE ${SIN_SEGUIMIENTO_POR_NIT}`)).rows).toEqual([]);
    const client = await db().connect();
    try {
      const cuenta = { huella: "h", multas: [{ numeroComparendo: "11001000000000000001", placa: "AAA111", valorPagar: 650000, nroCoactivo: "M-9" }] };
      await expect(seguirPorNit(client, 1, cuenta)).resolves.toEqual({ actualizados: 1, ausentes: ["AAA222"] });
      // Sin cambio de estado no se repite la evidencia.
      await expect(seguirPorNit(client, 1, cuenta)).resolves.toEqual({ actualizados: 1, ausentes: ["AAA222"] });
    } finally { client.release(); }
    const { rows } = await db().query("SELECT c.numero, c.estado, c.valor::int AS valor, (SELECT count(*)::int FROM consultas q WHERE q.comparendo_id = c.id) AS consultas FROM comparendos c ORDER BY 1");
    expect(rows).toEqual([
      { numero: "11001000000000000001", estado: "en_cobro", valor: 650000, consultas: 1 },
      { numero: "11001000000000000002", estado: "vigente", valor: 400000, consultas: 0 },
    ]);
  });

  it("el directorio de autoridades une las formas de escribir el nombre y alimenta el documento", async () => {
    await cartera();
    await db().query("INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, valor_pagar, electronico) VALUES (1, '11001000000000000007', 'AAA777', 'BOGOTÁ  D.C.', 'C29', '2026-09-01', 50000, true)");
    const admin = await make("admin@flit.test", "admin");
    const { api } = caller(admin);
    const lista = await api.autoridades.lista({});
    expect(lista.directorio).toMatchObject({ total: 2, conContacto: 0, verificadas: 0 });
    const bogota = lista.filas[0];
    expect(bogota).toMatchObject({ clave: "BOGOTA D.C.", pendientes: 4, valor: 1_150_000, porEnviar: 0 });
    // Solo la plataforma edita el directorio: es común a todas las empresas.
    const datos = { id: bogota.id, nombreOficial: "Secretaría Distrital de Movilidad", correoPeticiones: "Radicacion@Ejemplo.gov.co", ciudad: "Bogotá D.C.", verificada: true };
    await expect(caller({ ...admin, empresaId: 1 }).api.autoridades.guardar(datos)).rejects.toThrow("Solo la plataforma edita el directorio de secretarías.");
    await expect(api.autoridades.guardar({ ...datos, correoPeticiones: "no-es-correo" })).rejects.toThrow("correo válido");
    await api.autoridades.guardar(datos);
    expect((await api.autoridades.lista({ ver: "con_contacto", q: "bogotá" })).filas.map(row => row.correoPeticiones)).toEqual(["radicacion@ejemplo.gov.co"]);
    await api.peticiones.generar({ secretaria: "Bogota D.C." });
    await db().query("UPDATE peticiones SET created_at = created_at - interval '400 days' WHERE created_at > now() - interval '1 minute'");
    const [doc] = (await api.peticiones.lista({ estado: "generado" })).filas;
    expect(doc).toMatchObject({ correo: "radicacion@ejemplo.gov.co", oficial: "Secretaría Distrital de Movilidad" });
    expect((await api.peticiones.detalle({ id: doc.id })).autoridad).toMatchObject({ nombreOficial: "Secretaría Distrital de Movilidad", ciudad: "Bogotá D.C." });
  });

  it("las estadísticas resumen la cartera, su concentración, lo que vence y el resultado de la gestión", async () => {
    await cartera();
    await db().query("INSERT INTO vehiculos (empresa_id, placa) VALUES (1, 'AAA111'), (1, 'AAA222'), (1, 'AAA333'), (1, 'AAA444')");
    const { api } = caller(await make("admin@flit.test", "admin"));
    const data = await api.estadisticas.resumen();
    expect(data.totales).toMatchObject({ pendientes: 4, valor: 1_700_000, placas: 4, vehiculos: 4, camara: 2, conTipo: 4, cobro: 0 });
    expect(data.antiguedad.map(item => [item.clave, item.total])).toEqual(expect.arrayContaining([["mas", 1]]));
    expect(data.placas[0]).toMatchObject({ total: 1, valor: 600_000 });
    expect(data.autoridades[0]).toEqual({ clave: "Bogota D.C.", total: 3, valor: 1_100_000 });
    expect(data.gestion).toMatchObject({ seguimiento: 0, sinGestion: 4, generados: 0 });
    // La ficha de una placa y el comparativo entre empresas.
    await expect(api.estadisticas.placa({ placa: "aaa111" })).resolves.toMatchObject({ placa: "AAA111", enFlota: true, pendientes: 1, valor: 600_000 });
    await expect(caller({ ...(await make("otro@flit.test", "admin")), empresaId: 1 }).api.estadisticas.empresas()).rejects.toThrow("Solo la plataforma");
    expect((await api.estadisticas.empresas()).map(row => [row.nombre, row.pendientes])).toEqual([["EMPRESA UNO", 4], ["EMPRESA DOS", 1]]);
  });

  it("controla el término de respuesta de lo enviado y registra lo que contestó la autoridad", async () => {
    await cartera();
    const { api } = caller(await make("admin@flit.test", "admin"));
    await api.peticiones.generar({});
    await db().query("UPDATE peticiones SET created_at = created_at - interval '400 days' WHERE created_at > now() - interval '1 minute'");
    const [viejo, nuevo] = (await api.peticiones.lista({ estado: "generado" })).filas;
    const retroceder = (habiles: number) => { let d = new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date()); for (let n = 0; n < habiles;) { d = new Date(Date.parse(`${d}T00:00:00Z`) - 86_400_000).toISOString().slice(0, 10); if (esHabil(d)) n += 1; } return d; };
    const dia = (atras: number) => new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date(Date.now() - atras * 86_400_000));
    await api.peticiones.marcarEnviado({ ids: [viejo.id], fecha: dia(60), canal: "Correo electrónico" });
    await api.peticiones.marcarEnviado({ ids: [nuevo.id], fecha: dia(1), canal: "Correo electrónico" });
    const lista = await api.peticiones.lista({ estado: "enviado" });
    expect(lista.plazos).toEqual({ vencidas: 1, enTermino: 1, porVencer: 0, respondidas: 0 });
    // Enviado hace 15 días hábiles menos uno: su término acaba en los próximos tres días hábiles, y la tarea lleva a esa misma lista.
    await db().query("UPDATE peticiones SET enviado_at = $2::date + time '12:00' WHERE id = $1", [nuevo.id, retroceder(13)]);
    expect((await api.peticiones.lista({ estado: "enviado" })).plazos.porVencer).toBe(1);
    expect((await api.peticiones.lista({ estado: "enviado", plazo: "por_vencer" })).filas.map(row => row.id)).toEqual([nuevo.id]);
    const tarea = (await tareasDe(1, true)).find(item => item.clave === "porVencer");
    expect(tarea).toMatchObject({ cifra: 1, href: "/peticiones?ver=enviado&plazo=por_vencer" });
    await db().query("UPDATE peticiones SET enviado_at = $2::date + time '12:00' WHERE id = $1", [nuevo.id, dia(1)]);
    const vencida = (await api.peticiones.lista({ estado: "enviado", plazo: "vencidas" })).filas;
    expect(vencida.map(row => row.id)).toEqual([viejo.id]);
    expect(vencida[0].habiles).toBeLessThan(0);
    expect((await api.peticiones.lista({ estado: "enviado", plazo: "en_termino" })).filas[0].habiles).toBeGreaterThan(0);
    // La respuesta no puede ser anterior al envío ni quedar sin sentido.
    await expect(api.peticiones.registrarRespuesta({ id: viejo.id, fecha: dia(90), sentido: "favorable" })).rejects.toThrow("anterior al envío");
    await expect(api.peticiones.registrarRespuesta({ id: viejo.id, fecha: dia(5) })).rejects.toThrow("Elige el sentido");
    await api.peticiones.registrarRespuesta({ id: viejo.id, fecha: dia(5), sentido: "desfavorable", nota: "Niega la prescripción" });
    const despues = await api.peticiones.lista({ estado: "enviado", plazo: "respondidas" });
    expect(despues.plazos).toEqual({ vencidas: 0, enTermino: 1, porVencer: 0, respondidas: 1 });
    expect(despues.filas[0]).toMatchObject({ id: viejo.id, sentido: "desfavorable", aTiempo: false, habiles: null, nota: "Niega la prescripción" });
    // Insistencia: solo sobre lo enviado y sin respuesta; deja un envío más en cada comparendo.
    await expect(api.insistencias.registrar({ id: viejo.id, fecha: dia(2), canal: "Correo electrónico" })).rejects.toThrow("sin respuesta");
    // Sin fecha se borra la respuesta.
    await api.peticiones.registrarRespuesta({ id: viejo.id, fecha: "" });
    expect((await api.peticiones.lista({ estado: "enviado" })).plazos.vencidas).toBe(1);
    await expect(api.insistencias.registrar({ id: viejo.id, fecha: dia(90), canal: "Correo electrónico" })).rejects.toThrow("posterior al envío");
    const hecha = await api.insistencias.registrar({ id: viejo.id, fecha: dia(2), canal: "Correo electrónico" });
    expect(hecha.comparendos).toBeGreaterThan(0);
    // La insistencia abre un término nuevo: deja de estar vencida y vuelve a contar como en término (igual que en «Para hoy»).
    const conInsistencia = await api.peticiones.lista({ estado: "enviado", plazo: "en_termino" });
    expect(conInsistencia.plazos.vencidas).toBe(0);
    expect(conInsistencia.filas.find(item => item.id === viejo.id)).toMatchObject({ id: viejo.id, insistencia: dia(2), insistencias: 1 });
    expect((await db().query("SELECT count(*)::int AS n FROM envios e JOIN comparendos c ON c.id = e.comparendo_id JOIN derechos_peticion d ON d.id = c.derecho_id WHERE d.peticion_id = $1", [viejo.id])).rows[0].n).toBe(hecha.comparendos * 2);
  });

  it("un pago registrado por la empresa o un curso aplicado hacen que el comparendo cuente como pagado y no como exitoso", async () => {
    expect(leerPagos("11001000000000000001 15/10/2026 $450.000\n'11001000000000000002;2026-10-20\nsin numero\n11001000000000000001 01/01/2999")).toEqual([
      { numero: "11001000000000000001", fecha: null, valor: null },
      { numero: "11001000000000000002", fecha: "2026-10-20", valor: null },
    ]);
    await cartera();
    const { api } = caller(await make("admin@flit.test", "admin"));
    await api.peticiones.generar({ secretaria: "Bogota D.C." });
    await db().query("UPDATE peticiones SET created_at = created_at - interval '400 days' WHERE created_at > now() - interval '1 minute'");
    const [doc] = (await api.peticiones.lista({ estado: "generado" })).filas;
    await api.peticiones.marcarEnviado({ ids: [doc.id], fecha: "2026-11-10", canal: "Correo electrónico" });
    // Los dos dejan de estar pendientes: uno lo pagó la empresa, el otro tiene curso aplicado.
    await db().query("UPDATE comparendos SET estado = 'retirado'");
    await db().query("UPDATE cartera SET figura = false WHERE numero IN ('11001000000000000001', '11001000000000000002', '11001000000000000003')");
    await db().query("INSERT INTO cursos (empresa_id, numero, curso, fecha, estado) VALUES (1, '11001000000000000002', 'C-1', '2026-10-01', 'Aplicado'), (1, '11001000000000000003', 'C-2', '2026-10-01', 'No aplicado')");
    await expect(caller(await make("lector@flit.test", "usuario")).api.pagos.registrar({ texto: "11001000000000000001" })).rejects.toThrow("no puede registrar pagos");
    await expect(api.pagos.registrar({ texto: "nada" })).rejects.toThrow("ningún número");
    await expect(api.pagos.registrar({ texto: "11001000000000000001 12/11/2026 450000\n99999000000000000000" })).resolves.toEqual({
      recibidos: 2, registrados: 1, desconocidos: 1, pasanAPagado: 4, pagados: 1, enEspera: 0, fechasDescartadas: 0, valoresDescartados: 0, repetidos: 0,
      lineas: [{ numero: "11001000000000000001", resultado: "pagado" }, { numero: "99999000000000000000", resultado: "desconocido" }],
    });
    expect((await db().query("SELECT numero, estado FROM comparendos ORDER BY 1")).rows).toEqual([
      { numero: "11001000000000000001", estado: "pagado" },
      { numero: "11001000000000000002", estado: "pagado" },
    ]);
    expect((await db().query("SELECT numero, pago_abierto FROM cartera WHERE NOT figura ORDER BY 1")).rows).toEqual([
      { numero: "11001000000000000001", pago_abierto: "SI" },
      { numero: "11001000000000000002", pago_abierto: "SI" },
      { numero: "11001000000000000003", pago_abierto: null },
    ]);
    await expect(api.pagos.historial()).resolves.toMatchObject({ cursos: 1, registrados: 1, resueltos: 3, resueltosPagados: 2, porAnio: [{ anio: "2026", total: 1 }] });
    // La pestaña «Pagados» de Pagos cuenta también lo que la empresa registró (antes solo miraba la fuente de pagos).
    const grupos = (await api.seguimiento.pagos()).grupos;
    expect(grupos.filter(g => g.pago === "SI").reduce((n, g) => n + g.total, 0)).toBeGreaterThanOrEqual(1);
    expect((await api.seguimiento.lista({ pago: "SI" })).filas.map(f => f.numero)).toContain("11001000000000000001");
    // Lo que parece fecha o valor y no sirve se avisa, y un pago puesto por error se quita.
    const descartes = { fechas: 0, valores: 0 };
    expect(leerPagos("11001000000000000009 31/02/2026 -5\n11001000000000000008 01/01/2030 1\n11001000000000000007 12/11/2026 468,500", descartes)).toEqual([
      { numero: "11001000000000000009", fecha: null, valor: null },
      { numero: "11001000000000000008", fecha: null, valor: null },
      { numero: "11001000000000000007", fecha: "2026-11-12", valor: 468_500 },
    ]);
    expect(descartes).toEqual({ fechas: 2, valores: 2 });
    await expect(api.pagos.registrados()).resolves.toMatchObject({ total: 1, filas: [{ numero: "11001000000000000001", fecha: "2026-11-12", valor: 450_000 }] });
    await expect(caller(await make("lector2@flit.test", "usuario")).api.pagos.quitar({ numero: "11001000000000000001" })).rejects.toThrow("no puede quitar pagos");
    await expect(api.pagos.quitar({ numero: "11001000000000000001" })).resolves.toEqual({ numero: "11001000000000000001", vuelvenAExitoso: 2 });
    await expect(api.pagos.quitar({ numero: "11001000000000000001" })).rejects.toThrow("ya no está registrado");
    expect((await db().query("SELECT numero, estado FROM comparendos ORDER BY 1")).rows).toEqual([
      { numero: "11001000000000000001", estado: "retirado" },
      { numero: "11001000000000000002", estado: "pagado" },
    ]);
    // Se vuelve a registrar para que lo que sigue tenga los mismos datos.
    await api.pagos.registrar({ texto: "11001000000000000001 12/11/2026 450000" });
    // Pago parcial: sigue pendiente solo por el curso y se cobra menos que la sanción.
    await db().query(`INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, estado_comparendo, valor, valor_pagar, valor_infraccion) VALUES
      (1, '08001000000000000021', 'BBB111', 'Atlantico', 'C29', '2023-05-01', 'Pendiente Curso', 625000, 625000, 1000000),
      (1, '08001000000000000022', 'BBB222', 'Atlantico', 'C29', '2023-05-01', 'Pendiente Curso', 1000000, 1000000, 1000000),
      (1, '08001000000000000023', 'BBB333', 'Atlantico', 'H03', '2023-05-01', 'Pendiente Curso', 0, 0, 0)`);
    await expect(api.pagos.historial()).resolves.toMatchObject({ parciales: 1, abonado: 375_000, saldo: 625_000 });
    // La bandeja de tareas refleja lo que hay por hacer.
    const tareas = await api.tareas.lista();
    expect(tareas.find(item => item.clave === "parciales")).toMatchObject({ cifra: 1, valor: 375_000, href: "/flota?ver=pago_parcial" });
    expect(tareas.map(item => item.clave)).toEqual(expect.arrayContaining(["porGenerar"]));
    expect(tareas.find(item => item.clave === "vencidas")).toBeUndefined();
    // El resumen por correo dice lo mismo que la bandeja, sin fondos de color y con enlaces a la plataforma.
    const correo = resumen({ id: 1, nombre: "EMPRESA <UNO>" }, tareas);
    expect(correo.subject).toContain("EMPRESA <UNO>:");
    expect(correo.html).toContain("EMPRESA &lt;UNO&gt;");
    expect(correo.html).toContain("https://comparendos.kyverum.com/flota?ver=pago_parcial");
    expect(correo.html).not.toMatch(/background:(?!#ffffff)/);
    expect(correo.text).toContain("comparendo con pago parcial ya registrado");
    // Solo quien administra cambia quién lo recibe, y solo dentro de su alcance.
    const propio = await make("gerente@flit.test", "admin");
    await expect(caller({ ...propio, empresaId: 2 }).api.alertas.cambiar({ id: propio.id, recibe: true })).rejects.toThrow("no existe");
    // Un administrador no cambia el resumen de otro administrador (lo dice Usuarios); el suyo, sí.
    await expect(api.alertas.cambiar({ id: propio.id, recibe: true })).rejects.toThrow("Solo un superusuario");
    expect((await api.alertas.estado()).cuentas.find(item => item.id === propio.id)).toMatchObject({ alertas: false, editable: false });
    await caller(propio).api.alertas.cambiar({ id: propio.id, recibe: true });
    expect((await api.alertas.estado()).cuentas.find(item => item.id === propio.id)).toMatchObject({ alertas: true });
    await expect(api.alertas.probar()).rejects.toThrow("no está disponible en este momento");
    const parciales = await api.flota.cartera({ ver: "pago_parcial" });
    expect(parciales.filas.map(row => [row.numero, row.abonado])).toEqual([["08001000000000000021", 375_000]]);
    await expect(api.flota.detalle({ numero: "08001000000000000021" })).resolves.toMatchObject({ abonado: 375_000, pagar: 625_000 });
    // Al salir, la última foto dice por qué pudo haber sido: pago en línea, liquidación generada o saldo de un pago parcial.
    await db().query(`UPDATE cartera SET senales = '{"referenciaPago":"R-1"}' WHERE numero = '08001000000000000022'`);
    await db().query(`UPDATE cartera SET senales = '{"impreso":true}' WHERE numero = '08001000000000000023'`);
    await db().query(`UPDATE cartera SET figura = false, dejo_de_figurar_at = now(), salida = ${MOTIVO_DE_SALIDA} WHERE numero LIKE '0800100000000000002_'`);
    expect((await db().query("SELECT numero, salida FROM cartera WHERE numero LIKE '0800100000000000002_' ORDER BY 1")).rows).toEqual([
      { numero: "08001000000000000021", salida: "probable_saldo" },
      { numero: "08001000000000000022", salida: "pago_en_linea" },
      { numero: "08001000000000000023", salida: "probable_volante" },
    ]);
    const client = await db().connect();
    try { await aplicarPagos(client, 1); } finally { client.release(); }
    // Solo el pago en línea visto cuenta como pagado; los «probable» no.
    expect((await db().query("SELECT numero, pago_abierto FROM cartera WHERE numero LIKE '0800100000000000002_' ORDER BY 1")).rows.map(row => row.pago_abierto)).toEqual([null, "SI", null]);
    expect(senales({ estadoPago: " En proceso ", impreso: true, poseeCurso: "S" })).toEqual({ estadoPago: "En proceso", impreso: true, poseeCurso: true });
    expect(senales({ estadoPago: null, impreso: false, poseeCurso: "N" })).toEqual({});
    // El pago de un comparendo que sigue pendiente queda registrado a la espera de la fuente, y su ficha lo muestra.
    await expect(api.pagos.registrar({ texto: "05001000000000000004 01/11/2026\n05001000000000000004 02/11/2026 600000" })).resolves.toMatchObject({
      registrados: 1, pagados: 0, enEspera: 1, repetidos: 1, lineas: [{ numero: "05001000000000000004", resultado: "en_espera" }],
    });
    await expect(api.flota.detalle({ numero: "05001000000000000004" })).resolves.toMatchObject({ figura: true, pagoRegistrado: { fecha: "2026-11-02", valor: 600_000 }, recomendacion: { titulo: "Esperar que se confirme el pago" } });
  });

  it("un documento enviado conserva la papelería de ese momento, como su firmante", async () => {
    await cartera();
    const admin = await make("admin@flit.test", "admin");
    const { api } = caller(admin);
    await db().query("INSERT INTO empresa_papeleria (empresa_id, pie) VALUES (1, 'Pie de antes')");
    await api.peticiones.generar({ secretaria: "Bogota D.C." });
    await db().query("UPDATE peticiones SET created_at = created_at - interval '400 days' WHERE created_at > now() - interval '1 minute'");
    const [doc] = (await api.peticiones.lista({ estado: "generado" })).filas;
    await api.peticiones.marcarEnviado({ ids: [doc.id], fecha: "2026-11-10", canal: "Correo electrónico" });
    await db().query("UPDATE empresa_papeleria SET pie = 'Pie de hoy' WHERE empresa_id = 1");
    const detalle = await api.peticiones.detalle({ id: doc.id });
    expect(detalle.papeleriaId).not.toBeNull();
    expect((await papeleriaDelDocumento(1, detalle.papeleriaId)).pie).toBe("Pie de antes");
    // Un documento aún no enviado toma la papelería vigente.
    expect((await papeleriaDelDocumento(1, null)).pie).toBe("Pie de hoy");
  });
});

describe("correcciones del recorrido de QA del 18/11/2026", () => {
  it("insistir corresponde solo cuando venció el término y, si ya se insistió, también el nuevo término", () => {
    expect(correspondeInsistir("2026-10-01", null, "2026-10-10")).toBe(false);
    expect(correspondeInsistir("2026-10-01", null, "2026-11-18")).toBe(true);
    expect(correspondeInsistir("2026-10-01", "2026-11-10", "2026-11-18")).toBe(false);
    expect(correspondeInsistir("2026-09-01", "2026-10-01", "2026-11-18")).toBe(true);
  });

  it("lee «cancelado» como pagado y «no pagado» o «por cancelar» como deuda", () => {
    const filas = impuestosDeTabla([["Placa", "Vigencia", "Valor", "Estado"], ["AAA111", "2026", "500000", "Cancelado"], ["AAA111", "2025", "500000", "No pagado"], ["AAA111", "2024", "500000", "Por cancelar"], ["AAA111", "2023", "0", "Pagado"]]).filas;
    expect(filas.map(f => [f.vigencia, f.estado])).toEqual([[2026, "al_dia"], [2025, "en_mora"], [2024, "en_mora"], [2023, "al_dia"]]);
  });
});
