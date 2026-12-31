import { TRPCError } from "@trpc/server";
import { z } from "zod";
import { ESTADOS } from "@shared/estados";
import { oraciones } from "@shared/textos";
import { attempt } from "./auth/throttle";
import { db } from "./db";
import { EXITO, MOTIVO_POR_CONFIRMAR, POR_CONFIRMAR, type MotivoPorConfirmar } from "./exito";
import { consultarConfirmada, registrarConsulta } from "./registro";
import { SimitError } from "./simit";
import { empresaProcedure, gestionProcedure, router } from "./trpc";

const PAGE = 10;
const iso = (value: Date | null) => (value ? value.toISOString() : null);
const num = (value: string | number | null) => Number(value ?? 0);
const money = (value: string | null) => (value === null ? null : Number(value));

type Pair = { clave: string; total: string };

async function pairs(sql: string): Promise<{ clave: string; total: number }[]> {
  const { rows } = await db().query<Pair>(sql);
  return rows.map(row => ({ clave: row.clave, total: num(row.total) }));
}

/** PostgreSQL no admite el carácter nulo en un texto: se rechaza como entrada inválida en vez de fallar adentro. */
const sinNulo = (value: string) => !value.includes("\u0000");
/**
 * Alcance de la empresa: todas las consultas leen los comparendos a través de esta subconsulta, así ninguna puede
 * traer datos de otra empresa. El identificador es un entero ya validado por el servidor, no un texto del usuario.
 */
function alcance(empresaId: number): string {
  if (!Number.isInteger(empresaId) || empresaId <= 0) throw new Error("empresa inválida");
  return `(SELECT * FROM comparendos WHERE empresa_id = ${empresaId})`;
}

const EN_PROCESO = "('vigente', 'acuerdo_pago', 'en_cobro')";
/** Pago del comparendo para Pagos: «SI» si la fuente lo registra o si la empresa lo pagó (registro propio o curso aplicado),
 *  la misma regla que usan el Tablero y el seguimiento para contar los pagados. */
const PAGO = (a: string) => `(CASE WHEN pago_conocido(${a}.empresa_id, ${a}.numero) THEN 'SI' ELSE ${a}.pago_abierto END)`;

/** Filtros de la lista de seguimiento; la descarga en Excel usa los mismos para que baje lo que se ve. */
export const filtrosSeguimiento = z.object({
        q: z.string().trim().max(40).refine(sinNulo).default(""),
        secretaria: z.string().max(80).refine(sinNulo).default(""),
        codigo: z.string().max(10).refine(sinNulo).default(""),
        estado: z.enum(ESTADOS).or(z.literal("en_proceso")).or(z.literal("por_confirmar")).or(z.literal("")).default(""),
        mes: z.string().regex(/^\d{4}-(0[1-9]|1[0-2])$/).or(z.literal("")).default(""),
        edad: z.string().regex(/^[0-5]$/).or(z.literal("")).default(""),
        envios: z.string().regex(/^[1-9]$/).or(z.literal("")).default(""),
        pago: z.enum(["SI", "NO", "SIN"]).or(z.literal("")).default(""),
        pagina: z.number().int().min(1).max(1_000_000).default(1),
      });
export function condicionesSeguimiento(input: z.infer<typeof filtrosSeguimiento>): { where: string[]; params: unknown[] } {
  const where: string[] = [];
  const params: unknown[] = [];
  const add = (clause: string, value: unknown) => { params.push(value); where.push(clause.replace("?", `$${params.length}`)); };
  if (input.q) {
    // Búsqueda por número de comparendo, placa o código del derecho de petición; los comodines se tratan como texto.
    params.push(`%${input.q.replace(/[\\%_]/g, "\\$&").toUpperCase()}%`);
    where.push(`(upper(c.numero) LIKE $${params.length} OR c.placa LIKE $${params.length} OR upper(d.codigo) LIKE $${params.length})`);
  }
  if (input.secretaria) add("c.secretaria = ?", input.secretaria);
  if (input.codigo) add("c.codigo_infraccion = ?", input.codigo);
  // «En proceso» agrupa lo vigente, en acuerdo de pago y en cobro coactivo, igual que la cifra del tablero.
  if (input.estado === "en_proceso") where.push(`c.estado IN ${EN_PROCESO}`);
  // «Exitoso» es solo el éxito confirmado; los que dejaron de figurar sin confirmar tienen su propio filtro.
  else if (input.estado === "retirado") where.push(EXITO("c"));
  else if (input.estado === "por_confirmar") where.push(POR_CONFIRMAR("c"));
  else if (input.estado) add("c.estado = ?", input.estado);
  if (input.mes) add("to_char(d.fecha_envio_inicial AT TIME ZONE 'America/Bogota', 'YYYY-MM') = ?", input.mes);
  if (input.edad) add("least(extract(year FROM age(d.fecha_envio_inicial, c.fecha_infraccion))::int, 5) = ?", Number(input.edad));
  if (input.envios) add("(SELECT count(*) FROM envios e WHERE e.comparendo_id = c.id) = ?", Number(input.envios));
  if (input.pago === "SIN") where.push(`${PAGO("c")} IS NULL`);
  else if (input.pago) add(`${PAGO("c")} = ?`, input.pago);
  return { where, params };
}

