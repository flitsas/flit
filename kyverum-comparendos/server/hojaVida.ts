/**
 * Hoja de vida del vehículo: siniestros declarados, mantenimientos y lecturas del odómetro. Se registran a mano o por
 * archivo (la aseguradora, el taller o el locatario los entregan así). No se guardan personas: un siniestro cuenta
 * heridos y fallecidos como números y, si se sabe, el conductor va por su código interno.
 */
import { TRPCError } from "@trpc/server";
import { z } from "zod";
import { ORIGENES_SINIESTRO, RECLAMOS, SINIESTRO_GRAVE, TIPOS_MANTENIMIENTO, TIPOS_SINIESTRO } from "@shared/activos";
import { codigoDeCelda } from "@shared/conductores";
import { esDiaReal } from "@shared/fechas";
import { CONTRATO_DE } from "./contratos";
import { audit, db } from "./db";
import { empresaProcedure, gestionProcedure, router } from "./trpc";

const HOY = "(now() AT TIME ZONE 'America/Bogota')::date";
const POR_PAGINA = 50;
const placa = z.string().trim().toUpperCase().regex(/^[A-Z0-9]{4,8}$/, "La placa no es válida.");
const id = z.number().int().positive().max(2_147_483_647);
/** Una fecha pasada (o de hoy): un siniestro o un mantenimiento no ocurren en el futuro. */
const pasado = z.string().refine(value => esDiaReal(value, "1990-01-01", new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date())), "La fecha no es válida o es futura.");
const pesos = z.number().min(0, "El valor no puede ser negativo.").max(99_999_999_999, "El valor es demasiado grande.");
const km = z.number().int("El kilometraje es un número entero.").min(0, "El kilometraje no puede ser negativo.").max(5_000_000, "El kilometraje es demasiado grande.");
/** Texto opcional: vacío o ausente se guarda como nulo, nunca como cadena vacía. */
const corto = (max: number, campo: string) => z.string().optional().transform(value => value?.trim() ?? "").pipe(z.string().max(max, `${campo} puede tener máximo ${max} caracteres.`)).transform(value => value || null);
const conductor = z.string().optional().transform(value => value?.trim().toUpperCase() || null).refine(value => value === null || codigoDeCelda(value) === value, "El conductor va por su código interno (con algún número, sin espacios y sin parecer un documento).");
const money = (value: string | null) => (value === null ? null : Number(value));
const n = (value: string | null | undefined) => Number(value ?? 0);

async function enFlota(empresaId: number, placaBuscada: string) {
  const { rowCount } = await db().query("SELECT 1 FROM vehiculos WHERE empresa_id = $1 AND placa = $2", [empresaId, placaBuscada]);
  if (!rowCount) throw new TRPCError({ code: "NOT_FOUND", message: `${placaBuscada} no está en la flota de la empresa.` });
}

const siniestro = z.object({
  placa, ocurrido: pasado, municipio: corto(80, "El municipio"), tipo: z.enum(TIPOS_SINIESTRO, { message: "Elige el tipo de siniestro." }),
  heridos: z.number().int().min(0).max(500).default(0), fallecidos: z.number().int().min(0).max(500).default(0),
  laboral: z.boolean().nullable().default(null), conductor,
  costoDirecto: pesos.nullable().default(null), costoIndirecto: pesos.nullable().default(null), indemnizado: pesos.nullable().default(null),
  reclamo: z.enum(RECLAMOS).default("sin_reclamo"), origen: z.enum(ORIGENES_SINIESTRO, { message: "Indica quién reportó el siniestro." }),
  nota: corto(300, "La nota"),
}).refine(item => item.tipo !== "fatalidad" || item.fallecidos > 0, { message: "Un siniestro con víctimas fatales necesita el número de fallecidos.", path: ["fallecidos"] })
  .refine(item => !["heridos_leves", "heridos_graves"].includes(item.tipo) || item.heridos > 0, { message: "Indica cuántos heridos hubo.", path: ["heridos"] });

