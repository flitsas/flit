/**
 * Contratos por vehículo y recobro: la empresa carga en qué fechas cada placa estuvo bajo un contrato, la plataforma
 * atribuye cada comparendo al contrato vigente el día de la infracción y lleva el control de lo cobrado al cliente.
 */
import { TRPCError } from "@trpc/server";
import { z } from "zod";
import { ESTADOS_RECOBRO, origenesDe } from "@shared/contratos";
import { esDiaReal } from "@shared/fechas";
import { audit, db } from "./db";
import { empresaProcedure, gestionProcedure, router } from "./trpc";

/** Une a un comparendo `k` su contrato `ct`: el de esa placa que cubre la fecha de la infracción; si hay dos, el más reciente. */
export const CONTRATO_DE = `LEFT JOIN LATERAL (
  SELECT c.id, c.referencia, c.desde, c.hasta FROM contratos c
  WHERE c.empresa_id = k.empresa_id AND c.placa = k.placa AND c.desde <= k.fecha_comparendo AND (c.hasta IS NULL OR k.fecha_comparendo <= c.hasta)
  ORDER BY c.desde DESC, c.id DESC LIMIT 1) ct ON true`;
const RECOBRO_DE = "LEFT JOIN recobros r ON r.empresa_id = k.empresa_id AND r.numero = k.numero";
const ESTADO = "CASE WHEN ct.id IS NULL THEN 'sin_contrato' ELSE coalesce(r.estado, 'por_cobrar') END";
/** Lo que se cobra al cliente: lo que hoy se debe y, si ya salió de la cartera, el valor de la sanción. */
export const VALOR_RECOBRO = "coalesce(CASE WHEN k.figura THEN k.valor_pagar END, k.valor_infraccion, k.valor, 0)";
const POR_PAGINA = 50;
const HOY = "(now() AT TIME ZONE 'America/Bogota')::date";

const dia = z.string().refine(value => esDiaReal(value, "1990-01-01", "2100-12-31"), "La fecha no es válida.");
const estadoVista = z.enum([...ESTADOS_RECOBRO, "sin_contrato"]);
const buscado = z.string().trim().max(40).default("");
const pagina = z.number().int().min(1).max(100_000).default(1);

/** Filas del recobro de una empresa en un estado, para la pantalla y para la descarga. */
export async function recobroDe(empresaId: number, estado: z.infer<typeof estadoVista>, q: string, limite: number, salto: number) {
  const params: unknown[] = [empresaId, estado];
  let filtro = "";
  if (q) { params.push(`%${q.toUpperCase().replace(/[\\%_]/g, "\\$&")}%`); filtro = ` AND (k.placa LIKE $3 OR upper(k.numero) LIKE $3 OR upper(ct.referencia) LIKE $3)`; }
  const base = `FROM cartera k ${CONTRATO_DE} ${RECOBRO_DE} WHERE k.empresa_id = $1 AND ${ESTADO} = $2${filtro}`;
  const [total, filas] = await Promise.all([
    db().query<{ n: string; valor: string }>(`SELECT count(*) AS n, coalesce(sum(${VALOR_RECOBRO}), 0) AS valor ${base}`, params),
    db().query<{ numero: string; placa: string | null; secretaria: string | null; codigo: string | null; fecha: string | null; figura: boolean; pago: string | null; valor: string; referencia: string | null; nota: string | null; actualizado: Date | null }>(
      `SELECT k.numero, k.placa, k.secretaria, k.codigo_infraccion AS codigo, to_char(k.fecha_comparendo, 'YYYY-MM-DD') AS fecha, k.figura, k.pago_abierto AS pago, ${VALOR_RECOBRO} AS valor,
              ct.referencia, r.nota, r.actualizado_at AS actualizado
       ${base} ORDER BY ct.referencia NULLS LAST, k.fecha_comparendo DESC, k.numero LIMIT ${limite} OFFSET ${salto}`,
      params,
    ),
  ]);
  return {
    total: Number(total.rows[0].n), valor: Number(total.rows[0].valor),
    filas: filas.rows.map(row => ({ ...row, valor: Number(row.valor), situacion: row.figura ? "Pendiente" : row.pago === "SI" ? "Pagado" : "Ya no está pendiente", actualizado: row.actualizado ? row.actualizado.toISOString() : null })),
  };
}