export const seguimientoRouter = router({
  /** Cifras y series del tablero. Todo sale de la base; no hay valores fijos en la página. */
  resumen: empresaProcedure.query(async ({ ctx }) => {
    const C = alcance(ctx.empresaId);
    const totals = await db().query<Record<string, string | Date | null>>(`
      SELECT (SELECT count(*) FROM ${C} cc) AS comparendos,
             (SELECT count(DISTINCT derecho_id) FROM ${C} cc) AS derechos,
             (SELECT count(*) FROM envios e JOIN ${C} k ON k.id = e.comparendo_id) AS envios,
             (SELECT count(DISTINCT secretaria) FROM ${C} cc) AS secretarias,
             (SELECT count(DISTINCT placa) FROM ${C} cc) AS placas,
             (SELECT count(*) FROM ${C} cc WHERE estado <> 'sin_consultar') AS consultados,
             (SELECT count(*) FROM ${C} cc WHERE ${EXITO("cc")}) AS exitosos,
             (SELECT count(*) FROM ${C} cc WHERE ${POR_CONFIRMAR("cc")}) AS "porConfirmar",
             (SELECT count(*) FROM ${C} cc WHERE ${POR_CONFIRMAR("cc")} AND cc.pago_abierto IS NULL) AS "porConfirmarSinPago",
             (SELECT count(*) FROM ${C} cc WHERE estado IN ${EN_PROCESO}) AS "enProceso",
             (SELECT count(*) FROM ${C} cc WHERE estado = 'pagado') AS pagados,
             (SELECT count(*) FROM ${C} cc WHERE ${EXITO("cc")} AND pago_abierto = 'NO') AS "exitososSinPago",
             (SELECT max(pago_abierto_corte) FROM ${C} cc) AS "cortePagos",
             (SELECT count(*) FROM ${C} cc WHERE fecha_notificacion IS NULL) AS "sinNotificacion",
             (SELECT min(d.fecha_envio_inicial) FROM derechos_peticion d JOIN ${C} k ON k.derecho_id = d.id) AS "primerEnvio",
             (SELECT max(e.fecha_envio) FROM envios e JOIN ${C} k ON k.id = e.comparendo_id) AS "ultimoEnvio",
             (SELECT max(consultado_at) FROM ${C} cc) AS "ultimaConsulta",
             (SELECT max(importado_at) FROM importaciones) AS "ultimaCarga",
             (SELECT coalesce(sum(valor), 0) FROM ${C} cc WHERE estado IN ${EN_PROCESO}) AS "valorEnProceso",
             (SELECT coalesce(sum(v.ahorro), 0) FROM comparendos_valor v JOIN ${C} k ON k.id = v.id) AS ahorro,
             (SELECT coalesce(sum(v.ahorro_por_confirmar), 0) FROM comparendos_valor v JOIN ${C} k ON k.id = v.id) AS "ahorroPorConfirmar",
             (SELECT count(*) FROM ${C} c JOIN comparendos_valor v ON v.id = c.id WHERE v.exito_confirmado AND v.ahorro IS NULL) AS "exitososSinValor",
             (SELECT coalesce(sum(v.valor_referencia), 0) FROM comparendos_valor v JOIN ${C} k ON k.id = v.id) AS "valorTotal",
             (SELECT round(avg(extract(epoch FROM (c.estado_desde - d.fecha_envio_inicial)) / 86400))
                FROM ${C} c JOIN derechos_peticion d ON d.id = c.derecho_id WHERE ${EXITO("c")}) AS "diasPromedio"`);
    const t = totals.rows[0];
    // Corrida de consulta en curso (si la hay) para mostrar el avance en vivo.
    const run = await db().query<{ placas: number; errores: number; inicio: Date }>(
      "SELECT placas, errores, inicio FROM corridas WHERE fin IS NULL AND inicio > now() - interval '8 hours' ORDER BY id DESC LIMIT 1",
    );
    const [porEstado, porCodigo, porMes, porEdad, porEnvios, mapa, ultimas] = await Promise.all([
      pairs(`SELECT estado AS clave, count(*) AS total FROM ${C} cc GROUP BY 1 ORDER BY 2 DESC`),
      db().query<{ clave: string; descripcion: string | null; total: string; exitosos: string }>(
        `SELECT g.clave, coalesce(g.descripcion, (SELECT max(k.descripcion_infraccion) FROM cartera k WHERE k.codigo_infraccion = g.clave AND k.descripcion_infraccion !~* '^\\s*infracci.n\\s+[a-z]?[0-9]+\\s*$')) AS descripcion, g.total, g.exitosos
         FROM (SELECT codigo_infraccion AS clave, min(CASE WHEN descripcion_infraccion ~* '^\\s*infracci.n\\s+[a-z]?[0-9]+\\s*$' THEN NULL ELSE nullif(trim(descripcion_infraccion), '') END) AS descripcion, count(*) AS total,
                      count(*) FILTER (WHERE ${EXITO("cc")}) AS exitosos
               FROM ${C} cc GROUP BY 1) g
         ORDER BY g.total DESC, 1`,
      ),
      // Mes (hora de Bogotá) del primer envío del derecho de petición, con cuántos de ese mes ya son exitosos.
      db().query<{ clave: string; total: string; exitosos: string }>(
        `SELECT to_char(d.fecha_envio_inicial AT TIME ZONE 'America/Bogota', 'YYYY-MM') AS clave, count(*) AS total,
                count(*) FILTER (WHERE ${EXITO("c")}) AS exitosos
         FROM ${C} c JOIN derechos_peticion d ON d.id = c.derecho_id GROUP BY 1 ORDER BY 1`,
      ),
      // Años cumplidos entre la infracción y el primer envío del derecho de petición.
      pairs(`SELECT least(extract(year FROM age(d.fecha_envio_inicial, c.fecha_infraccion))::int, 5)::text AS clave, count(*) AS total
             FROM ${C} c JOIN derechos_peticion d ON d.id = c.derecho_id GROUP BY 1 ORDER BY 1`),
      pairs(`SELECT n::text AS clave, count(*) AS total FROM (SELECT count(*) AS n FROM envios e JOIN ${C} k ON k.id = e.comparendo_id GROUP BY e.comparendo_id) e GROUP BY 1 ORDER BY 1`),
      db().query<{ clave: string; total: string; exitosos: string; proceso: string; ahorro: string; valor: string }>(
        `SELECT c.secretaria AS clave, count(*) AS total, count(*) FILTER (WHERE v.exito_confirmado) AS exitosos,
                count(*) FILTER (WHERE c.estado IN ${EN_PROCESO}) AS proceso, coalesce(sum(v.ahorro), 0) AS ahorro,
                coalesce(sum(c.valor) FILTER (WHERE c.estado IN ${EN_PROCESO}), 0) AS valor
         FROM ${C} c JOIN comparendos_valor v ON v.id = c.id GROUP BY 1 ORDER BY 2 DESC, 1`,
      ),
      db().query<{ id: number; numero: string; placa: string; secretaria: string; estado: string; confirmado: boolean; fecha: Date }>(
        `SELECT id, numero, placa, secretaria, estado, ${EXITO("cc")} AS confirmado, consultado_at AS fecha FROM ${C} cc
         WHERE consultado_at IS NOT NULL ORDER BY consultado_at DESC, id DESC LIMIT 12`,
      ),
    ]);
    return {
      comparendos: num(t.comparendos as string),
      derechos: num(t.derechos as string),
      envios: num(t.envios as string),
      secretarias: num(t.secretarias as string),
      placas: num(t.placas as string),
      consultados: num(t.consultados as string),
      exitosos: num(t.exitosos as string),
      porConfirmar: num(t.porConfirmar as string),
      porConfirmarSinPago: num(t.porConfirmarSinPago as string),
      enProceso: num(t.enProceso as string),
      pagados: num(t.pagados as string),
      exitososSinPago: num(t.exitososSinPago as string),
      cortePagos: iso(t.cortePagos as Date | null),
      sinNotificacion: num(t.sinNotificacion as string),
      primerEnvio: iso(t.primerEnvio as Date | null),
      ultimoEnvio: iso(t.ultimoEnvio as Date | null),
      ultimaConsulta: iso(t.ultimaConsulta as Date | null),
      ultimaCarga: iso(t.ultimaCarga as Date | null),
      valorEnProceso: num(t.valorEnProceso as string),
      ahorro: num(t.ahorro as string),
      ahorroPorConfirmar: num(t.ahorroPorConfirmar as string),
      exitososSinValor: num(t.exitososSinValor as string),
      valorTotal: num(t.valorTotal as string),
      diasPromedio: t.diasPromedio === null ? null : num(t.diasPromedio as string),
      corrida: run.rows[0] ? { placas: run.rows[0].placas, errores: run.rows[0].errores, inicio: iso(run.rows[0].inicio)! } : null,
      porEstado,
      porCodigo: porCodigo.rows.map(row => ({ clave: row.clave, descripcion: oraciones(row.descripcion), total: num(row.total), exitosos: num(row.exitosos) })),
      porMes: porMes.rows.map(row => ({ clave: row.clave, total: num(row.total), exitosos: num(row.exitosos) })),
      porEdad,
      porEnvios,
      mapa: mapa.rows.map(row => ({ clave: row.clave, total: num(row.total), exitosos: num(row.exitosos), proceso: num(row.proceso), ahorro: num(row.ahorro), valor: num(row.valor) })),
      ultimas: ultimas.rows.map(row => ({ ...row, fecha: iso(row.fecha)! })),
    };
  }),

  /** Verificación de pago: cuántos comparendos registra la fuente como pagados, no pagados o sin dato. */
  pagos: empresaProcedure.query(async ({ ctx }) => {
    const C = alcance(ctx.empresaId);
    const { rows } = await db().query<{ pago: string; estado: string; total: string; valor: string }>(
      `SELECT coalesce(${PAGO("cc")}, 'SIN') AS pago, estado, count(*) AS total, coalesce(sum(pago_abierto_valor), 0) AS valor
       FROM ${C} cc GROUP BY 1, 2`,
    );
    const corte = await db().query<{ corte: Date | null; revisado: Date | null }>(`SELECT max(pago_abierto_corte) AS corte, max(pago_abierto_at) AS revisado FROM ${C} cc`);
    return {
      corte: iso(corte.rows[0].corte),
      revisado: iso(corte.rows[0].revisado),
      grupos: rows.map(row => ({ pago: row.pago as "SI" | "NO" | "SIN", estado: row.estado, total: num(row.total), valor: num(row.valor) })),
    };
  }),

  filtros: empresaProcedure.query(async ({ ctx }) => {
    const C = alcance(ctx.empresaId);
    const [secretarias, codigos] = await Promise.all([
      db().query<{ v: string }>(`SELECT DISTINCT secretaria AS v FROM ${C} cc ORDER BY 1`),
      db().query<{ v: string }>(`SELECT DISTINCT codigo_infraccion AS v FROM ${C} cc ORDER BY 1`),
    ]);
    return { secretarias: secretarias.rows.map(row => row.v), codigos: codigos.rows.map(row => row.v) };
  }),

  lista: empresaProcedure
    .input(filtrosSeguimiento)
    .query(async ({ ctx, input }) => {
      const C = alcance(ctx.empresaId);
      const { where, params } = condicionesSeguimiento(input);
      const filter = where.length ? `WHERE ${where.join(" AND ")}` : "";
      const from = `FROM ${C} c JOIN derechos_peticion d ON d.id = c.derecho_id JOIN comparendos_valor v ON v.id = c.id`;
      const total = await db().query<{ n: string; ahorro: string }>(`SELECT count(*) AS n, coalesce(sum(v.ahorro), 0) AS ahorro ${from} ${filter}`, params);
      const { rows } = await db().query<{
        id: number; numero: string; placa: string; secretaria: string; codigo: string; estado: string;
        fechaInfraccion: Date; primerEnvio: Date; ultimoEnvio: Date | null; envios: string; derecho: string;
        valor: string | null; valorReferencia: string | null; ahorro: string | null; estadoDesde: Date | null; pago: string | null; pagoValor: string | null;
        confirmado: boolean; ahorroPorConfirmar: string | null;
      }>(
        `SELECT c.id, c.numero, c.placa, c.secretaria, c.codigo_infraccion AS codigo, c.estado, c.fecha_infraccion AS "fechaInfraccion",
                d.fecha_envio_inicial AS "primerEnvio", d.codigo AS derecho, c.valor, v.valor_referencia AS "valorReferencia", v.ahorro,
                c.estado_desde AS "estadoDesde", ${PAGO("c")} AS pago, c.pago_abierto_valor AS "pagoValor",
                v.exito_confirmado AS confirmado, v.ahorro_por_confirmar AS "ahorroPorConfirmar",
                (SELECT max(fecha_envio) FROM envios e WHERE e.comparendo_id = c.id) AS "ultimoEnvio",
                (SELECT count(*) FROM envios e WHERE e.comparendo_id = c.id) AS envios
         ${from} ${filter} ORDER BY v.exito_confirmado DESC, (c.estado = 'retirado') DESC, d.fecha_envio_inicial DESC, c.numero
         LIMIT ${PAGE} OFFSET $${params.length + 1}`,
        [...params, (input.pagina - 1) * PAGE],
      );
      return {
        total: num(total.rows[0].n),
        ahorro: num(total.rows[0].ahorro),
        porPagina: PAGE,
        filas: rows.map(row => ({
          ...row,
          envios: num(row.envios),
          valor: money(row.valor),
          valorReferencia: money(row.valorReferencia),
          ahorro: money(row.ahorro),
          ahorroPorConfirmar: money(row.ahorroPorConfirmar),
          pagoValor: money(row.pagoValor),
          fechaInfraccion: iso(row.fechaInfraccion)!,
          primerEnvio: iso(row.primerEnvio)!,
          ultimoEnvio: iso(row.ultimoEnvio),
          estadoDesde: iso(row.estadoDesde),
        })),
      };
    }),

  /** Consulta en el momento la placa de un comparendo y deja la evidencia. Tiene tope para no cargar la fuente. */
  consultarAhora: gestionProcedure.input(z.object({ id: z.number().int().positive().max(2_147_483_647) })).mutation(async ({ ctx, input }) => {
    const C = alcance(ctx.empresaId);
    const found = await db().query<{ placa: string }>(`SELECT placa FROM ${C} cc WHERE id = $1`, [input.id]);
    const placa = found.rows[0]?.placa;
    if (!placa) throw new TRPCError({ code: "NOT_FOUND", message: "El comparendo no existe." });
    // La misma placa, una vez por minuto; cada persona, 30 consultas por cuarto de hora; la plataforma, 120.
    if (!attempt(`simit-placa:${placa}`, 1, Date.now(), 60_000)) {
      throw new TRPCError({ code: "TOO_MANY_REQUESTS", message: "Esta placa se acaba de verificar. Espera un minuto e inténtalo de nuevo." });
    }
    if (!(attempt(`simit-user:${ctx.user.id}`, 30) && attempt("simit-global", 120))) {
      throw new TRPCError({ code: "TOO_MANY_REQUESTS", message: "Se alcanzó el tope de verificaciones por ahora. Inténtalo de nuevo en unos minutos." });
    }
    let account;
    try {
      account = await consultarConfirmada(db(), placa);
    } catch (error) {
      console.warn("[simit] consulta al momento falló:", error instanceof SimitError ? error.message : (error as Error).name);
      throw new TRPCError({ code: "BAD_GATEWAY", message: "La verificación no se pudo completar. Inténtalo de nuevo en unos minutos." });
    }
    const client = await db().connect();
    try {
      await client.query("BEGIN");
      await registrarConsulta(client, placa, account, null);
      await client.query("COMMIT");
    } catch (error) {
      await client.query("ROLLBACK").catch(() => undefined);
      throw error;
    } finally {
      client.release();
    }
    const after = await db().query<{ estado: string }>(`SELECT estado FROM ${C} cc WHERE id = $1`, [input.id]);
    return { estado: after.rows[0].estado };
  }),

  detalle: empresaProcedure.input(z.object({ id: z.number().int().positive().max(2_147_483_647) })).query(async ({ ctx, input }) => {
    const C = alcance(ctx.empresaId);
    const found = await db().query<{
      id: number; numero: string; placa: string; secretaria: string; codigo: string; descripcion: string; infractor: string;
      estado: string; estadoDesde: Date | null; fechaInfraccion: Date; fechaNotificacion: string | null;
      derecho: string; primerEnvio: Date; comparendosDelDerecho: string;
      valor: string | null; valorReferencia: string | null; valorEstimado: boolean; ahorro: string | null;
      pago: string | null; pagoCorte: Date | null; confirmado: boolean; ahorroPorConfirmar: string | null; motivoPorConfirmar: MotivoPorConfirmar | null;
      peticion: number | null; canal: string | null; radicado: string | null; respuesta: string | null; sentido: string | null; nota: string | null;
    }>(
      `SELECT c.id, c.numero, c.placa, c.secretaria, c.codigo_infraccion AS codigo, c.descripcion_infraccion AS descripcion, c.infractor,
              c.estado, c.estado_desde AS "estadoDesde", c.fecha_infraccion AS "fechaInfraccion",
              to_char(c.fecha_notificacion, 'YYYY-MM-DD') AS "fechaNotificacion", d.codigo AS derecho,
              d.fecha_envio_inicial AS "primerEnvio", c.valor, v.valor_referencia AS "valorReferencia",
              v.valor_estimado AS "valorEstimado", v.ahorro, c.pago_abierto AS pago, c.pago_abierto_corte AS "pagoCorte",
              v.exito_confirmado AS confirmado, v.ahorro_por_confirmar AS "ahorroPorConfirmar", ${MOTIVO_POR_CONFIRMAR("c")} AS "motivoPorConfirmar",
              (SELECT count(*) FROM ${C} o WHERE o.derecho_id = c.derecho_id) AS "comparendosDelDerecho",
              p.id AS peticion, p.canal, p.radicado, to_char(p.respuesta_at, 'YYYY-MM-DD') AS respuesta, p.respuesta_sentido AS sentido, p.respuesta_nota AS nota
       FROM ${C} c JOIN derechos_peticion d ON d.id = c.derecho_id JOIN comparendos_valor v ON v.id = c.id
       LEFT JOIN peticiones p ON p.id = d.peticion_id AND p.empresa_id = c.empresa_id WHERE c.id = $1`,
      [input.id],
    );
    const row = found.rows[0];
    if (!row) throw new TRPCError({ code: "NOT_FOUND", message: "El comparendo no existe." });
    const [envios, consultas, insistencias] = await Promise.all([
      db().query<{ fecha: Date }>("SELECT fecha_envio AS fecha FROM envios WHERE comparendo_id = $1 ORDER BY 1", [input.id]),
      db().query<{ fuente: string; fecha: Date; estado: string; valor: string | null }>(
        // Si el comparendo se verifica en la consulta de la flota y no por su número, esa es su verificación.
        `SELECT fuente, consultado_at AS fecha, estado, valor FROM consultas WHERE comparendo_id = $1
         UNION ALL
         SELECT 'flota', k.ultima_vez, c.estado, k.valor_pagar FROM comparendos c JOIN cartera k ON k.empresa_id = c.empresa_id AND k.numero = c.numero
         WHERE c.id = $1 AND NOT EXISTS (SELECT 1 FROM consultas q WHERE q.comparendo_id = $1)
         ORDER BY 2`,
        [input.id],
      ),
      row.peticion === null ? Promise.resolve({ rows: [] as { fecha: string; canal: string; radicado: string | null }[] })
        : db().query<{ fecha: string; canal: string; radicado: string | null }>("SELECT to_char(fecha, 'YYYY-MM-DD') AS fecha, canal, radicado FROM peticion_insistencias WHERE peticion_id = $1 ORDER BY fecha", [row.peticion]),
    ]);
    return {
      ...row,
      comparendosDelDerecho: num(row.comparendosDelDerecho),
      valor: money(row.valor),
      valorReferencia: money(row.valorReferencia),
      ahorro: money(row.ahorro),
      ahorroPorConfirmar: money(row.ahorroPorConfirmar),
      pagoCorte: iso(row.pagoCorte),
      estadoDesde: iso(row.estadoDesde),
      fechaInfraccion: iso(row.fechaInfraccion)!,
      primerEnvio: iso(row.primerEnvio)!,
      envios: envios.rows.map(item => iso(item.fecha)!),
      envio: { canal: row.canal, radicado: row.radicado },
      insistencias: insistencias.rows,
      respuesta: row.respuesta ? { fecha: row.respuesta, sentido: row.sentido, nota: row.nota ?? "" } : null,
      consultas: consultas.rows.map(item => ({ fecha: iso(item.fecha)!, estado: item.estado, valor: money(item.valor) })),
    };
  }),
});
