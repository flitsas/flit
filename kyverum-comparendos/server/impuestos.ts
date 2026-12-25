/**
 * Impuesto vehicular por vehículo. Se le paga al departamento de matrícula (que la verificación nocturna ya guarda en
 * `vehiculos.departamento_matricula`); los vehículos de servicio público no son sujetos del impuesto departamental.
 * Las vigencias entran por la actualización automática (server/impuestos/consultar.ts) o por el archivo que carga la
 * empresa. No se guarda ningún dato del propietario. Nada de lo que se responde aquí dice cómo se obtuvo el dato.
 */
import { TRPCError } from "@trpc/server";
import { z } from "zod";
import { ESTADOS_IMPUESTO, type EstadoImpuesto } from "@shared/impuestos";
import { esDiaReal } from "@shared/fechas";
import { attempt } from "./auth/throttle";
import { audit, db } from "./db";
import { ConsultaNoDisponible, consultarImpuesto } from "./impuestos/consultar";
import { tieneConector } from "./impuestos/portales";
import { empresaProcedure, gestionProcedure, router } from "./trpc";

const num = (value: string | number | null | undefined) => Number(value ?? 0);
const POR_PAGINA = 50;
// Sin servicio conocido (p. ej. cargado por archivo antes de verificarlo) el vehículo cuenta como particular: con NULL,
// «NOT público» daría nulo y lo dejaría fuera de todas las cifras y filtros.
const PUBLICO = "coalesce(v.servicio ILIKE 'públic%' OR v.servicio ILIKE 'public%', false)";
const dia = z.string().refine(value => esDiaReal(value, "1990-01-01", "2100-12-31"), "La fecha no es válida.");

/** Agregados por vehículo: saldo, vigencias con deuda, cobro coactivo, último pago y último avalúo. */
const AGREGADOS = `
  LEFT JOIN LATERAL (SELECT coalesce(sum(i.valor) FILTER (WHERE i.estado <> 'al_dia'), 0) AS deuda,
                            count(*) FILTER (WHERE i.estado <> 'al_dia') AS pendientes,
                            coalesce(bool_or(i.estado = 'en_cobro'), false) AS coactivo,
                            count(*) AS vigencias
                     FROM impuestos i WHERE i.empresa_id = v.empresa_id AND i.placa = v.placa) a ON true
  LEFT JOIN LATERAL (SELECT i.vigencia, i.fecha_pago, i.valor_pagado FROM impuestos i
                     WHERE i.empresa_id = v.empresa_id AND i.placa = v.placa AND (i.fecha_pago IS NOT NULL OR i.valor_pagado IS NOT NULL)
                     ORDER BY i.vigencia DESC LIMIT 1) p ON true
  LEFT JOIN LATERAL (SELECT i.avaluo FROM impuestos i WHERE i.empresa_id = v.empresa_id AND i.placa = v.placa AND i.avaluo IS NOT NULL
                     ORDER BY i.vigencia DESC LIMIT 1) av ON true`;
