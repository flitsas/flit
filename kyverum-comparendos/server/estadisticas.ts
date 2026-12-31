/**
 * Estadísticas gerenciales de la empresa: cuánto debe y dónde está concentrado, qué vence y cuándo, cómo va la
 * gestión jurídica y qué resultado ha dado. Todo sale de los mismos datos que alimentan las demás pantallas.
 */
import { z } from "zod";
import { ARGUMENTOS } from "@shared/argumentos";
import { TERMINO_PETICION, sumarHabiles } from "@shared/habiles";
import { oraciones } from "@shared/textos";
import { db } from "./db";
import { EXITO, POR_CONFIRMAR } from "./exito";
import { empresaProcedure, plataformaProcedure, router } from "./trpc";

const num = (value: string | number | null | undefined) => Number(value ?? 0);
type Grupo = { clave: string; total: string; valor: string };
const grupos = (rows: Grupo[]) => rows.map(row => ({ clave: row.clave, total: num(row.total), valor: num(row.valor) }));

/** Pendientes de la empresa. */
const K = "FROM cartera k WHERE k.empresa_id = $1 AND k.figura";
/** En cobro coactivo, por número de proceso o por el estado que informa la verificación. */
const EN_COBRO = "(k.nro_coactivo IS NOT NULL OR k.estado_cartera ILIKE '%coactiv%')";
const HOY = "(now() AT TIME ZONE 'America/Bogota')::date";

