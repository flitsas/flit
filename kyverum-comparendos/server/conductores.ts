/**
 * Conductores y licencias: qué conductor (por su código interno en la empresa) tenía cada vehículo el día de cada
 * comparendo, cuántos y cuáles acumula, y cuándo vence su licencia. Sirve para advertir a quien más comparendos
 * recibe y para el cambio de infractor. Por regla del proyecto no se guardan nombres ni documentos de personas,
 * salvo una excepción controlada: el tenedor del vehículo (documento y nombre), que se guarda CIFRADO y minimizado
 * solo para consultar los portales de impuesto que facturan al tenedor, con autorización del banco (Ley 1581/2012,
 * confirmada por el PO el 18/11/2026). El conductor por placa del cambio de infractor está en server/sede/automatica.ts. Ver server/cifrado.ts y la migración 0032.
 */
import { TRPCError } from "@trpc/server";
import { z } from "zod";
import { CATEGORIAS, CODIGO_CONDUCTOR, codigoDeCelda } from "@shared/conductores";
import { esDiaReal } from "@shared/fechas";
import { oraciones } from "@shared/textos";
import { AVISO_DIAS } from "@shared/vencimientos";
import { cifradoConfigurado, cifrar, descifrar, enmascarar } from "./cifrado";
import { audit, db } from "./db";
import { empresaProcedure, gestionProcedure, router } from "./trpc";

const TIPOS_DOC = ["CC", "CE", "PA", "PT", "NIT"] as const;

/**
 * El tenedor (documento y nombre) de un conductor, descifrado, para consultar los portales de impuesto que facturan al
 * tenedor. Es dato personal: solo se descifra aquí, en el momento de usarlo, y su lectura queda en auditoría. `null` si
 * el conductor no tiene tenedor cargado.
 */
export async function tenedorDe(empresaId: number, codigo: string, actorId: number): Promise<{ tipo: string; documento: string; nombre: string } | null> {
  const { rows: [row] } = await db().query<{ tipo: string | null; doc: Buffer | null; nombre: Buffer | null }>(
    "SELECT tenedor_tipo AS tipo, tenedor_doc AS doc, tenedor_nombre AS nombre FROM conductores WHERE empresa_id = $1 AND codigo = $2", [empresaId, codigo],
  );
  if (!row?.tipo || !row.doc) return null;
  const documento = descifrar(row.doc);
  const nombre = descifrar(row.nombre);
  if (!documento) return null;
  await audit({ actorId, action: "conductores.tenedor_read", detail: { empresa: empresaId, codigo } });
  return { tipo: row.tipo, documento, nombre: nombre ?? "" };
}

/** Une a un comparendo `k` la asignación `asg` vigente para su placa el día de la infracción; si hay dos, la más reciente. */
export const CONDUCTOR_DE = `LEFT JOIN LATERAL (
  SELECT a.conductor FROM asignaciones a
  WHERE a.empresa_id = k.empresa_id AND a.placa = k.placa AND a.desde <= k.fecha_comparendo AND (a.hasta IS NULL OR k.fecha_comparendo <= a.hasta)
  ORDER BY a.desde DESC, a.id DESC LIMIT 1) asg ON true`;
const HOY = "(now() AT TIME ZONE 'America/Bogota')::date";
const POR_PAGINA = 50;
const dia = z.string().refine(value => esDiaReal(value, "1990-01-01", "2100-12-31"), "La fecha no es válida.");
const codigo = z.string().trim().toUpperCase().refine(value => codigoDeCelda(value) === value, "El código del conductor debe ser un código interno (con algún número, sin espacios y sin parecer un documento).");
const LICENCIA = {
  vencida: `c.licencia_vence < ${HOY}`,
  por_vencer: `c.licencia_vence >= ${HOY} AND c.licencia_vence <= ${HOY} + ${AVISO_DIAS}`,
};

