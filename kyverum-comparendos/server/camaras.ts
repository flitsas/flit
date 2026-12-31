/**
 * Registro de ubicaciones autorizadas: se guarda completo en la base, se actualiza con cada carga y se lee en
 * memoria para verificar muchos comparendos de una vez.
 */
import type pg from "pg";
import { SIN_AUTORIZACION, veredicto, type Ubicacion, type Veredicto } from "@shared/autorizacion";
import { db } from "./db";

export type Registro = { todas: Ubicacion[]; corte: string | null };
let cache: { at: number; registro: Registro } | null = null;
export const olvidarRegistro = () => { cache = null; };

/** El registro vigente. Se relee cada cinco minutos. */
export async function registro(on: Pick<pg.Pool, "query"> = db()): Promise<Registro> {
  if (cache && Date.now() - cache.at < 300_000 && on === db()) return cache.registro;
  const [filas, carga] = await Promise.all([
    on.query<Ubicacion>(
      `SELECT id, solicitud, codigo_unico AS "codigoUnico", departamento, municipio, jurisdiccion, solicitante, direccion, codigo, tecnologia, estado_operacion AS "estadoOperacion", infracciones,
              to_char(aprobada, 'YYYY-MM-DD') AS aprobada, to_char(inicio, 'YYYY-MM-DD') AS inicio, to_char(vence, 'YYYY-MM-DD') AS vence, to_char(prorroga, 'YYYY-MM-DD') AS prorroga,
              latitud, longitud, velocidad
       FROM camaras_autorizadas`,
    ),
    on.query<{ corte: Date | null }>("SELECT coalesce(corte, created_at) AS corte FROM camaras_cargas ORDER BY id DESC LIMIT 1"),
  ]);
  const result = { todas: filas.rows, corte: carga.rows[0]?.corte ? carga.rows[0].corte.toISOString() : null };
  if (on === db()) cache = { at: Date.now(), registro: result };
  return result;
}

type Hecho = { autoridad: string | null; fecha: string | null; codigo: string | null; electronico: boolean | null };
export const veredictoDe = (reg: Registro, hecho: Hecho): Veredicto | null => veredicto(hecho, reg.todas);
/** El estado, solo cuando el registro no muestra autorización: es lo que activa el argumento. */
export function sinAutorizacion(reg: Registro, hecho: Hecho): string | null {
  const estado = veredictoDe(reg, hecho)?.estado;
  return estado && (SIN_AUTORIZACION as readonly string[]).includes(estado) ? estado : null;
}

/**
 * Reemplaza el registro por una carga nueva, en una transacción. Una carga que trae menos de la mitad de lo que
 * había se rechaza: es más probable un archivo incompleto que la desaparición de medio registro.
 */
export async function guardarRegistro(client: pg.PoolClient | pg.Client, ubicaciones: Ubicacion[], corte: Date | null): Promise<{ antes: number; ahora: number }> {
  const antes = Number((await client.query<{ n: string }>("SELECT count(*) AS n FROM camaras_autorizadas")).rows[0].n);
  if (ubicaciones.length === 0 || ubicaciones.length < antes / 2) throw new Error(`carga rechazada: trae ${ubicaciones.length} ubicaciones y había ${antes}`);
  await client.query("BEGIN");
  try {
    await client.query("DELETE FROM camaras_autorizadas");
    await client.query(
      `INSERT INTO camaras_autorizadas (id, solicitud, codigo_unico, departamento, municipio, jurisdiccion, solicitante, direccion, codigo, tecnologia, estado_operacion, infracciones, aprobada, inicio, vence, prorroga, latitud, longitud, velocidad)
       SELECT x.id, x.solicitud, x."codigoUnico", x.departamento, x.municipio, x.jurisdiccion, x.solicitante, x.direccion, x.codigo, x.tecnologia, x."estadoOperacion", ARRAY(SELECT jsonb_array_elements_text(x.infracciones)),
              x.aprobada::date, x.inicio::date, x.vence::date, x.prorroga::date, x.latitud, x.longitud, x.velocidad
       FROM jsonb_to_recordset($1::jsonb) AS x(id integer, solicitud text, "codigoUnico" text, departamento text, municipio text, jurisdiccion text, solicitante text, direccion text, codigo text, tecnologia text,
              "estadoOperacion" text, infracciones jsonb, aprobada text, inicio text, vence text, prorroga text, latitud double precision, longitud double precision, velocidad text)
       ON CONFLICT (id) DO NOTHING`,
      [JSON.stringify(ubicaciones)],
    );
    await client.query("INSERT INTO camaras_cargas (corte, ubicaciones) VALUES ($1, $2)", [corte, ubicaciones.length]);
    await client.query("COMMIT");
  } catch (error) {
    await client.query("ROLLBACK").catch(() => undefined);
    throw error;
  }
  olvidarRegistro();
  return { antes, ahora: ubicaciones.length };
}