const VER = ["todos", "deben", "coactivo", "al_dia", "sin_info", "publicos"] as const;
const FILTRO: Record<(typeof VER)[number], string> = {
  todos: "true",
  deben: `NOT ${PUBLICO} AND a.pendientes > 0`,
  coactivo: `NOT ${PUBLICO} AND a.coactivo`,
  al_dia: `NOT ${PUBLICO} AND a.vigencias > 0 AND a.pendientes = 0`,
  sin_info: `NOT ${PUBLICO} AND a.vigencias = 0`,
  publicos: PUBLICO,
};
const anioBogota = () => Number(new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota", year: "numeric" }).format(new Date()));

/** Vehículos que entran en el impuesto: con departamento de matrícula conocido o con vigencias cargadas por archivo. */
const CON_IMPUESTO = "(v.departamento_matricula IS NOT NULL OR EXISTS (SELECT 1 FROM impuestos i0 WHERE i0.empresa_id = v.empresa_id AND i0.placa = v.placa))";

export const impuestosRouter = router({
  /** Cifras del impuesto de la flota (o de un departamento) y los departamentos donde está matriculada. */
  resumen: empresaProcedure.input(z.object({ departamento: z.string().trim().max(60).default("") }).default({ departamento: "" })).query(async ({ ctx, input }) => {
    const anio = anioBogota();
    const params: unknown[] = [ctx.empresaId, anio];
    const depto = input.departamento ? (params.push(input.departamento), ` AND v.departamento_matricula = $${params.length}`) : "";
    const [cifras, departamentos] = await Promise.all([
      db().query<Record<string, string | null>>(
        `SELECT count(*) FILTER (WHERE NOT ${PUBLICO}) AS particulares,
                count(*) FILTER (WHERE ${PUBLICO}) AS publicos,
                count(*) FILTER (WHERE ${FILTRO.deben}) AS deben,
                coalesce(sum(a.deuda) FILTER (WHERE ${FILTRO.deben}), 0) AS deuda,
                count(*) FILTER (WHERE ${FILTRO.deben} AND a.deuda = 0) AS "debenSinValor",
                count(*) FILTER (WHERE ${FILTRO.coactivo}) AS coactivo,
                count(*) FILTER (WHERE ${FILTRO.al_dia}) AS "alDia",
                count(*) FILTER (WHERE ${FILTRO.sin_info}) AS "sinInfo",
                (SELECT coalesce(sum(i.valor_pagado), 0) FROM impuestos i JOIN vehiculos v ON v.empresa_id = i.empresa_id AND v.placa = i.placa
                  WHERE i.empresa_id = $1 AND i.vigencia = $2${depto}) AS "pagadoAnio",
                (SELECT count(DISTINCT i.placa) FROM impuestos i JOIN vehiculos v ON v.empresa_id = i.empresa_id AND v.placa = i.placa
                  WHERE i.empresa_id = $1 AND i.vigencia = $2 AND i.valor_pagado IS NOT NULL${depto}) AS "pagaronAnio"
         FROM vehiculos v ${AGREGADOS}
         WHERE v.empresa_id = $1 AND ${CON_IMPUESTO}${depto}`,
        params,
      ),
      db().query<{ departamento: string; vehiculos: string; particulares: string }>(
        `SELECT v.departamento_matricula AS departamento, count(*) AS vehiculos, count(*) FILTER (WHERE NOT ${PUBLICO}) AS particulares
         FROM vehiculos v WHERE v.empresa_id = $1 AND v.departamento_matricula IS NOT NULL GROUP BY 1 ORDER BY 2 DESC, 1`,
        [ctx.empresaId],
      ),
    ]);
    const c = cifras.rows[0];
    return {
      anio,
      particulares: num(c.particulares), publicos: num(c.publicos),
      deben: num(c.deben), deuda: num(c.deuda), debenSinValor: num(c.debenSinValor), coactivo: num(c.coactivo),
      alDia: num(c.alDia), sinInfo: num(c.sinInfo), pagadoAnio: num(c.pagadoAnio), pagaronAnio: num(c.pagaronAnio),
      departamentos: departamentos.rows.map(row => ({ departamento: row.departamento, vehiculos: num(row.vehiculos), particulares: num(row.particulares) })),
    };
  }),

  /** Vehículos con su impuesto: primero los que están en cobro coactivo o deben, después los al día; los públicos al final. */
  lista: empresaProcedure.input(z.object({
    q: z.string().trim().max(20).default(""),
    ver: z.enum(VER).default("todos"),
    departamento: z.string().trim().max(60).default(""),
    pagina: z.number().int().min(1).max(100_000).default(1),
  })).query(async ({ ctx, input }) => {
    const params: unknown[] = [ctx.empresaId];
    const where = ["v.empresa_id = $1", CON_IMPUESTO, FILTRO[input.ver]];
    if (input.q) { params.push(`%${input.q.toUpperCase().replace(/[\\%_]/g, "\\$&")}%`); where.push(`v.placa LIKE $${params.length}`); }
    if (input.departamento) { params.push(input.departamento); where.push(`v.departamento_matricula = $${params.length}`); }
    const base = `FROM vehiculos v ${AGREGADOS} WHERE ${where.join(" AND ")}`;
    const [total, filas] = await Promise.all([
      db().query<{ n: string }>(`SELECT count(*) AS n ${base}`, params),
      db().query<{ placa: string; departamento: string; publico: boolean; deuda: string; pendientes: string; coactivo: boolean; vigencias: string; pagoVigencia: number | null; pagoFecha: string | null; pagoValor: string | null; avaluo: string | null; resultado: string | null; consultado: Date | null }>(
        `SELECT v.placa, v.departamento_matricula AS departamento, ${PUBLICO} AS publico, a.deuda, a.pendientes, a.coactivo, a.vigencias,
                p.vigencia AS "pagoVigencia", to_char(p.fecha_pago, 'YYYY-MM-DD') AS "pagoFecha", p.valor_pagado AS "pagoValor", av.avaluo,
                v.impuesto_resultado AS resultado, v.impuesto_at AS consultado
         ${base}
         ORDER BY ${PUBLICO}, a.coactivo DESC, a.pendientes > 0 DESC, a.deuda DESC, a.vigencias > 0 DESC, v.placa
         LIMIT ${POR_PAGINA} OFFSET ${(input.pagina - 1) * POR_PAGINA}`,
        params,
      ),
    ]);
    return {
      total: num(total.rows[0].n), porPagina: POR_PAGINA,
      filas: filas.rows.map(row => ({
        placa: row.placa, departamento: row.departamento, publico: row.publico,
        deuda: num(row.deuda), pendientes: num(row.pendientes), coactivo: row.coactivo, vigencias: num(row.vigencias),
        ultimoPago: row.pagoVigencia === null ? null : { vigencia: row.pagoVigencia, fecha: row.pagoFecha, valor: row.pagoValor === null ? null : num(row.pagoValor) },
        avaluo: row.avaluo === null ? null : num(row.avaluo),
        sinRegistro: row.resultado === "sin_registro", fallo: row.resultado === "error",
        actualizado: row.consultado ? row.consultado.toISOString() : null,
        actualizable: !row.publico && tieneConector(row.departamento),
      })),
    };
  }),

  /** Todas las vigencias de una placa, de la más reciente a la más antigua, con su pago y avalúo. */
  vigencias: empresaProcedure.input(z.object({ placa: z.string().trim().toUpperCase().regex(/^[A-Z0-9]{5,7}$/) })).query(async ({ ctx, input }) => {
    const { rows } = await db().query<{ vigencia: number; valor: string | null; estado: string; vence: string | null; fechaPago: string | null; valorPagado: string | null; avaluo: string | null; formulario: string | null; proceso: string | null }>(
      `SELECT vigencia, valor, estado, to_char(vence, 'YYYY-MM-DD') AS vence, to_char(fecha_pago, 'YYYY-MM-DD') AS "fechaPago", valor_pagado AS "valorPagado",
              avaluo, formulario, proceso
       FROM impuestos WHERE empresa_id = $1 AND placa = $2 ORDER BY vigencia DESC`,
      [ctx.empresaId, input.placa],
    );
    const n = (v: string | null) => (v === null ? null : num(v));
    return rows.map(row => ({ vigencia: row.vigencia, saldo: n(row.valor), estado: row.estado as EstadoImpuesto, vence: row.vence, fechaPago: row.fechaPago, valorPagado: n(row.valorPagado), avaluo: n(row.avaluo), formulario: row.formulario, proceso: row.proceso }));
  }),

  /** Carga por tandas las vigencias del impuesto desde un archivo de la empresa. Sirve para cualquier departamento. */
  cargar: gestionProcedure.input(z.object({
    filas: z.array(z.object({
      placa: z.string().regex(/^[A-Z0-9]{5,7}$/), vigencia: z.number().int().min(1990).max(2100),
      valor: z.number().min(0).max(1e10).nullable(), estado: z.enum(ESTADOS_IMPUESTO), vence: dia.nullable(),
    })).min(1).max(2000),
  })).mutation(async ({ ctx, input }) => {
    // Solo placas de la flota de la empresa, para no crear impuestos de vehículos ajenos.
    const placas = [...new Set(input.filas.map(item => item.placa))];
    const { rows: suyas } = await db().query<{ placa: string; departamento: string | null }>(
      "SELECT placa, departamento_matricula AS departamento FROM vehiculos WHERE empresa_id = $1 AND placa = ANY($2)", [ctx.empresaId, placas],
    );
    const mapa = new Map(suyas.map(row => [row.placa, row.departamento]));
    const validas = input.filas.filter(item => mapa.has(item.placa)).map(item => ({ ...item, departamento: mapa.get(item.placa) ?? null }));
    if (validas.length === 0) throw new TRPCError({ code: "BAD_REQUEST", message: "Ninguna placa del archivo está en la flota de la empresa." });
    const { rowCount } = await db().query(
      `INSERT INTO impuestos (empresa_id, placa, vigencia, departamento, valor, estado, vence, fuente)
       SELECT $1, x.placa, x.vigencia, x.departamento, x.valor, x.estado, x.vence::date, 'archivo'
       FROM jsonb_to_recordset($2::jsonb) AS x(placa text, vigencia int, departamento text, valor numeric, estado text, vence text)
       ON CONFLICT (empresa_id, placa, vigencia) DO UPDATE SET valor = excluded.valor, estado = excluded.estado, vence = excluded.vence, departamento = coalesce(excluded.departamento, impuestos.departamento), fuente = 'archivo', consultado_at = now()`,
      [ctx.empresaId, JSON.stringify(validas)],
    );
    await db().query("UPDATE vehiculos SET impuesto_at = now(), impuesto_resultado = 'archivo' WHERE empresa_id = $1 AND placa = ANY($2)", [ctx.empresaId, [...mapa.keys()]]);
    const result = { recibidas: input.filas.length, cargadas: rowCount ?? 0, ajenas: input.filas.length - validas.length };
    await audit({ actorId: ctx.user.id, action: "impuestos.loaded", detail: { empresa: ctx.empresaId, ...result } });
    return result;
  }),

  /** Actualiza el impuesto de una placa (donde hay actualización automática) y guarda sus vigencias. */
  consultar: gestionProcedure.input(z.object({ placa: z.string().trim().toUpperCase().regex(/^[A-Z0-9]{5,7}$/) })).mutation(async ({ ctx, input }) => {
    // Algunas actualizaciones tienen costo: se limita por empresa y por placa para no dispararlas en ráfaga.
    if (!(attempt(`impuesto-emp:${ctx.empresaId}`, 60) && attempt(`impuesto-placa:${input.placa}`, 3, Date.now(), 10 * 60_000))) {
      throw new TRPCError({ code: "TOO_MANY_REQUESTS", message: "Demasiadas actualizaciones seguidas. Intenta de nuevo en unos minutos." });
    }
    try {
      return await consultarImpuesto(ctx.empresaId, input.placa, ctx.user.id);
    } catch (error) {
      if (!(error instanceof ConsultaNoDisponible)) throw error;
      const code = ({ no_existe: "NOT_FOUND", publico: "BAD_REQUEST", sin_conector: "BAD_REQUEST", precondicion: "PRECONDITION_FAILED", portal: "BAD_GATEWAY" } as const)[error.motivo];
      throw new TRPCError({ code, message: error.message });
    }
  }),
});