export const contratosRouter = router({
  /** Cuántos contratos hay y cómo se reparten los comparendos por estado de recobro; alimenta los filtros. */
  resumen: empresaProcedure.query(async ({ ctx }) => {
    const [contratos, estados] = await Promise.all([
      // Solo cuentan como vehículos las placas que están en la flota; las demás se informan aparte.
      db().query<{ total: string; vigentes: string; placas: string; fuera: string }>(
        `SELECT count(*) AS total, count(*) FILTER (WHERE desde <= ${HOY} AND (hasta IS NULL OR hasta >= ${HOY})) AS vigentes,
                count(DISTINCT c.placa) FILTER (WHERE EXISTS (SELECT 1 FROM vehiculos v WHERE v.empresa_id = c.empresa_id AND v.placa = c.placa)) AS placas,
                count(DISTINCT c.placa) FILTER (WHERE NOT EXISTS (SELECT 1 FROM vehiculos v WHERE v.empresa_id = c.empresa_id AND v.placa = c.placa)) AS fuera
         FROM contratos c WHERE c.empresa_id = $1`, [ctx.empresaId]),
      db().query<{ estado: string; n: string; valor: string }>(
        `SELECT ${ESTADO} AS estado, count(*) AS n, coalesce(sum(${VALOR_RECOBRO}), 0) AS valor FROM cartera k ${CONTRATO_DE} ${RECOBRO_DE} WHERE k.empresa_id = $1 GROUP BY 1`, [ctx.empresaId]),
    ]);
    const de = (clave: string) => { const row = estados.rows.find(item => item.estado === clave); return { n: Number(row?.n ?? 0), valor: Number(row?.valor ?? 0) }; };
    const c = contratos.rows[0];
    return { contratos: Number(c.total), vigentes: Number(c.vigentes), placas: Number(c.placas), fueraDeFlota: Number(c.fuera), porCobrar: de("por_cobrar"), cobrado: de("cobrado"), recuperado: de("recuperado"), noAplica: de("no_aplica"), sinContrato: de("sin_contrato") };
  }),

  /** Comparendos en un estado de recobro, agrupables por contrato. */
  recobro: empresaProcedure.input(z.object({ estado: estadoVista.default("por_cobrar"), q: buscado, pagina })).query(async ({ ctx, input }) => {
    const data = await recobroDe(ctx.empresaId, input.estado, input.q, POR_PAGINA, (input.pagina - 1) * POR_PAGINA);
    return { ...data, porPagina: POR_PAGINA };
  }),

  /** Cambia el estado de recobro de uno o varios comparendos. Solo cuentan los que tienen contrato en su fecha. */
  marcar: gestionProcedure
    .input(z.object({
      numeros: z.array(z.string().regex(/^[A-Za-z0-9-]{4,40}$/)).min(1).max(500).optional(),
      /** En vez de números: todos los comparendos de un estado que coinciden con una búsqueda (hasta 500). */
      filtro: z.object({ estado: z.enum(ESTADOS_RECOBRO), q: z.string().trim().min(2).max(40) }).optional(),
      estado: z.enum(ESTADOS_RECOBRO), nota: z.string().trim().max(300).default(""),
    }).refine(item => Boolean(item.numeros) !== Boolean(item.filtro), "Indica los comparendos o la búsqueda."))
    .mutation(async ({ ctx, input }) => {
      let numeros = input.numeros ?? [];
      if (input.filtro) {
        const hallados = await recobroDe(ctx.empresaId, input.filtro.estado, input.filtro.q, 501, 0);
        if (hallados.total > 500) throw new TRPCError({ code: "BAD_REQUEST", message: "La búsqueda trae más de 500 comparendos. Acótala e inténtalo de nuevo." });
        numeros = hallados.filas.map(row => row.numero);
        if (numeros.length === 0) return { cambiados: 0 };
      }
      // Solo los que tienen contrato en su fecha y cuyo estado actual permite el paso pedido (como en la pantalla).
      const propios = (n: number) => `SELECT k.numero FROM cartera k ${CONTRATO_DE} WHERE k.empresa_id = $1 AND k.numero = ANY($2::text[]) AND ct.id IS NOT NULL
        AND coalesce((SELECT r.estado FROM recobros r WHERE r.empresa_id = k.empresa_id AND r.numero = k.numero), 'por_cobrar') = ANY($${n}::text[])`;
      const origenes = origenesDe(input.estado);
      const done = input.estado === "por_cobrar"
        ? await db().query(`DELETE FROM recobros WHERE empresa_id = $1 AND numero IN (${propios(3)})`, [ctx.empresaId, numeros, origenes])
        : await db().query(
          `INSERT INTO recobros (empresa_id, numero, estado, nota, actualizado_por) SELECT $1, x.numero, $3, nullif($4, ''), $5 FROM (${propios(6)}) x
           ON CONFLICT (empresa_id, numero) DO UPDATE SET estado = excluded.estado, nota = excluded.nota, actualizado_por = excluded.actualizado_por, actualizado_at = now()`,
          [ctx.empresaId, numeros, input.estado, input.nota, ctx.user.id, origenes]);
      await audit({ actorId: ctx.user.id, action: "recobro.marcado", detail: { empresa: ctx.empresaId, estado: input.estado, comparendos: done.rowCount ?? 0 } });
      return { cambiados: done.rowCount ?? 0 };
    }),

  /** Contratos cargados, con los comparendos que les corresponden. */
  lista: empresaProcedure.input(z.object({ q: buscado, pagina })).query(async ({ ctx, input }) => {
    const params: unknown[] = [ctx.empresaId];
    let filtro = "";
    if (input.q) { params.push(`%${input.q.toUpperCase().replace(/[\\%_]/g, "\\$&")}%`); filtro = " AND (c.placa LIKE $2 OR upper(c.referencia) LIKE $2)"; }
    const total = await db().query<{ n: string }>(`SELECT count(*) AS n FROM contratos c WHERE c.empresa_id = $1${filtro}`, params);
    const { rows } = await db().query<{ id: number; placa: string; referencia: string; desde: string; hasta: string | null; vigente: boolean; comparendos: string; valor: string }>(
      `WITH suyos AS (SELECT ct.id, count(*) AS n, sum(${VALOR_RECOBRO}) AS valor FROM cartera k ${CONTRATO_DE} WHERE k.empresa_id = $1 AND ct.id IS NOT NULL GROUP BY ct.id)
       SELECT c.id, c.placa, c.referencia, to_char(c.desde, 'YYYY-MM-DD') AS desde, to_char(c.hasta, 'YYYY-MM-DD') AS hasta, (c.desde <= ${HOY} AND (c.hasta IS NULL OR c.hasta >= ${HOY})) AS vigente,
              coalesce(s.n, 0) AS comparendos, coalesce(s.valor, 0) AS valor
       FROM contratos c LEFT JOIN suyos s ON s.id = c.id WHERE c.empresa_id = $1${filtro}
       ORDER BY coalesce(s.valor, 0) DESC, c.placa, c.desde DESC LIMIT ${POR_PAGINA} OFFSET ${(input.pagina - 1) * POR_PAGINA}`,
      params,
    );
    return { total: Number(total.rows[0].n), porPagina: POR_PAGINA, contratos: rows.map(row => ({ ...row, comparendos: Number(row.comparendos), valor: Number(row.valor) })) };
  }),

  /** Carga por tandas desde un archivo. Un contrato que ya estaba (misma placa y referencia) actualiza sus fechas. */
  cargar: gestionProcedure
    .input(z.object({
      filas: z.array(z.object({ placa: z.string().regex(/^[A-Z0-9]{5,7}$/), referencia: z.string().regex(/^[A-Za-z0-9][A-Za-z0-9 ._/-]{0,39}$/), desde: dia, hasta: dia.nullable() }).refine(item => item.hasta === null || item.hasta >= item.desde, "La fecha de fin es anterior al inicio.")).min(1).max(2000),
      agregar: z.boolean().default(false),
    }))
    .mutation(async ({ ctx, input }) => {
      const datos = JSON.stringify(input.filas);
      const tabla = "jsonb_to_recordset($2::jsonb) AS x(placa text, referencia text, desde text, hasta text)";
      let agregados = 0;
      if (input.agregar) agregados = (await db().query(`INSERT INTO vehiculos (empresa_id, placa) SELECT DISTINCT $1::int, x.placa FROM ${tabla} ON CONFLICT DO NOTHING`, [ctx.empresaId, datos])).rowCount ?? 0;
      const { rows } = await db().query<{ nuevo: boolean }>(
        `INSERT INTO contratos (empresa_id, placa, referencia, desde, hasta)
         SELECT DISTINCT ON (x.placa, x.referencia) $1::int, x.placa, x.referencia, x.desde::date, x.hasta::date FROM ${tabla}
         ON CONFLICT (empresa_id, placa, referencia) DO UPDATE SET desde = excluded.desde, hasta = excluded.hasta, updated_at = now() RETURNING (xmax = 0) AS nuevo`,
        [ctx.empresaId, datos],
      );
      const nuevos = rows.filter(row => row.nuevo).length;
      // Placas del archivo que no están en la flota: el contrato se guarda, pero se avisa cuáles son para agregarlas o corregirlas.
      const fuera = await db().query<{ placa: string }>(
        `SELECT DISTINCT x.placa FROM ${tabla} WHERE NOT EXISTS (SELECT 1 FROM vehiculos v WHERE v.empresa_id = $1 AND v.placa = x.placa) ORDER BY 1`,
        [ctx.empresaId, datos],
      );
      await audit({ actorId: ctx.user.id, action: "contratos.cargados", detail: { empresa: ctx.empresaId, recibidos: input.filas.length, nuevos, actualizados: rows.length - nuevos, agregados, fueraDeFlota: fuera.rows.length } });
      return { nuevos, actualizados: rows.length - nuevos, agregados, fueraDeFlota: fuera.rows.map(row => row.placa) };
    }),

  quitar: gestionProcedure.input(z.object({ id: z.number().int().positive().max(2_147_483_647) })).mutation(async ({ ctx, input }) => {
    const { rowCount } = await db().query("DELETE FROM contratos WHERE id = $1 AND empresa_id = $2", [input.id, ctx.empresaId]);
    if (!rowCount) throw new TRPCError({ code: "NOT_FOUND", message: "El contrato no existe." });
    await audit({ actorId: ctx.user.id, action: "contratos.quitado", detail: { empresa: ctx.empresaId, contrato: input.id } });
    return { ok: true };
  }),
});