export const conductoresRouter = router({
  resumen: empresaProcedure.query(async ({ ctx }) => {
    const { rows: [r] } = await db().query<Record<string, string>>(
      `SELECT (SELECT count(*) FROM conductores c WHERE c.empresa_id = $1) AS conductores,
              (SELECT count(*) FROM conductores c WHERE c.empresa_id = $1 AND ${LICENCIA.vencida}) AS vencidas,
              (SELECT count(*) FROM conductores c WHERE c.empresa_id = $1 AND ${LICENCIA.por_vencer}) AS "porVencer",
              (SELECT count(*) FROM conductores c WHERE c.empresa_id = $1 AND c.licencia_vence IS NULL) AS "sinLicencia",
              (SELECT count(DISTINCT placa) FROM asignaciones a WHERE a.empresa_id = $1 AND a.desde <= ${HOY} AND (a.hasta IS NULL OR a.hasta >= ${HOY})) AS asignados,
              (SELECT count(*) FROM cartera k ${CONDUCTOR_DE} WHERE k.empresa_id = $1 AND asg.conductor IS NOT NULL) AS atribuidos,
              (SELECT count(*) FROM cartera k ${CONDUCTOR_DE} WHERE k.empresa_id = $1 AND k.figura AND asg.conductor IS NOT NULL) AS "atribuidosPendientes",
              (SELECT count(*) FROM cartera k ${CONDUCTOR_DE} WHERE k.empresa_id = $1 AND k.figura AND asg.conductor IS NULL AND EXISTS (SELECT 1 FROM asignaciones a WHERE a.empresa_id = k.empresa_id AND a.placa = k.placa)) AS "sinConductor"`,
      [ctx.empresaId],
    );
    const n = (key: string) => Number(r[key] ?? 0);
    return { conductores: n("conductores"), vencidas: n("vencidas"), porVencer: n("porVencer"), sinLicencia: n("sinLicencia"), asignados: n("asignados"), atribuidos: n("atribuidos"), atribuidosPendientes: n("atribuidosPendientes"), sinConductor: n("sinConductor") };
  }),

  /** Conductores, de quien más comparendos pendientes acumula a quien menos. */
  lista: empresaProcedure.input(z.object({
    q: z.string().trim().max(20).default(""),
    ver: z.enum(["todos", "vencida", "por_vencer", "con_pendientes"]).default("todos"),
    pagina: z.number().int().min(1).max(100_000).default(1),
  })).query(async ({ ctx, input }) => {
    const params: unknown[] = [ctx.empresaId];
    const where = ["c.empresa_id = $1"];
    if (input.q) { params.push(`%${input.q.toUpperCase().replace(/[\\%_]/g, "\\$&")}%`); where.push(`(c.codigo LIKE $${params.length} OR EXISTS (SELECT 1 FROM asignaciones a WHERE a.empresa_id = c.empresa_id AND a.conductor = c.codigo AND a.placa LIKE $${params.length}))`); }
    if (input.ver === "vencida") where.push(LICENCIA.vencida);
    if (input.ver === "por_vencer") where.push(LICENCIA.por_vencer);
    if (input.ver === "con_pendientes") where.push("coalesce(s.pendientes, 0) > 0");
    const base = `FROM conductores c LEFT JOIN suyos s ON s.conductor = c.codigo WHERE ${where.join(" AND ")}`;
    const suyos = `WITH suyos AS (
      SELECT asg.conductor, count(*) AS total, count(*) FILTER (WHERE k.figura) AS pendientes, coalesce(sum(k.valor_pagar) FILTER (WHERE k.figura), 0) AS valor,
             to_char(max(k.fecha_comparendo), 'YYYY-MM-DD') AS ultimo, count(*) FILTER (WHERE k.electronico IS TRUE) AS camara,
             (array_agg(k.codigo_infraccion ORDER BY k.codigo_infraccion) FILTER (WHERE k.codigo_infraccion IS NOT NULL)) AS codigos
      FROM cartera k ${CONDUCTOR_DE} WHERE k.empresa_id = $1 AND asg.conductor IS NOT NULL GROUP BY asg.conductor)`;
    const [total, filas] = await Promise.all([
      db().query<{ n: string }>(`${suyos} SELECT count(*) AS n ${base}`, params),
      db().query<{ codigo: string; categoria: string | null; vence: string | null; total: string | null; pendientes: string | null; valor: string | null; ultimo: string | null; camara: string | null; codigos: string[] | null; placas: string[] | null; estado: string; tieneTenedor: boolean }>(
        `${suyos}
         SELECT c.codigo, c.categoria, to_char(c.licencia_vence, 'YYYY-MM-DD') AS vence, s.total, s.pendientes, s.valor, s.ultimo, s.camara, s.codigos, (c.tenedor_doc IS NOT NULL) AS "tieneTenedor",
                (SELECT array_agg(DISTINCT a.placa ORDER BY a.placa) FROM asignaciones a WHERE a.empresa_id = c.empresa_id AND a.conductor = c.codigo AND a.desde <= ${HOY} AND (a.hasta IS NULL OR a.hasta >= ${HOY})) AS placas,
                CASE WHEN c.licencia_vence IS NULL THEN 'sin_dato' WHEN ${LICENCIA.vencida} THEN 'vencida' WHEN ${LICENCIA.por_vencer} THEN 'por_vencer' ELSE 'vigente' END AS estado
         ${base} ORDER BY coalesce(s.pendientes, 0) DESC, coalesce(s.total, 0) DESC, c.codigo LIMIT ${POR_PAGINA} OFFSET ${(input.pagina - 1) * POR_PAGINA}`,
        params,
      ),
    ]);
    const masFrecuente = (codigos: string[] | null) => {
      if (!codigos?.length) return null;
      const cuenta = new Map<string, number>();
      for (const item of codigos) cuenta.set(item, (cuenta.get(item) ?? 0) + 1);
      return [...cuenta.entries()].sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0]))[0][0];
    };
    return {
      total: Number(total.rows[0].n), porPagina: POR_PAGINA,
      filas: filas.rows.map(row => ({
        codigo: row.codigo, categoria: row.categoria, vence: row.vence, estado: row.estado as "sin_dato" | "vencida" | "por_vencer" | "vigente",
        total: Number(row.total ?? 0), pendientes: Number(row.pendientes ?? 0), valor: Number(row.valor ?? 0), camara: Number(row.camara ?? 0), ultimo: row.ultimo,
        infraccion: masFrecuente(row.codigos), placas: row.placas ?? [], tieneTenedor: row.tieneTenedor,
      })),
    };
  }),

  /** Los comparendos atribuidos a un conductor, para conversar con él o pedirle que asuma los de cámara. */
  comparendos: empresaProcedure.input(z.object({ codigo })).query(async ({ ctx, input }) => {
    const { rows } = await db().query<{ numero: string; placa: string | null; fecha: string | null; codigo: string | null; descripcion: string | null; secretaria: string | null; figura: boolean; electronico: boolean | null; valor: string | null }>(
      `SELECT k.numero, k.placa, to_char(k.fecha_comparendo, 'YYYY-MM-DD') AS fecha, k.codigo_infraccion AS codigo, k.descripcion_infraccion AS descripcion, k.secretaria, k.figura, k.electronico, k.valor_pagar AS valor
       FROM cartera k ${CONDUCTOR_DE} WHERE k.empresa_id = $1 AND asg.conductor = $2 ORDER BY k.figura DESC, k.fecha_comparendo DESC NULLS LAST LIMIT 500`,
      [ctx.empresaId, input.codigo],
    );
    return rows.map(row => ({ ...row, descripcion: oraciones(row.descripcion), valor: row.valor === null ? null : Number(row.valor) }));
  }),

  /** Carga por tandas desde un archivo: asignaciones (placa, conductor, fechas) y, si vienen, licencias. */
  cargar: gestionProcedure.input(z.object({
    asignaciones: z.array(z.object({ placa: z.string().regex(/^[A-Z0-9]{5,7}$/), conductor: codigo, desde: dia, hasta: dia.nullable() }).refine(item => item.hasta === null || item.hasta >= item.desde, "La fecha de fin es anterior al inicio.")).max(2000),
    licencias: z.array(z.object({ conductor: codigo, categoria: z.enum(CATEGORIAS).nullable(), vence: dia.nullable() })).max(2000),
  }).refine(item => item.asignaciones.length + item.licencias.length > 0, "El archivo no trae filas para cargar.")).mutation(async ({ ctx, input }) => {
    const codigos = [...new Set([...input.asignaciones.map(item => item.conductor), ...input.licencias.map(item => item.conductor)])];
    const client = await db().connect();
    try {
      await client.query("BEGIN");
      const nuevos = await client.query("INSERT INTO conductores (empresa_id, codigo) SELECT $1, x FROM unnest($2::text[]) AS x ON CONFLICT DO NOTHING", [ctx.empresaId, codigos]);
      const licencias = await client.query(
        `UPDATE conductores c SET categoria = coalesce(x.categoria, c.categoria), licencia_vence = coalesce(x.vence::date, c.licencia_vence), updated_at = now()
         FROM jsonb_to_recordset($2::jsonb) AS x(conductor text, categoria text, vence text) WHERE c.empresa_id = $1 AND c.codigo = x.conductor`,
        [ctx.empresaId, JSON.stringify(input.licencias)],
      );
      const asignaciones = await client.query(
        `INSERT INTO asignaciones (empresa_id, placa, conductor, desde, hasta)
         SELECT DISTINCT ON (x.placa, x.conductor, x.desde) $1::int, x.placa, x.conductor, x.desde::date, x.hasta::date FROM jsonb_to_recordset($2::jsonb) AS x(placa text, conductor text, desde text, hasta text)
         ON CONFLICT (empresa_id, placa, conductor, desde) DO UPDATE SET hasta = excluded.hasta`,
        [ctx.empresaId, JSON.stringify(input.asignaciones)],
      );
      const result = { conductoresNuevos: nuevos.rowCount ?? 0, licencias: licencias.rowCount ?? 0, asignaciones: asignaciones.rowCount ?? 0 };
      await audit({ actorId: ctx.user.id, action: "conductores.loaded", detail: { empresa: ctx.empresaId, ...result } }, client);
      await client.query("COMMIT");
      return result;
    } catch (error) {
      await client.query("ROLLBACK").catch(() => undefined);
      throw error;
    } finally {
      client.release();
    }
  }),

  /** Quita un conductor con sus asignaciones: sus comparendos quedan sin conductor atribuido. */
  quitar: gestionProcedure.input(z.object({ codigo: z.string().trim().toUpperCase().regex(CODIGO_CONDUCTOR) })).mutation(async ({ ctx, input }) => {
    const { rowCount } = await db().query("DELETE FROM conductores WHERE empresa_id = $1 AND codigo = $2", [ctx.empresaId, input.codigo]);
    if (!rowCount) throw new TRPCError({ code: "NOT_FOUND", message: "Ese conductor ya no está cargado." });
    await audit({ actorId: ctx.user.id, action: "conductores.removed", detail: { empresa: ctx.empresaId, codigo: input.codigo } });
    return { ok: true };
  }),

  /**
   * Guarda (o borra) el tenedor de un conductor para consultar los portales de impuesto que facturan al tenedor. Es
   * dato personal de un tercero (Ley 1581): se cifra en reposo, se minimiza al tipo, el número y el nombre, y cada
   * cambio queda en auditoría. Requiere la instrucción documentada del banco; la plataforma solo provee la capacidad.
   */
  tenedor: gestionProcedure.input(z.object({
    codigo: z.string().trim().toUpperCase().regex(CODIGO_CONDUCTOR),
    tipo: z.enum(TIPOS_DOC, { message: "Elige el tipo de documento del tenedor." }).nullable(),
    // «1.020.304.050» o «1020 304 050» son el mismo número: se quitan los puntos, espacios y guiones antes de validar.
    documento: z.string().transform(value => value.replace(/[.\s-]/g, "")).pipe(z.string().regex(/^[0-9A-Za-z]{3,20}$/, "Escribe el número de documento del tenedor con letras y números, entre 3 y 20.")).nullable(),
    nombre: z.string().trim().min(3, "Escribe el nombre del tenedor, de al menos 3 letras.").max(120, "El nombre del tenedor puede tener máximo 120 caracteres.").nullable(),
  }).refine(v => (v.tipo === null && v.documento === null) || (v.tipo !== null && v.documento !== null && v.nombre !== null), "Para guardar un tenedor, indica tipo, documento y nombre; para borrarlo, deja los tres vacíos."))
    .mutation(async ({ ctx, input }) => {
      if (input.tipo !== null && !cifradoConfigurado()) throw new TRPCError({ code: "PRECONDITION_FAILED", message: "No fue posible guardar los datos del tenedor en este momento. Intenta más tarde." });
      const existe = await db().query("SELECT 1 FROM conductores WHERE empresa_id = $1 AND codigo = $2", [ctx.empresaId, input.codigo]);
      if (!existe.rowCount) throw new TRPCError({ code: "NOT_FOUND", message: "Ese conductor no está cargado." });
      if (input.tipo === null) {
        await db().query("UPDATE conductores SET tenedor_tipo = NULL, tenedor_doc = NULL, tenedor_nombre = NULL, tenedor_at = NULL, tenedor_por = NULL WHERE empresa_id = $1 AND codigo = $2", [ctx.empresaId, input.codigo]);
        await audit({ actorId: ctx.user.id, action: "conductores.tenedor_cleared", detail: { empresa: ctx.empresaId, codigo: input.codigo } });
        return { ok: true, tenedor: null };
      }
      await db().query(
        "UPDATE conductores SET tenedor_tipo = $3, tenedor_doc = $4, tenedor_nombre = $5, tenedor_at = now(), tenedor_por = $6 WHERE empresa_id = $1 AND codigo = $2",
        [ctx.empresaId, input.codigo, input.tipo, cifrar(input.documento!), cifrar(input.nombre!), ctx.user.id],
      );
      // La auditoría registra que se guardó un tenedor, nunca el documento ni el nombre.
      await audit({ actorId: ctx.user.id, action: "conductores.tenedor_set", detail: { empresa: ctx.empresaId, codigo: input.codigo, tipo: input.tipo } });
      return { ok: true, tenedor: { tipo: input.tipo, documento: enmascarar(input.documento!) } };
    }),
});