const mantenimiento = z.object({
  placa, fecha: pasado, kilometraje: km.nullable().default(null), tipo: z.enum(TIPOS_MANTENIMIENTO, { message: "Elige si fue preventivo o correctivo." }),
  descripcion: corto(300, "La descripción"), taller: corto(80, "El taller"), costo: pesos.nullable().default(null),
});

/** Una lectura nueva no puede ser menor que una anterior ni mayor que una posterior: el odómetro no retrocede. */
async function lecturaCoherente(q: { query: (texto: string, valores: unknown[]) => Promise<{ rows: { antes: number | null; despues: number | null }[] }> }, empresaId: number, placa: string, leido: string, kilometraje: number) {
  const { rows: [vecinas] } = await q.query(
    `SELECT (SELECT max(kilometraje) FROM lecturas_odometro WHERE empresa_id = $1 AND placa = $2 AND leido < $3) AS antes,
            (SELECT min(kilometraje) FROM lecturas_odometro WHERE empresa_id = $1 AND placa = $2 AND leido > $3) AS despues`, [empresaId, placa, leido]);
  if (vecinas.antes !== null && kilometraje < vecinas.antes) throw new TRPCError({ code: "BAD_REQUEST", message: `Una lectura anterior ya marca ${vecinas.antes.toLocaleString("es-CO")} km: el odómetro no retrocede.` });
  if (vecinas.despues !== null && kilometraje > vecinas.despues) throw new TRPCError({ code: "BAD_REQUEST", message: `Una lectura posterior marca ${vecinas.despues.toLocaleString("es-CO")} km: revisa la fecha o el kilometraje.` });
}

