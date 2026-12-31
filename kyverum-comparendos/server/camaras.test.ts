import { afterAll, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import fs from "node:fs";
import { ubicacionesDe, veredicto, vigenteEn, type Ubicacion } from "@shared/autorizacion";
import { deFuente } from "@shared/autorizacionFuente";
import { argumentosDe } from "@shared/argumentos";
import { hashPassword } from "./auth/passwords";
import { guardarRegistro, olvidarRegistro } from "./camaras";
import { closeDb, db, insertUser, type User } from "./db";
import { actualizarArgumentos } from "./peticiones";
import { appRouter } from "./routers";
import type { Context } from "./trpc";

process.env.DATABASE_URL = process.env.TEST_DATABASE_URL ?? "postgres:///comparendos_test";
process.env.SESSION_SECRET = "x".repeat(48);

function caller(user: User) {
  const ctx: Context = { req: { ip: "10.0.0.1", socket: {} as never, headers: {} }, res: { cookie: vi.fn() as never, clearCookie: vi.fn() as never }, user, empresaId: user.empresaId ?? 1 };
  return appRouter.createCaller(ctx);
}
const make = async (email: string, role: User["role"]) => insertUser({ email, name: `Persona ${email.split("@")[0]}`, role, passwordHash: await hashPassword("Clave-inicial-2026"), mustChangePassword: false, createdBy: null });

const u = (id: number, extra: Partial<Ubicacion>): Ubicacion => ({
  id, solicitud: `SOL${id}`, codigoUnico: `CU${id}`, departamento: "ANTIOQUIA", municipio: "MEDELLIN", jurisdiccion: "Municipal", solicitante: "SECRETARIA DE MOVILIDAD DE MEDELLIN", direccion: `Calle ${id}`, codigo: null,
  tecnologia: "Radar", estadoOperacion: "Operando", infracciones: [], aprobada: "2020-01-10", inicio: "2020-03-01", vence: "2025-01-09", prorroga: null, ...extra,
});
const REGISTRO: Ubicacion[] = [
  u(1, {}),
  u(2, { aprobada: "2025-03-19", inicio: null, vence: "2030-03-18", infracciones: ["C29", "D02"], estadoOperacion: "Autorizada instalar" }),
  u(3, { departamento: "Bogota D.C", municipio: "Bogota D.C", jurisdiccion: "Distrital", solicitante: "SECRETARIA DISTRITAL DE MOVILIDAD", vence: "2030-01-01", infracciones: ["C14"] }),
  u(4, { departamento: "SUCRE", municipio: "SAMPUES", jurisdiccion: "Departamental", solicitante: "SECRETARIA DE TRÁNSITO Y TRANSPORTE DE SUCRE", vence: "2030-01-01" }),
  u(5, { departamento: "SUCRE", municipio: "COROZAL", jurisdiccion: "Nacional", solicitante: "INSTITUTO MUNICIPAL DE TRANSPORTES Y TRANSITO DE COROZAL", vence: "2030-01-01" }),
  u(6, { departamento: "VALLE DEL CAUCA", municipio: "GUADALAJARA DE BUGA", vence: "2022-01-01", prorroga: "2023-06-30" }),
  u(7, { departamento: "ANTIOQUIA", municipio: "CALDAS", vence: "2030-01-01" }),
];

beforeAll(async () => {
  await db().query("DROP VIEW IF EXISTS comparendos_valor");
  await db().query("DROP FUNCTION IF EXISTS clave_autoridad(text) CASCADE");
  await db().query("DROP FUNCTION IF EXISTS pago_conocido(integer, text) CASCADE");
  await db().query("DROP TABLE IF EXISTS pesv_config, pesv_pasos, pesv_metas, pesv_actividades, pesv_mediciones, pesv_hallazgos, siniestros, mantenimientos, lecturas_odometro, papeleria_versiones, sede_credenciales, traslado_conductores, traslado_preparados, traslado_cartas, impuestos, asignaciones, conductores, enlaces_locatario, sesiones_cerradas, traslados, empresa_papeleria, contratos, recobros, camaras_autorizadas, camaras_cargas, api_claves, avisos, solicitudes_pago, resumenes_enviados, peticion_insistencias, cursos, pagos_registrados CASCADE");
  await db().query("DROP TABLE IF EXISTS autoridades, peticion_items, peticiones, cartera, vehiculos, consultas, corridas, envios, comparendos, derechos_peticion, importaciones, audit_log, users, empresas CASCADE");
  for (const file of fs.readdirSync("migrations").sort()) await db().query(fs.readFileSync(`migrations/${file}`, "utf8"));
});
beforeEach(async () => {
  olvidarRegistro();
  await db().query("TRUNCATE impuestos, asignaciones, conductores, enlaces_locatario, traslados, empresa_papeleria, contratos, recobros, camaras_autorizadas, camaras_cargas, api_claves, avisos, solicitudes_pago, resumenes_enviados, cursos, pagos_registrados, autoridades, peticion_items, peticiones, cartera, vehiculos, consultas, envios, comparendos, derechos_peticion, importaciones, audit_log, users, empresas RESTART IDENTITY CASCADE");
  await db().query("INSERT INTO empresas (nit, nombre) VALUES ('890903938', 'EMPRESA UNO')");
});
afterAll(async () => { olvidarRegistro(); await closeDb(); });

describe("registro de ubicaciones autorizadas", () => {
  it("lee el archivo público: fechas, infracciones y valores vacíos", () => {
    const { corte, ubicaciones } = deFuente({ timestamp: 1794470432.45, results: [{ codigo_solicitud: "SOL1", jurisdiccion: "Municipal", fecha_aprobacion: "10/12/2018", tercero_solicitante: "X", departamento: "ANTIOQUIA", municipio: "MEDELLIN", ubicaciones: [
      { id: 241, codigo_unico: "CU9", direccion: " Avenida 80 ", tipo_tecnologia: "Radar", estado_operacion: "Vencida", lista_infracciones: ["c29"], ops_fecha_inicio_operacion: null, ops_fecha_vencimiento: "21/11/2024", fecha_finalizacion_prorroga: "None", codigo: "None" },
      { sin: "id" },
    ] }] });
    expect(corte?.toISOString().slice(0, 10)).toBe("2026-11-12");
    expect(ubicaciones).toEqual([expect.objectContaining({ id: 241, direccion: "Avenida 80", infracciones: ["C29"], aprobada: "2018-12-10", inicio: null, vence: "2024-11-21", prorroga: null, codigo: null })]);
    expect(() => deFuente({} as never)).toThrow("forma esperada");
  });

  it("reconoce a la autoridad por su nombre, sin dar por ausente a una que sí está", () => {
    const de = (nombre: string) => ubicacionesDe(nombre, REGISTRO).map(item => item.id);
    expect(de("Medellin")).toEqual([1, 2]);
    expect(de("Bogota D.C.")).toEqual([3]);
    expect(de("Buga")).toEqual([6]);
    expect(de("Caldas (Ant)")).toEqual([7]);
    // Una autoridad departamental responde por las ubicaciones a nombre del departamento y por las de su municipio.
    expect(de("Sampues - Dptal Sucre")).toEqual([4]);
    expect(de("Sucre")).toEqual([4]);
    expect(de("Corozal")).toEqual([5]);
    expect(de("Obando")).toEqual([]);
    expect(de("")).toEqual([]);
  });

  it("decide por autoridad, fecha e infracción", () => {
    const v = (autoridad: string, fecha: string, codigo = "C29", electronico: boolean | null = true) => veredicto({ autoridad, fecha, codigo, electronico }, REGISTRO)?.estado ?? null;
    expect(vigenteEn(REGISTRO[5], "2023-06-30")).toBe(true);
    expect(vigenteEn(REGISTRO[5], "2023-07-01")).toBe(false);
    expect(v("Medellin", "2021-05-01")).toBe("con_ubicaciones");
    expect(v("Medellin", "2025-02-01")).toBe("fuera_de_vigencia");
    expect(v("Medellin", "2025-06-01", "C14")).toBe("infraccion_no_autorizada");
    expect(v("Medellin", "2025-06-01", "C29")).toBe("con_ubicaciones");
    expect(v("Obando", "2026-06-01")).toBe("sin_registro");
    // Antes de que existiera el registro no se afirma nada; tampoco de lo impuesto en vía ni sin registro cargado.
    expect(v("Obando", "2018-01-01")).toBe("anterior_al_registro");
    expect(v("Obando", "2026-06-01", "C29", false)).toBeNull();
    expect(v("Obando", "2026-06-01", "C29", null)).toBeNull();
    expect(veredicto({ autoridad: "Obando", fecha: "2026-06-01", codigo: "C29", electronico: true }, [])).toBeNull();
    const base = { fecha: "2026-06-01", codigo: "C29", electronico: true, resolucion: null, fechaResolucion: null, coactivo: null, fechaCoactivo: null };
    expect(argumentosDe({ ...base, autorizacion: "sin_registro" }, new Date("2026-11-12T12:00:00-05:00"))).toEqual(expect.arrayContaining(["sin-autorizacion", "competencia"]));
    // Si la autoridad sí tiene ubicaciones pero ninguna vigente, no se le pide acreditar competencia.
    expect(argumentosDe({ ...base, autorizacion: "fuera_de_vigencia" }, new Date("2026-11-12T12:00:00-05:00"))).not.toContain("competencia");
    expect(argumentosDe(base, new Date("2026-11-12T12:00:00-05:00"))).not.toContain("sin-autorizacion");
  });

  it("al cargarse, el argumento entra a los documentos nuevos y a los generados sin enviar, que pierden su aprobación", async () => {
    await db().query(
      `INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, valor_pagar, electronico) VALUES
         (1, '76497000000000000001', 'AAA111', 'Obando', 'C29', '2026-09-01', 600000, true),
         (1, '05001000000000000002', 'AAA222', 'Medellin', 'C29', '2026-09-01', 600000, true)`,
    );
    const api = caller(await make("jefe@flit.test", "superadmin"));
    // Sin registro cargado nada cambia.
    await api.peticiones.generar({});
    const antes = (await api.peticiones.lista({ estado: "generado" })).filas;
    expect(antes.every(row => !row.causales.includes("sin-autorizacion"))).toBe(true);
    expect((await api.flota.detalle({ numero: "76497000000000000001" })).autorizacion).toBeNull();
    await db().query("UPDATE peticiones SET aprobado_at = now(), aprobado_por = 1");

    const client = await db().connect();
    try {
      await expect(guardarRegistro(client, [], null)).rejects.toThrow("carga rechazada");
      expect(await guardarRegistro(client, REGISTRO, new Date("2026-11-12T10:00:00Z"))).toEqual({ antes: 0, ahora: 7 });
      await expect(guardarRegistro(client, REGISTRO.slice(0, 2), null)).rejects.toThrow("carga rechazada");
    } finally { client.release(); }
    expect((await db().query("SELECT count(*)::int AS n FROM camaras_autorizadas")).rows[0].n).toBe(7);

    expect(await actualizarArgumentos()).toEqual({ documentos: 1, comparendos: 1, retirados: 0, anulados: 0 });
    const despues = (await api.peticiones.lista({ estado: "generado" })).filas;
    expect(despues.find(row => row.secretaria === "Obando")).toMatchObject({ causales: expect.arrayContaining(["sin-autorizacion"]), aprobado: null });
    expect(despues.find(row => row.secretaria === "Medellin")).toMatchObject({ aprobado: expect.any(String) });
    expect(despues.find(row => row.secretaria === "Medellin")!.causales).not.toContain("sin-autorizacion");
    expect(await actualizarArgumentos()).toEqual({ documentos: 0, comparendos: 0, retirados: 0, anulados: 0 });

    const ficha = await api.flota.detalle({ numero: "76497000000000000001" });
    expect(ficha.autorizacion).toMatchObject({ estado: "sin_registro", total: 0, ubicaciones: [] });
    expect(ficha.recomendacion).toMatchObject({ fuerza: "alta" });
    const otra = await api.flota.detalle({ numero: "05001000000000000002" });
    expect(otra.autorizacion).toMatchObject({ estado: "con_ubicaciones", aplicables: 1, sinOperacion: true });
    expect(otra.autorizacion!.ubicaciones[0]).toMatchObject({ direccion: "Calle 2", vence: "2030-03-18", inicio: null });
  });
});