export const estadisticasRouter = router({
  resumen: empresaProcedure.query(async ({ ctx }) => {
    const id = [ctx.empresaId];
    const q = <T extends Record<string, unknown>>(sql: string, params: unknown[] = id) => db().query<T>(sql, params).then(result => result.rows);
    const [totales, antiguedad, vencimientos, tendencia, placas, concentracion, autoridades, exito, codigos, gestion, argumentos, enviadosMes, sinRespuesta] = await Promise.all([
      q<Record<string, string>>(
        `SELECT count(*) AS pendientes, coalesce(sum(k.valor_pagar), 0) AS valor, count(DISTINCT k.placa) AS placas,
                (SELECT count(*) FROM vehiculos WHERE empresa_id = $1) AS vehiculos,
                count(*) FILTER (WHERE ${EN_COBRO}) AS cobro, coalesce(sum(k.valor_pagar) FILTER (WHERE ${EN_COBRO}), 0) AS "valorCobro",
                count(*) FILTER (WHERE k.electronico) AS camara, count(*) FILTER (WHERE k.electronico IS NOT NULL) AS "conTipo",
                count(*) FILTER (WHERE k.codigo_infraccion IN ('D02', 'C35')) AS evitables, coalesce(sum(k.valor_pagar) FILTER (WHERE k.codigo_infraccion IN ('D02', 'C35')), 0) AS "valorEvitables",
                count(*) FILTER (WHERE k.fecha_comparendo > ${HOY} - 30) AS nuevos, coalesce(sum(k.valor_pagar) FILTER (WHERE k.fecha_comparendo > ${HOY} - 30), 0) AS "valorNuevos",
                (SELECT count(*) FROM cartera r WHERE r.empresa_id = $1 AND NOT r.figura AND r.dejo_de_figurar_at > now() - interval '30 days') AS salidos
         ${K}`,
      ),
      q<Grupo>(
        `SELECT CASE WHEN k.fecha_comparendo IS NULL THEN 'sin_fecha' WHEN k.fecha_comparendo > ${HOY} - 30 THEN 'd30' WHEN k.fecha_comparendo > ${HOY} - 180 THEN 'm6'
                     WHEN k.fecha_comparendo > ${HOY} - 365 THEN 'a1' WHEN k.fecha_comparendo > ${HOY} - 1095 THEN 'a3' ELSE 'mas' END AS clave,
                count(*) AS total, coalesce(sum(k.valor_pagar), 0) AS valor ${K} GROUP BY 1`,
      ),
      // Lo que cumple su plazo legal en los próximos seis meses: un año sin decisión, tres años sin mandamiento de pago.
      q<{ mes: string; tipo: string; total: string; valor: string }>(
        `SELECT to_char(limite, 'YYYY-MM') AS mes, tipo, count(*) AS total, coalesce(sum(valor_pagar), 0) AS valor FROM (
           SELECT k.valor_pagar, 'caducidad' AS tipo, (k.fecha_comparendo + interval '1 year')::date AS limite ${K} AND k.fecha_comparendo IS NOT NULL AND k.numero_resolucion IS NULL
           UNION ALL
           SELECT k.valor_pagar, 'prescripcion', (k.fecha_comparendo + interval '3 years')::date ${K} AND k.fecha_comparendo IS NOT NULL AND k.nro_coactivo IS NULL
         ) t WHERE limite >= date_trunc('month', ${HOY}) AND limite < date_trunc('month', ${HOY}) + interval '6 months' GROUP BY 1, 2 ORDER BY 1`,
      ),
      q<Grupo>(
        `SELECT to_char(k.fecha_comparendo, 'YYYY-MM') AS clave, count(*) AS total, coalesce(sum(k.valor_pagar), 0) AS valor ${K}
           AND k.fecha_comparendo >= date_trunc('month', ${HOY}) - interval '11 months' GROUP BY 1 ORDER BY 1`,
      ),
      q<Grupo & { autoridades: string }>(
        `SELECT k.placa AS clave, count(*) AS total, coalesce(sum(k.valor_pagar), 0) AS valor, count(DISTINCT k.secretaria) AS autoridades ${K} AND k.placa IS NOT NULL
         GROUP BY 1 ORDER BY 3 DESC, 2 DESC, 1 LIMIT 10`,
      ),
      q<{ placas: string; reincidentes: string; decil: string; total: string }>(
        `WITH p AS (SELECT k.placa, count(*) AS n, coalesce(sum(k.valor_pagar), 0) AS valor ${K} AND k.placa IS NOT NULL GROUP BY 1),
              o AS (SELECT valor, n, row_number() OVER (ORDER BY valor DESC) AS pos, count(*) OVER () AS cuantas FROM p)
         SELECT count(*) AS placas, count(*) FILTER (WHERE n >= 3) AS reincidentes, coalesce(sum(valor) FILTER (WHERE pos <= ceil(cuantas * 0.1)), 0) AS decil, coalesce(sum(valor), 0) AS total FROM o`,
      ),
      q<Grupo>(`SELECT coalesce(k.secretaria, 'Sin dato') AS clave, count(*) AS total, coalesce(sum(k.valor_pagar), 0) AS valor ${K} GROUP BY 1 ORDER BY 3 DESC, 1 LIMIT 10`),
      // Resultado del seguimiento por autoridad: cuántos se enviaron y cuántos dejaron de estar pendientes.
      q<{ clave: string; nombre: string; enviados: string; exitosos: string; dias: string | null }>(
        `SELECT clave_autoridad(c.secretaria) AS clave, coalesce(max(a.nombre), min(c.secretaria)) AS nombre, count(*) AS enviados, count(*) FILTER (WHERE ${EXITO("c")}) AS exitosos,
                round(avg(extract(epoch FROM (c.estado_desde - d.fecha_envio_inicial)) / 86400) FILTER (WHERE ${EXITO("c")} AND c.estado_desde > d.fecha_envio_inicial)) AS dias
         FROM comparendos c JOIN derechos_peticion d ON d.id = c.derecho_id LEFT JOIN autoridades a ON a.clave = clave_autoridad(c.secretaria) WHERE c.empresa_id = $1 GROUP BY 1 HAVING count(*) >= 5 ORDER BY 4 DESC, 3 DESC LIMIT 10`,
      ),
      q<Grupo & { descripcion: string | null }>(
        `SELECT coalesce(k.codigo_infraccion, 'Sin código') AS clave, max(k.descripcion_infraccion) AS descripcion, count(*) AS total, coalesce(sum(k.valor_pagar), 0) AS valor ${K} GROUP BY 1 ORDER BY 4 DESC, 3 DESC, 1 LIMIT 10`,
      ),
      q<Record<string, string>>(
        `SELECT (SELECT count(*) FROM comparendos WHERE empresa_id = $1) AS seguimiento,
                (SELECT count(*) FROM comparendos c WHERE c.empresa_id = $1 AND ${EXITO("c")}) AS exitosos,
                (SELECT count(*) FROM comparendos c WHERE c.empresa_id = $1 AND ${POR_CONFIRMAR("c")}) AS "porConfirmar",
                (SELECT count(*) FROM comparendos WHERE empresa_id = $1 AND estado = 'pagado') AS pagados,
                (SELECT coalesce(sum(v.ahorro), 0) FROM comparendos c JOIN comparendos_valor v ON v.id = c.id WHERE c.empresa_id = $1) AS ahorro,
                (SELECT coalesce(sum(comparendos), 0) FROM peticiones WHERE empresa_id = $1 AND estado = 'generado') AS generados,
                (SELECT count(*) FROM peticiones WHERE empresa_id = $1 AND estado = 'generado') AS "docsGenerados",
                (SELECT count(*) ${K} AND NOT EXISTS (SELECT 1 FROM comparendos c WHERE c.empresa_id = k.empresa_id AND c.numero = k.numero)
                   AND NOT EXISTS (SELECT 1 FROM peticion_items i WHERE i.empresa_id = k.empresa_id AND i.numero = k.numero)) AS "sinGestion",
                (SELECT count(*) ${K} AND EXISTS (SELECT 1 FROM comparendos c WHERE c.empresa_id = k.empresa_id AND c.numero = k.numero)) AS "pendSeguimiento",
                (SELECT count(*) ${K} AND NOT EXISTS (SELECT 1 FROM comparendos c WHERE c.empresa_id = k.empresa_id AND c.numero = k.numero)
                   AND EXISTS (SELECT 1 FROM peticion_items i JOIN peticiones p ON p.id = i.peticion_id WHERE i.empresa_id = k.empresa_id AND i.numero = k.numero AND p.estado = 'generado')) AS "pendGenerados"`,
      ),
      q<Grupo>(
        `SELECT c AS clave, count(*) AS total, coalesce(sum(i.valor), 0) AS valor FROM peticion_items i JOIN peticiones p ON p.id = i.peticion_id, unnest(i.causales) AS c WHERE p.empresa_id = $1 GROUP BY 1`,
      ),
      q<{ clave: string; total: string; exitosos: string }>(
        `SELECT to_char(d.fecha_envio_inicial AT TIME ZONE 'America/Bogota', 'YYYY-MM') AS clave, count(*) AS total, count(*) FILTER (WHERE ${EXITO("c")}) AS exitosos
         FROM comparendos c JOIN derechos_peticion d ON d.id = c.derecho_id WHERE c.empresa_id = $1 AND d.fecha_envio_inicial >= date_trunc('month', now()) - interval '11 months' GROUP BY 1 ORDER BY 1`,
      ),
      q<{ dia: string; respondida: boolean; respuesta: string | null }>(
        "SELECT to_char(enviado_at AT TIME ZONE 'America/Bogota', 'YYYY-MM-DD') AS dia, respuesta_at IS NOT NULL AS respondida, to_char(respuesta_at, 'YYYY-MM-DD') AS respuesta FROM peticiones WHERE empresa_id = $1 AND estado = 'enviado'",
      ),
    ]);
    // Término de respuesta de lo enviado desde la plataforma, en días hábiles.
    const hoy = new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());
    const terminos = sinRespuesta.map(row => ({ ...row, vence: sumarHabiles(row.dia, TERMINO_PETICION) }));
    const t = totales[0];
    const g = gestion[0];
    const c = concentracion[0];
    const porArgumento = new Map(argumentos.map(row => [row.clave, row]));
    return {
      totales: {
        pendientes: num(t.pendientes), valor: num(t.valor), placas: num(t.placas), vehiculos: num(t.vehiculos), cobro: num(t.cobro), valorCobro: num(t.valorCobro),
        camara: num(t.camara), conTipo: num(t.conTipo), evitables: num(t.evitables), valorEvitables: num(t.valorEvitables), nuevos: num(t.nuevos), valorNuevos: num(t.valorNuevos), salidos: num(t.salidos),
      },
      antiguedad: ["d30", "m6", "a1", "a3", "mas", "sin_fecha"].map(clave => { const row = antiguedad.find(item => item.clave === clave); return { clave, total: num(row?.total), valor: num(row?.valor) }; }).filter(item => item.total > 0),
      vencimientos: vencimientos.map(row => ({ mes: row.mes, tipo: row.tipo as "caducidad" | "prescripcion", total: num(row.total), valor: num(row.valor) })),
      tendencia: grupos(tendencia),
      placas: placas.map(row => ({ clave: row.clave, total: num(row.total), valor: num(row.valor), autoridades: num(row.autoridades) })),
      concentracion: { placas: num(c?.placas), reincidentes: num(c?.reincidentes), decil: num(c?.decil), total: num(c?.total) },
      autoridades: grupos(autoridades),
      exito: exito.map(row => ({ clave: row.clave, nombre: row.nombre, enviados: num(row.enviados), exitosos: num(row.exitosos), dias: row.dias === null ? null : num(row.dias) })),
      codigos: codigos.map(row => ({ clave: row.clave, descripcion: oraciones(row.descripcion), total: num(row.total), valor: num(row.valor) })),
      respuestas: {
        enviadas: terminos.length, respondidas: terminos.filter(row => row.respondida).length,
        vencidas: terminos.filter(row => !row.respondida && row.vence < hoy).length,
        aTiempo: terminos.filter(row => row.respondida && row.respuesta! <= row.vence).length,
      },
      gestion: { seguimiento: num(g.seguimiento), exitosos: num(g.exitosos), porConfirmar: num(g.porConfirmar), pagados: num(g.pagados), ahorro: num(g.ahorro), generados: num(g.generados), docsGenerados: num(g.docsGenerados), sinGestion: num(g.sinGestion), pendSeguimiento: num(g.pendSeguimiento), pendGenerados: num(g.pendGenerados) },
      argumentos: ARGUMENTOS.map(item => ({ id: item.id, letra: item.letra, corto: item.corto, total: num(porArgumento.get(item.id)?.total), valor: num(porArgumento.get(item.id)?.valor) })).filter(item => item.total > 0),
      envios: enviadosMes.map(row => ({ clave: row.clave, total: num(row.total), exitosos: num(row.exitosos) })),
    };
  }),

  /** Ficha de un vehículo: lo que debe, ante quién, por qué y qué se ha gestionado. */
  placa: empresaProcedure.input(z.object({ placa: z.string().trim().toUpperCase().regex(/^[A-Z0-9]{4,8}$/, "Escribe la placa sin espacios ni guiones.") })).query(async ({ ctx, input }) => {
    const params = [ctx.empresaId, input.placa];
    const [resumen, filas] = await Promise.all([
      db().query<Record<string, string | null>>(
        `SELECT count(*) FILTER (WHERE k.figura) AS pendientes, coalesce(sum(k.valor_pagar) FILTER (WHERE k.figura), 0) AS valor, count(*) FILTER (WHERE NOT k.figura) AS resueltos,
                count(DISTINCT k.secretaria) FILTER (WHERE k.figura) AS autoridades, to_char(min(k.fecha_comparendo), 'YYYY-MM-DD') AS primera, to_char(max(k.fecha_comparendo), 'YYYY-MM-DD') AS ultima,
                (SELECT count(*) FROM comparendos c WHERE c.empresa_id = $1 AND c.placa = $2) AS seguimiento,
                (SELECT count(*) FROM comparendos c WHERE c.empresa_id = $1 AND c.placa = $2 AND ${EXITO("c")}) AS exitosos,
                (SELECT count(*) FROM vehiculos v WHERE v.empresa_id = $1 AND v.placa = $2) AS "enFlota"
         FROM cartera k WHERE k.empresa_id = $1 AND k.placa = $2`,
        params,
      ),
      db().query<{ numero: string; secretaria: string | null; codigo: string | null; fecha: string | null; valor: string | null; figura: boolean; comparendoId: number | null }>(
        `SELECT k.numero, k.secretaria, k.codigo_infraccion AS codigo, to_char(k.fecha_comparendo, 'YYYY-MM-DD') AS fecha, k.valor_pagar AS valor, k.figura,
                (SELECT c.id FROM comparendos c WHERE c.empresa_id = k.empresa_id AND c.numero = k.numero) AS "comparendoId"
         FROM cartera k WHERE k.empresa_id = $1 AND k.placa = $2 ORDER BY k.figura DESC, k.fecha_comparendo DESC NULLS LAST LIMIT 20`,
        params,
      ),
    ]);
    const r = resumen.rows[0];
    return {
      placa: input.placa, enFlota: num(r.enFlota) > 0,
      pendientes: num(r.pendientes), valor: num(r.valor), resueltos: num(r.resueltos), autoridades: num(r.autoridades), primera: r.primera, ultima: r.ultima,
      seguimiento: num(r.seguimiento), exitosos: num(r.exitosos),
      filas: filas.rows.map(row => ({ ...row, valor: row.valor === null ? null : num(row.valor) })),
    };
  }),

  /** Comparativo entre las empresas de la plataforma, también por cada 100 vehículos. */
  empresas: plataformaProcedure.query(async () => {
    const { rows } = await db().query<{ id: number; nombre: string; nit: string; vehiculos: string; pendientes: string; valor: string; seguimiento: string; exitosos: string }>(
      `SELECT e.id, e.nombre, e.nit,
              (SELECT count(*) FROM vehiculos v WHERE v.empresa_id = e.id) AS vehiculos,
              (SELECT count(*) FROM cartera k WHERE k.empresa_id = e.id AND k.figura) AS pendientes,
              (SELECT coalesce(sum(k.valor_pagar), 0) FROM cartera k WHERE k.empresa_id = e.id AND k.figura) AS valor,
              (SELECT count(*) FROM comparendos c WHERE c.empresa_id = e.id) AS seguimiento,
              (SELECT count(*) FROM comparendos c WHERE c.empresa_id = e.id AND ${EXITO("c")}) AS exitosos
       FROM empresas e WHERE e.activa ORDER BY 6 DESC`,
    );
    return rows.map(row => ({ id: row.id, nombre: row.nombre, nit: row.nit, vehiculos: num(row.vehiculos), pendientes: num(row.pendientes), valor: num(row.valor), seguimiento: num(row.seguimiento), exitosos: num(row.exitosos) }));
  }),
});