export const hojaVidaRouter = router({
  /** Siniestros de la flota con su resumen de los últimos 12 meses. */
  siniestros: empresaProcedure.input(z.object({ q: z.string().trim().max(40).default(""), tipo: z.enum(TIPOS_SINIESTRO).optional(), pagina: z.number().int().min(1).max(100_000).default(1) })).query(async ({ ctx, input }) => {
    const params: unknown[] = [ctx.empresaId];
    const where = ["s.empresa_id = $1"];
    if (input.q) { params.push(`%${input.q.toUpperCase().replace(/[\\%_]/g, "\\$&")}%`); where.push(`(s.placa LIKE $${params.length} OR upper(coalesce(s.municipio, '')) LIKE $${params.length} OR upper(coalesce(ct.referencia, '')) LIKE $${params.length})`); }
    if (input.tipo) { params.push(input.tipo); where.push(`s.tipo = $${params.length}`); }
    // El contrato del siniestro es el que cubría la placa el día que ocurrió, como con los comparendos.
    const contrato = CONTRATO_DE.replaceAll("k.empresa_id", "s.empresa_id").replaceAll("k.placa", "s.placa").replaceAll("k.fecha_comparendo", "s.ocurrido");
    const base = `FROM siniestros s ${contrato} WHERE ${where.join(" AND ")}`;
    const [total, resumen, filas] = await Promise.all([
      db().query<{ n: string }>(`SELECT count(*) AS n ${base}`, params),
      db().query<Record<string, string | null>>(
        `SELECT count(*) AS n, count(*) FILTER (WHERE tipo = ANY($2::text[])) AS graves, coalesce(sum(heridos), 0) AS heridos, coalesce(sum(fallecidos), 0) AS fallecidos,
                coalesce(sum(coalesce(costo_directo, 0) + coalesce(costo_indirecto, 0)), 0) AS costo, coalesce(sum(indemnizado), 0) AS indemnizado,
                count(*) FILTER (WHERE reclamo = 'en_tramite') AS tramite, count(DISTINCT placa) AS placas
         FROM siniestros WHERE empresa_id = $1 AND ocurrido >= ${HOY} - 365`, [ctx.empresaId, SINIESTRO_GRAVE]),
      db().query<{ id: number; placa: string; ocurrido: string; municipio: string | null; tipo: string; heridos: number; fallecidos: number; laboral: boolean | null; conductor: string | null; directo: string | null; indirecto: string | null; indemnizado: string | null; reclamo: string; origen: string; nota: string | null; contrato: string | null }>(
        `SELECT s.id, s.placa, to_char(s.ocurrido, 'YYYY-MM-DD') AS ocurrido, s.municipio, s.tipo, s.heridos, s.fallecidos, s.laboral, s.conductor, s.costo_directo AS directo, s.costo_indirecto AS indirecto,
                s.indemnizado, s.reclamo, s.origen, s.nota, ct.referencia AS contrato
         ${base} ORDER BY s.ocurrido DESC, s.id DESC LIMIT ${POR_PAGINA} OFFSET ${(input.pagina - 1) * POR_PAGINA}`, params),
    ]);
    const r = resumen.rows[0];
    return {
      total: n(total.rows[0].n), porPagina: POR_PAGINA,
      ultimoAnio: { siniestros: n(r.n), graves: n(r.graves), heridos: n(r.heridos), fallecidos: n(r.fallecidos), costo: n(r.costo), indemnizado: n(r.indemnizado), enTramite: n(r.tramite), vehiculos: n(r.placas) },
      filas: filas.rows.map(row => ({ ...row, directo: money(row.directo), indirecto: money(row.indirecto), indemnizado: money(row.indemnizado) })),
    };
  }),

  /** Registra un siniestro o, con `id`, corrige uno ya registrado. */
  guardarSiniestro: gestionProcedure.input(z.object({ id: id.optional(), datos: siniestro })).mutation(async ({ ctx, input }) => {
    const d = input.datos;
    await enFlota(ctx.empresaId, d.placa);
    const valores = [ctx.empresaId, d.placa, d.ocurrido, d.municipio, d.tipo, d.heridos, d.fallecidos, d.laboral, d.conductor, d.costoDirecto, d.costoIndirecto, d.indemnizado, d.reclamo, d.origen, d.nota];
    let guardado: number;
    if (input.id) {
      const { rows } = await db().query<{ id: number }>(
        `UPDATE siniestros SET placa = $2, ocurrido = $3, municipio = $4, tipo = $5, heridos = $6, fallecidos = $7, laboral = $8, conductor = $9, costo_directo = $10, costo_indirecto = $11, indemnizado = $12,
                reclamo = $13, origen = $14, nota = $15, updated_at = now() WHERE empresa_id = $1 AND id = $16 RETURNING id`, [...valores, input.id]);
      if (!rows[0]) throw new TRPCError({ code: "NOT_FOUND", message: "Ese siniestro ya no está registrado." });
      guardado = rows[0].id;
    } else {
      const { rows } = await db().query<{ id: number }>(
        `INSERT INTO siniestros (empresa_id, placa, ocurrido, municipio, tipo, heridos, fallecidos, laboral, conductor, costo_directo, costo_indirecto, indemnizado, reclamo, origen, nota, created_by)
         VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16) RETURNING id`, [...valores, ctx.user.id]);
      guardado = rows[0].id;
    }
    await audit({ actorId: ctx.user.id, action: input.id ? "siniestros.corregido" : "siniestros.registrado", detail: { empresa: ctx.empresaId, siniestro: guardado, placa: d.placa, tipo: d.tipo } });
    return { id: guardado };
  }),

  quitarSiniestro: gestionProcedure.input(z.object({ id })).mutation(async ({ ctx, input }) => {
    const { rows } = await db().query<{ placa: string }>("DELETE FROM siniestros WHERE empresa_id = $1 AND id = $2 RETURNING placa", [ctx.empresaId, input.id]);
    if (!rows[0]) throw new TRPCError({ code: "NOT_FOUND", message: "Ese siniestro ya no está registrado." });
    await audit({ actorId: ctx.user.id, action: "siniestros.quitado", detail: { empresa: ctx.empresaId, siniestro: input.id, placa: rows[0].placa } });
    return { ok: true };
  }),

  /** Carga por archivo de los siniestros que entrega la aseguradora. El mismo siniestro (placa, fecha y tipo) no se repite. */
  cargarSiniestros: gestionProcedure.input(z.object({
    filas: z.array(z.object({
      placa, ocurrido: pasado, tipo: z.enum(TIPOS_SINIESTRO), heridos: z.number().int().min(0).max(500), fallecidos: z.number().int().min(0).max(500),
      municipio: z.string().max(80).nullable(), costoDirecto: pesos.nullable(), indemnizado: pesos.nullable(), reclamo: z.enum(RECLAMOS),
    })).min(1).max(2000),
    origen: z.enum(ORIGENES_SINIESTRO),
  })).mutation(async ({ ctx, input }) => {
    const datos = JSON.stringify(input.filas);
    const { rowCount } = await db().query(
      `INSERT INTO siniestros (empresa_id, placa, ocurrido, municipio, tipo, heridos, fallecidos, costo_directo, indemnizado, reclamo, origen, created_by)
       SELECT $1, x.placa, x.ocurrido::date, x.municipio, x.tipo, x.heridos, x."fallecidos", x."costoDirecto", x.indemnizado, x.reclamo, $3, $4
       FROM jsonb_to_recordset($2::jsonb) AS x(placa text, ocurrido text, municipio text, tipo text, heridos integer, fallecidos integer, "costoDirecto" numeric, indemnizado numeric, reclamo text)
       WHERE EXISTS (SELECT 1 FROM vehiculos v WHERE v.empresa_id = $1 AND v.placa = x.placa)
         AND NOT EXISTS (SELECT 1 FROM siniestros s WHERE s.empresa_id = $1 AND s.placa = x.placa AND s.ocurrido = x.ocurrido::date AND s.tipo = x.tipo)`,
      [ctx.empresaId, datos, input.origen, ctx.user.id],
    );
    const fuera = await db().query<{ n: string }>(
      "SELECT count(DISTINCT x.placa) AS n FROM jsonb_to_recordset($2::jsonb) AS x(placa text) WHERE NOT EXISTS (SELECT 1 FROM vehiculos v WHERE v.empresa_id = $1 AND v.placa = x.placa)", [ctx.empresaId, datos]);
    const result = { nuevos: rowCount ?? 0, yaEstaban: input.filas.length - (rowCount ?? 0) - n(fuera.rows[0].n), fueraDeFlota: n(fuera.rows[0].n) };
    await audit({ actorId: ctx.user.id, action: "siniestros.cargados", detail: { empresa: ctx.empresaId, origen: input.origen, ...result } });
    return result;
  }),

  /** Mantenimientos de la flota, del más reciente al más antiguo, con lo programado frente a lo correctivo del año. */
  mantenimientos: empresaProcedure.input(z.object({ q: z.string().trim().max(40).default(""), tipo: z.enum(TIPOS_MANTENIMIENTO).optional(), pagina: z.number().int().min(1).max(100_000).default(1) })).query(async ({ ctx, input }) => {
    const params: unknown[] = [ctx.empresaId];
    const where = ["m.empresa_id = $1"];
    if (input.q) { params.push(`%${input.q.toUpperCase().replace(/[\\%_]/g, "\\$&")}%`); where.push(`(m.placa LIKE $${params.length} OR upper(coalesce(m.taller, '')) LIKE $${params.length} OR upper(coalesce(m.descripcion, '')) LIKE $${params.length})`); }
    if (input.tipo) { params.push(input.tipo); where.push(`m.tipo = $${params.length}`); }
    const base = `FROM mantenimientos m WHERE ${where.join(" AND ")}`;
    const [total, resumen, filas] = await Promise.all([
      db().query<{ n: string }>(`SELECT count(*) AS n ${base}`, params),
      db().query<Record<string, string | null>>(
        `SELECT count(*) FILTER (WHERE tipo = 'preventivo') AS preventivos, count(*) FILTER (WHERE tipo = 'correctivo') AS correctivos, coalesce(sum(costo), 0) AS costo, count(DISTINCT placa) AS placas,
                (SELECT count(*) FROM vehiculos v WHERE v.empresa_id = $1 AND v.estado_activo IN ('activo', 'por_aclarar')) AS flota
         FROM mantenimientos WHERE empresa_id = $1 AND fecha >= ${HOY} - 365`, [ctx.empresaId]),
      db().query<{ id: number; placa: string; fecha: string; kilometraje: number | null; tipo: string; descripcion: string | null; taller: string | null; costo: string | null; origen: string }>(
        `SELECT m.id, m.placa, to_char(m.fecha, 'YYYY-MM-DD') AS fecha, m.kilometraje, m.tipo, m.descripcion, m.taller, m.costo, m.origen ${base} ORDER BY m.fecha DESC, m.id DESC LIMIT ${POR_PAGINA} OFFSET ${(input.pagina - 1) * POR_PAGINA}`, params),
    ]);
    const r = resumen.rows[0];
    return {
      total: n(total.rows[0].n), porPagina: POR_PAGINA,
      ultimoAnio: { preventivos: n(r.preventivos), correctivos: n(r.correctivos), costo: n(r.costo), vehiculos: n(r.placas), flota: n(r.flota) },
      filas: filas.rows.map(row => ({ ...row, costo: money(row.costo) })),
    };
  }),

  /** Registra un mantenimiento; si trae kilometraje, queda también como lectura del odómetro de ese día. */
  guardarMantenimiento: gestionProcedure.input(mantenimiento).mutation(async ({ ctx, input }) => {
    await enFlota(ctx.empresaId, input.placa);
    const client = await db().connect();
    try {
      await client.query("BEGIN");
      const { rows } = await client.query<{ id: number }>(
        `INSERT INTO mantenimientos (empresa_id, placa, fecha, kilometraje, tipo, descripcion, taller, costo, origen, created_by) VALUES ($1, $2, $3, $4, $5, $6, $7, $8, 'empresa', $9)
         ON CONFLICT DO NOTHING RETURNING id`,
        [ctx.empresaId, input.placa, input.fecha, input.kilometraje, input.tipo, input.descripcion, input.taller, input.costo, ctx.user.id]);
      if (!rows[0]) throw new TRPCError({ code: "CONFLICT", message: "Ese mantenimiento ya está registrado para esa placa y esa fecha." });
      if (input.kilometraje !== null) {
        // El kilometraje del mantenimiento es una lectura del odómetro: mismo control que «Registrar kilometraje».
        await lecturaCoherente(client, ctx.empresaId, input.placa, input.fecha, input.kilometraje);
        await client.query(
          "INSERT INTO lecturas_odometro (empresa_id, placa, leido, kilometraje, origen) VALUES ($1, $2, $3, $4, 'mantenimiento') ON CONFLICT (empresa_id, placa, leido) DO UPDATE SET kilometraje = greatest(lecturas_odometro.kilometraje, excluded.kilometraje)",
          [ctx.empresaId, input.placa, input.fecha, input.kilometraje]);
      }
      await audit({ actorId: ctx.user.id, action: "mantenimientos.registrado", detail: { empresa: ctx.empresaId, mantenimiento: rows[0].id, placa: input.placa, tipo: input.tipo } }, client);
      await client.query("COMMIT");
      return { id: rows[0].id };
    } catch (error) {
      await client.query("ROLLBACK").catch(() => undefined);
      throw error;
    } finally { client.release(); }
  }),

  quitarMantenimiento: gestionProcedure.input(z.object({ id })).mutation(async ({ ctx, input }) => {
    const { rows } = await db().query<{ placa: string }>("DELETE FROM mantenimientos WHERE empresa_id = $1 AND id = $2 RETURNING placa", [ctx.empresaId, input.id]);
    if (!rows[0]) throw new TRPCError({ code: "NOT_FOUND", message: "Ese mantenimiento ya no está registrado." });
    await audit({ actorId: ctx.user.id, action: "mantenimientos.quitado", detail: { empresa: ctx.empresaId, mantenimiento: input.id, placa: rows[0].placa } });
    return { ok: true };
  }),

  /** Carga por archivo de los mantenimientos del taller. Una fila ya cargada no se duplica; su kilometraje alimenta el odómetro. */
  cargarMantenimientos: gestionProcedure.input(z.object({
    filas: z.array(z.object({ placa, fecha: pasado, tipo: z.enum(TIPOS_MANTENIMIENTO), kilometraje: km.nullable(), descripcion: z.string().max(300).nullable(), taller: z.string().max(80).nullable(), costo: pesos.nullable() })).min(1).max(2000),
  })).mutation(async ({ ctx, input }) => {
    const datos = JSON.stringify(input.filas);
    const tabla = "jsonb_to_recordset($2::jsonb) AS x(placa text, fecha text, tipo text, kilometraje integer, descripcion text, taller text, costo numeric)";
    const propia = "EXISTS (SELECT 1 FROM vehiculos v WHERE v.empresa_id = $1 AND v.placa = x.placa)";
    const client = await db().connect();
    try {
      await client.query("BEGIN");
      const nuevos = await client.query(
        `INSERT INTO mantenimientos (empresa_id, placa, fecha, kilometraje, tipo, descripcion, taller, costo, origen, created_by)
         SELECT $1, x.placa, x.fecha::date, x.kilometraje, x.tipo, x.descripcion, x.taller, x.costo, 'archivo', $3 FROM ${tabla} WHERE ${propia} ON CONFLICT DO NOTHING`, [ctx.empresaId, datos, ctx.user.id]);
      await client.query(
        `INSERT INTO lecturas_odometro (empresa_id, placa, leido, kilometraje, origen)
         SELECT DISTINCT ON (x.placa, x.fecha) $1::int, x.placa, x.fecha::date, x.kilometraje, 'mantenimiento' FROM ${tabla} WHERE x.kilometraje IS NOT NULL AND ${propia} ORDER BY x.placa, x.fecha, x.kilometraje DESC
         ON CONFLICT (empresa_id, placa, leido) DO UPDATE SET kilometraje = greatest(lecturas_odometro.kilometraje, excluded.kilometraje)`, [ctx.empresaId, datos]);
      const fuera = await client.query<{ n: string }>(`SELECT count(*) AS n FROM ${tabla} WHERE NOT ${propia}`, [ctx.empresaId, datos]);
      const result = { nuevos: nuevos.rowCount ?? 0, fueraDeFlota: n(fuera.rows[0].n), yaEstaban: input.filas.length - (nuevos.rowCount ?? 0) - n(fuera.rows[0].n) };
      await audit({ actorId: ctx.user.id, action: "mantenimientos.cargados", detail: { empresa: ctx.empresaId, ...result } }, client);
      await client.query("COMMIT");
      return result;
    } catch (error) {
      await client.query("ROLLBACK").catch(() => undefined);
      throw error;
    } finally { client.release(); }
  }),

  /** Una lectura del odómetro. No puede ser menor que una lectura anterior ni mayor que una posterior. */
  guardarLectura: gestionProcedure.input(z.object({ placa, leido: pasado, kilometraje: km })).mutation(async ({ ctx, input }) => {
    await enFlota(ctx.empresaId, input.placa);
    await lecturaCoherente(db(), ctx.empresaId, input.placa, input.leido, input.kilometraje);
    await db().query(
      "INSERT INTO lecturas_odometro (empresa_id, placa, leido, kilometraje, origen) VALUES ($1, $2, $3, $4, 'empresa') ON CONFLICT (empresa_id, placa, leido) DO UPDATE SET kilometraje = excluded.kilometraje, origen = excluded.origen",
      [ctx.empresaId, input.placa, input.leido, input.kilometraje]);
    await audit({ actorId: ctx.user.id, action: "odometro.registrado", detail: { empresa: ctx.empresaId, placa: input.placa, leido: input.leido } });
    return { ok: true };
  }),
});
