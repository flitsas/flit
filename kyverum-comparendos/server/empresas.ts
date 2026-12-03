import { TRPCError } from "@trpc/server";
import { z } from "zod";
import { TERMINO_PETICION, habilesEntre, sumarHabiles } from "@shared/habiles";
import type { EstadoRecobro } from "@shared/contratos";
import { elegibilidad, type EstadoTraslado } from "@shared/traslado";
import { placasDeTexto } from "@shared/placas";
import { recomendar } from "@shared/recomendacion";
import { ARGUMENTOS, argumentosDe } from "@shared/argumentos";
import { registro, sinAutorizacion, veredictoDe } from "./camaras";
import { CONTRATO_DE } from "./contratos";
import { audit, db } from "./db";
import { DOCUMENTOS } from "./vencimientos";
import { empresaProcedure, gestionProcedure, plataformaProcedure, activeProcedure, router } from "./trpc";

const PAGE = 10;
/**
 * Pago parcial registrado: el comparendo sigue pendiente solo por el curso y lo que se cobra es menos que la sanción.
 * La diferencia es lo que ya se pagó. No aplica a las infracciones que solo exigen curso (sin valor).
 */
/** Comparendos pendientes en cobro coactivo, y con una liquidación o un pago iniciados. */
export const EN_COBRO = "(k.nro_coactivo IS NOT NULL OR k.estado_cartera ILIKE '%coactiv%')";
export const EN_PAGO = "(k.senales ? 'impreso' OR k.senales ? 'referenciaPago' OR k.senales ? 'estadoPago')";
const sinEtiquetas = (value: string) => !/[<>]/.test(value);
/** Pago de un comparendo de cartera: «SI» si la empresa lo pagó (registro o curso) o la fuente lo registra; si cartera no tiene
 *  el dato, el de la verificación del seguimiento. Es la regla de Pagos y del seguimiento, para que Flota diga lo mismo. */
export const PAGO_K = (a: string) => `(CASE WHEN pago_conocido(${a}.empresa_id, ${a}.numero) THEN 'SI' ELSE coalesce(${a}.pago_abierto, (SELECT c.pago_abierto FROM comparendos c WHERE c.empresa_id = ${a}.empresa_id AND c.numero = ${a}.numero LIMIT 1)) END)`;
export const PAGO_PARCIAL = "(k.estado_comparendo ILIKE 'pendiente curso' AND k.valor > 0 AND k.valor_infraccion > 0 AND k.valor < k.valor_infraccion * 0.99)";
const num = (value: string | number | null) => Number(value ?? 0);
const iso = (value: Date | null) => (value ? value.toISOString() : null);
/** NIT sin puntos, guiones ni dígito de verificación. */
const nit = z.string().trim().transform(value => value.replace(/[.\s]/g, "").replace(/-\d$/, "")).pipe(z.string().regex(/^[0-9]{6,12}$/, "Escribe el NIT solo con números, sin dígito de verificación."));
const placas = z.string().max(40_000).transform(placasDeTexto);

export const empresasRouter = router({
  /** La plataforma ve todas las empresas; una cuenta de empresa, solo la suya. */
  list: activeProcedure.query(async ({ ctx }) => {
    const { rows } = await db().query<{ id: number; nit: string; nombre: string; activa: boolean; vehiculos: string; comparendos: string; cartera: string; usuarios: string }>(
      `SELECT e.id, e.nit, e.nombre, e.activa,
              (SELECT count(*) FROM vehiculos v WHERE v.empresa_id = e.id) AS vehiculos,
              (SELECT count(*) FROM comparendos c WHERE c.empresa_id = e.id) AS comparendos,
              (SELECT count(*) FROM cartera k WHERE k.empresa_id = e.id AND k.figura) AS cartera,
              (SELECT count(*) FROM users u WHERE u.empresa_id = e.id AND u.active) AS usuarios
       FROM empresas e WHERE ($1::int IS NULL OR e.id = $1) ORDER BY lower(e.nombre)`,
      [ctx.user.empresaId],
    );
    return rows.map(row => ({ ...row, vehiculos: num(row.vehiculos), comparendos: num(row.comparendos), cartera: num(row.cartera), usuarios: num(row.usuarios) }));
  }),

  create: plataformaProcedure.input(z.object({ nit, nombre: z.string().trim().min(2, "Escribe el nombre de la empresa.").max(160).refine(sinEtiquetas, "Escribe el nombre sin los signos < ni >.") })).mutation(async ({ ctx, input }) => {
    try {
      const { rows } = await db().query<{ id: number }>("INSERT INTO empresas (nit, nombre, creada_por) VALUES ($1, $2, $3) RETURNING id", [input.nit, input.nombre.toUpperCase(), ctx.user.id]);
      await audit({ actorId: ctx.user.id, action: "empresa.created", detail: { empresa: rows[0].id } });
      return { id: rows[0].id };
    } catch (error) {
      if ((error as { code?: string }).code === "23505") throw new TRPCError({ code: "CONFLICT", message: "Ya existe una empresa con ese NIT." });
      throw error;
    }
  }),

  update: plataformaProcedure.input(z.object({ id: z.number().int().positive().max(2_147_483_647), nombre: z.string().trim().min(2).max(160).refine(sinEtiquetas, "Escribe el nombre sin los signos < ni >.").optional(), activa: z.boolean().optional() })).mutation(async ({ ctx, input }) => {
    const { rowCount } = await db().query("UPDATE empresas SET nombre = COALESCE($2, nombre), activa = COALESCE($3, activa) WHERE id = $1", [input.id, input.nombre?.toUpperCase() ?? null, input.activa ?? null]);
    if (!rowCount) throw new TRPCError({ code: "NOT_FOUND", message: "La empresa no existe." });
    await audit({ actorId: ctx.user.id, action: "empresa.updated", detail: { empresa: input.id, activa: input.activa } });
    return { ok: true };
  }),
});

/** Qué conviene hacer con un comparendo, a partir de sus datos y del estado de su derecho de petición. */
function recomendacionDe(row: { figura: boolean; argumentos: string[]; codigo: string | null; coactivo: string | null; cartera: string | null; pagoParcial: boolean; peticionEstado: string | null; enviadoDia: string | null; respuesta: string | null; registrado: boolean; aprobado: boolean }) {
  const hoy = new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());
  return recomendar({
    figura: row.figura, argumentos: row.argumentos, codigo: row.codigo, enCobro: Boolean(row.coactivo) || /coactiv/i.test(row.cartera ?? ""), pagoParcial: row.pagoParcial,
    peticion: row.peticionEstado === "enviado" ? "enviada" : row.peticionEstado === "generado" ? "generada" : "ninguna",
    habiles: row.peticionEstado === "enviado" && row.enviadoDia ? habilesEntre(hoy, sumarHabiles(row.enviadoDia, TERMINO_PETICION)) : null,
    respondida: Boolean(row.respuesta),
    pago: row.registrado ? "registrado" : row.aprobado ? "aprobado" : null,
  });
}

/** Filtros de la lista de la flota; la descarga en Excel usa los mismos para bajar lo que se ve. */
export const filtrosCartera = z.object({
  q: z.string().trim().max(40).refine(value => !value.includes("\u0000")).default(""),
  ver: z.enum(["pendientes", "sin_derecho", "con_derecho", "resueltos", "pago_parcial", "cobro", "en_pago"]).default("pendientes"),
  secretaria: z.string().max(80).refine(value => !value.includes("\u0000")).default(""),
  codigo: z.string().trim().max(12).regex(/^[A-Za-z0-9]*$/).default(""),
  camara: z.boolean().default(false),
  pagina: z.number().int().min(1).max(100_000).default(1),
});
export function condicionesCartera(empresaId: number, input: z.infer<typeof filtrosCartera>): { where: string[]; params: unknown[] } {
  const where = ["k.empresa_id = $1"];
  const params: unknown[] = [empresaId];
  if (input.ver === "resueltos") where.push("NOT k.figura");
  else where.push("k.figura");
  if (input.ver === "pago_parcial") where.push(PAGO_PARCIAL);
  if (input.ver === "cobro") where.push(EN_COBRO);
  if (input.ver === "en_pago") where.push(EN_PAGO);
  if (input.ver === "sin_derecho") where.push("NOT EXISTS (SELECT 1 FROM comparendos c WHERE c.empresa_id = k.empresa_id AND c.numero = k.numero)");
  if (input.ver === "con_derecho") where.push("EXISTS (SELECT 1 FROM comparendos c WHERE c.empresa_id = k.empresa_id AND c.numero = k.numero)");
  if (input.secretaria) { params.push(input.secretaria); where.push(`k.secretaria = $${params.length}`); }
  if (input.codigo) { params.push(input.codigo.toUpperCase()); where.push(`k.codigo_infraccion = $${params.length}`); }
  if (input.camara) where.push("k.electronico IS TRUE");
  if (input.q) { params.push(`%${input.q.replace(/[\\%_]/g, "\\$&").toUpperCase()}%`); where.push(`(upper(k.numero) LIKE $${params.length} OR k.placa LIKE $${params.length})`); }
  return { where, params };
}

export const flotaRouter = router({
  /** Cifras de la flota de la empresa: vehículos vigilados y comparendos que tienen pendientes. */
  resumen: empresaProcedure.query(async ({ ctx }) => {
    const { rows } = await db().query<Record<string, string | Date | null>>(
      `SELECT (SELECT count(*) FROM vehiculos WHERE empresa_id = $1) AS vehiculos,
              (SELECT count(*) FROM vehiculos WHERE empresa_id = $1 AND consultada_at IS NOT NULL) AS verificados,
              (SELECT count(*) FROM cartera WHERE empresa_id = $1 AND figura) AS pendientes,
              (SELECT coalesce(sum(valor_pagar), 0) FROM cartera WHERE empresa_id = $1 AND figura) AS valor,
              (SELECT count(DISTINCT placa) FROM cartera WHERE empresa_id = $1 AND figura) AS "conPendientes",
              (SELECT count(*) FROM cartera WHERE empresa_id = $1 AND NOT figura) AS resueltos,
              (SELECT count(*) FROM cartera k WHERE k.empresa_id = $1 AND NOT k.figura AND ${PAGO_K("k")} = 'SI') AS "resueltosPagados",
              -- El desglose de los resueltos no se cruza: cada uno cae en un solo grupo, en el mismo orden en que la lista los rotula.
              (SELECT count(*) FROM cartera k WHERE k.empresa_id = $1 AND NOT k.figura AND ${PAGO_K("k")} IS DISTINCT FROM 'SI' AND k.salida IN ('probable_volante', 'probable_saldo')) AS "resueltosProbables",
              (SELECT count(*) FROM cartera k WHERE k.empresa_id = $1 AND NOT k.figura AND ${PAGO_K("k")} = 'NO' AND k.salida IS DISTINCT FROM 'probable_volante' AND k.salida IS DISTINCT FROM 'probable_saldo') AS "resueltosSinPago",
              (SELECT count(*) FROM cartera k WHERE k.empresa_id = $1 AND k.figura AND EXISTS (SELECT 1 FROM comparendos c WHERE c.empresa_id = $1 AND c.numero = k.numero AND c.estado NOT IN ('vigente', 'acuerdo_pago', 'en_cobro'))) AS "conDerechoFueraDeProceso",
              (SELECT count(*) FROM cartera k WHERE k.empresa_id = $1 AND k.figura AND NOT EXISTS (SELECT 1 FROM comparendos c WHERE c.empresa_id = $1 AND c.numero = k.numero)) AS "sinDerecho",
              (SELECT max(consultada_at) FROM vehiculos WHERE empresa_id = $1) AS "ultimaVerificacion"`,
      [ctx.empresaId],
    );
    const t = rows[0];
    const porSecretaria = await db().query<{ clave: string; total: string; valor: string }>(
      "SELECT coalesce(secretaria, 'Sin secretaría') AS clave, count(*) AS total, coalesce(sum(valor_pagar), 0) AS valor FROM cartera WHERE empresa_id = $1 AND figura GROUP BY 1 ORDER BY 2 DESC, 1 LIMIT 12",
      [ctx.empresaId],
    );
    return {
      vehiculos: num(t.vehiculos as string), verificados: num(t.verificados as string), pendientes: num(t.pendientes as string), valor: num(t.valor as string),
      conPendientes: num(t.conPendientes as string), resueltos: num(t.resueltos as string), resueltosPagados: num(t.resueltosPagados as string), resueltosSinPago: num(t.resueltosSinPago as string), resueltosProbables: num(t.resueltosProbables as string), sinDerecho: num(t.sinDerecho as string),
      conDerechoFueraDeProceso: num(t.conDerechoFueraDeProceso as string),
      ultimaVerificacion: iso(t.ultimaVerificacion as Date | null),
      porSecretaria: porSecretaria.rows.map(row => ({ clave: row.clave, total: num(row.total), valor: num(row.valor) })),
    };
  }),

  /** Ficha de un comparendo de la cartera: todo lo que se sabe de él, qué se puede alegar y en qué va su gestión. */
  detalle: empresaProcedure.input(z.object({ numero: z.string().trim().min(4).max(40).regex(/^[A-Za-z0-9-]+$/) })).query(async ({ ctx, input }) => {
    const { rows } = await db().query<{
      numero: string; placa: string | null; secretaria: string | null; codigo: string | null; descripcion: string | null; fecha: string | null; notificacion: string | null;
      estado: string | null; cartera: string | null; valor: string | null; pagar: string | null; infraccion: string | null; resolucion: string | null; fresolucion: string | null;
      coactivo: string | null; fcoactivo: string | null; electronico: boolean | null; figura: boolean; desde: Date; visto: Date; salio: Date | null; pago: "SI" | "NO" | null; abonado: string | null; motivo: string | null; senales: Record<string, unknown>;
      comparendoId: number | null; peticionId: number | null; peticionCodigo: string | null; peticionEstado: string | null; enviado: Date | null; peticionCreada: Date | null; respuesta: string | null; sentido: string | null; enviadoDia: string | null; solicitud: string | null;
      oficial: string | null; correo: string | null; ventanilla: string | null; contrato: string | null; cdesde: string | null; chasta: string | null; recobro: string | null; traslado: string | null; direccion: string | null;
    }>(
      `SELECT k.numero, k.placa, k.secretaria, k.codigo_infraccion AS codigo, k.descripcion_infraccion AS descripcion, to_char(k.fecha_comparendo, 'YYYY-MM-DD') AS fecha,
              to_char(k.fecha_notificacion, 'YYYY-MM-DD') AS notificacion, k.estado_comparendo AS estado, k.estado_cartera AS cartera, k.valor, k.valor_pagar AS pagar, k.valor_infraccion AS infraccion,
              k.numero_resolucion AS resolucion, to_char(k.fecha_resolucion, 'YYYY-MM-DD') AS fresolucion, k.nro_coactivo AS coactivo, to_char(k.fecha_coactivo, 'YYYY-MM-DD') AS fcoactivo,
              k.electronico, k.figura, k.direccion, k.primera_vez AS desde, k.ultima_vez AS visto, k.dejo_de_figurar_at AS salio, ${PAGO_K("k")} AS pago, k.salida AS motivo, k.senales,
              CASE WHEN k.figura AND ${PAGO_PARCIAL} THEN k.valor_infraccion - k.valor END AS abonado,
              (SELECT c.id FROM comparendos c WHERE c.empresa_id = k.empresa_id AND c.numero = k.numero) AS "comparendoId",
              p.id AS "peticionId", p.codigo AS "peticionCodigo", p.estado AS "peticionEstado", p.enviado_at AS enviado, p.created_at AS "peticionCreada", to_char(p.respuesta_at, 'YYYY-MM-DD') AS respuesta, p.respuesta_sentido AS sentido,
              to_char(p.enviado_at AT TIME ZONE 'America/Bogota', 'YYYY-MM-DD') AS "enviadoDia",
              (SELECT s.estado FROM solicitudes_pago s WHERE s.empresa_id = k.empresa_id AND s.numero = k.numero AND s.estado <> 'rechazada') AS solicitud,
              a.nombre_oficial AS oficial, a.correo_peticiones AS correo, a.ventanilla_url AS ventanilla,
              ct.referencia AS contrato, to_char(ct.desde, 'YYYY-MM-DD') AS cdesde, to_char(ct.hasta, 'YYYY-MM-DD') AS chasta,
              (SELECT r.estado FROM recobros r WHERE r.empresa_id = k.empresa_id AND r.numero = k.numero) AS recobro,
              (SELECT t.estado FROM traslados t WHERE t.empresa_id = k.empresa_id AND t.numero = k.numero) AS traslado
       FROM cartera k
       LEFT JOIN peticion_items i ON i.empresa_id = k.empresa_id AND i.numero = k.numero
       LEFT JOIN peticiones p ON p.id = i.peticion_id
       LEFT JOIN autoridades a ON a.clave = clave_autoridad(k.secretaria)
       ${CONTRATO_DE}
       WHERE k.empresa_id = $1 AND k.numero = $2`,
      [ctx.empresaId, input.numero],
    );
    const row = rows[0];
    if (!row) throw new TRPCError({ code: "NOT_FOUND", message: "El comparendo no existe." });
    // El pago que registró la empresa y la última decisión sobre una solicitud de pago, con su nota: quien pidió el
    // pago la ve aquí, y un pago ya registrado evita pagarlo dos veces mientras la fuente no lo confirma.
    const [registrado, decision] = await Promise.all([
      db().query<{ fecha: string | null; valor: string | null; registrado: Date; quien: string | null }>(
        "SELECT to_char(p.fecha, 'YYYY-MM-DD') AS fecha, p.valor, p.created_at AS registrado, u.name AS quien FROM pagos_registrados p LEFT JOIN users u ON u.id = p.registrado_por WHERE p.empresa_id = $1 AND p.numero = $2",
        [ctx.empresaId, row.numero],
      ),
      db().query<{ estado: "aprobada" | "rechazada"; nota: string; decidido: Date | null; quien: string | null }>(
        `SELECT s.estado, s.nota, s.decidido_at AS decidido, u.name AS quien FROM solicitudes_pago s LEFT JOIN users u ON u.id = s.decidido_por
         WHERE s.empresa_id = $1 AND s.numero = $2 AND s.estado <> 'pendiente' ORDER BY s.decidido_at DESC NULLS LAST, s.id DESC LIMIT 1`,
        [ctx.empresaId, row.numero],
      ),
    ]);
    const pagoRegistrado = registrado.rows[0] ? { fecha: registrado.rows[0].fecha, valor: registrado.rows[0].valor === null ? null : Number(registrado.rows[0].valor), registrado: registrado.rows[0].registrado.toISOString(), quien: registrado.rows[0].quien } : null;
    const decisionPago = decision.rows[0] ? { estado: decision.rows[0].estado, nota: decision.rows[0].nota, decidido: iso(decision.rows[0].decidido), quien: decision.rows[0].quien } : null;
    const reg = await registro();
    const cruce = row.figura ? veredictoDe(reg, { autoridad: row.secretaria, fecha: row.fecha, codigo: row.codigo, electronico: row.electronico }) : null;
    // Una fecha 1900 es el relleno de la fuente cuando no hay notificación.
    const notificacion = row.notificacion && row.notificacion > "1950-01-01" ? row.notificacion : null;
    const aplicables = argumentosDe({ fecha: row.fecha, codigo: row.codigo, electronico: row.electronico, resolucion: row.resolucion, fechaResolucion: row.fresolucion, coactivo: row.coactivo, fechaCoactivo: row.fcoactivo, autorizacion: sinAutorizacion(reg, { autoridad: row.secretaria, fecha: row.fecha, codigo: row.codigo, electronico: row.electronico }) });
    const money = (value: string | null) => (value === null ? null : Number(value));
    return {
      lugar: row.direccion,
      numero: row.numero, placa: row.placa, secretaria: row.secretaria, codigo: row.codigo, descripcion: row.descripcion, fecha: row.fecha, notificacion,
      estado: row.estado, cartera: row.cartera, valor: money(row.valor), pagar: money(row.pagar), infraccion: money(row.infraccion),
      resolucion: row.resolucion, fechaResolucion: row.fresolucion, coactivo: row.coactivo, fechaCoactivo: row.fcoactivo, electronico: row.electronico,
      abonado: money(row.abonado), figura: row.figura, desde: row.desde.toISOString(), visto: row.visto.toISOString(), salio: iso(row.salio), pago: row.pago, motivo: row.motivo, enPago: Boolean(row.senales?.estadoPago || row.senales?.referenciaPago), conLiquidacion: row.senales?.impreso === true, comparendoId: row.comparendoId,
      peticion: row.peticionId ? { id: row.peticionId, codigo: row.peticionCodigo!, estado: row.peticionEstado as "generado" | "enviado", enviado: iso(row.enviado), creada: iso(row.peticionCreada), respuesta: row.respuesta, sentido: row.sentido } : null,
      autoridad: { nombreOficial: row.oficial ?? "", correo: row.correo ?? "", ventanilla: row.ventanilla ?? "" },
      autorizacion: cruce && cruce.estado !== "anterior_al_registro" ? {
        estado: cruce.estado, total: cruce.total, vigentes: cruce.vigentes.length, aplicables: cruce.aplicables.length, corte: reg.corte,
        sinOperacion: cruce.aplicables.length > 0 && cruce.aplicables.every(item => !item.inicio || item.inicio > row.fecha!),
        ubicaciones: cruce.aplicables.slice(0, 8).map(item => ({ id: item.id, direccion: item.direccion, municipio: item.municipio, codigo: item.codigo, tecnologia: item.tecnologia, estado: item.estadoOperacion, inicio: item.inicio, vence: item.prorroga && item.vence && item.prorroga > item.vence ? item.prorroga : item.vence })),
      } : null,
      contrato: row.contrato ? { referencia: row.contrato, desde: row.cdesde!, hasta: row.chasta, recobro: (row.recobro ?? "por_cobrar") as EstadoRecobro } : null,
      traslado: { ...elegibilidad({ electronico: row.electronico, figura: row.figura, codigo: row.codigo, estado: row.estado, resolucion: row.resolucion, coactivo: row.coactivo, notificacion, fecha: row.fecha }, new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date())), estado: row.traslado as EstadoTraslado | null },
      solicitudPago: row.solicitud as "pendiente" | "aprobada" | null,
      pagoRegistrado, decisionPago,
      recomendacion: recomendacionDe({ figura: row.figura, argumentos: aplicables, codigo: row.codigo, coactivo: row.coactivo, cartera: row.cartera, pagoParcial: row.abonado !== null, peticionEstado: row.peticionEstado, enviadoDia: row.enviadoDia, respuesta: row.respuesta, registrado: pagoRegistrado !== null, aprobado: row.solicitud === "aprobada" }),
      argumentos: ARGUMENTOS.filter(item => aplicables.includes(item.id)).map(item => ({ id: item.id, letra: item.letra, titulo: item.titulo, condicion: item.condicion, norma: item.norma, peticion: item.peticion })),
    };
  }),

  /** Comparendos de la flota, con filtro por texto y por si tienen o no derecho de petición. */
  cartera: empresaProcedure
    .input(filtrosCartera)
    .query(async ({ ctx, input }) => {
      const { where, params } = condicionesCartera(ctx.empresaId, input);
      const filter = where.join(" AND ");
      const total = await db().query<{ n: string; valor: string }>(`SELECT count(*) AS n, coalesce(sum(k.valor_pagar), 0) AS valor FROM cartera k WHERE ${filter}`, params);
      const reg = await registro();
      const { rows } = await db().query<{
        id: string; numero: string; placa: string | null; secretaria: string | null; codigo: string | null; fecha: string | null; estado: string | null; cartera: string | null;
        valor: string | null; abonado: string | null; figura: boolean; desde: Date; salio: Date | null; pago: "SI" | "NO" | null; motivo: string | null; comparendoId: number | null;
        electronico: boolean | null; resolucion: string | null; fresolucion: string | null; coactivo: string | null; fcoactivo: string | null; peticionEstado: string | null; enviadoDia: string | null; respuesta: string | null;
        registrado: boolean; aprobado: boolean;
      }>(
        `SELECT k.id, k.numero, k.placa, k.secretaria, k.codigo_infraccion AS codigo, to_char(k.fecha_comparendo, 'YYYY-MM-DD') AS fecha,
                k.estado_comparendo AS estado, k.estado_cartera AS cartera, k.valor_pagar AS valor, CASE WHEN k.figura AND ${PAGO_PARCIAL} THEN k.valor_infraccion - k.valor END AS abonado, k.figura, k.primera_vez AS desde, k.dejo_de_figurar_at AS salio, ${PAGO_K("k")} AS pago, k.salida AS motivo,
                (SELECT c.id FROM comparendos c WHERE c.empresa_id = k.empresa_id AND c.numero = k.numero) AS "comparendoId",
                k.electronico, k.numero_resolucion AS resolucion, to_char(k.fecha_resolucion, 'YYYY-MM-DD') AS fresolucion, k.nro_coactivo AS coactivo, to_char(k.fecha_coactivo, 'YYYY-MM-DD') AS fcoactivo,
                p.estado AS "peticionEstado", to_char(p.enviado_at AT TIME ZONE 'America/Bogota', 'YYYY-MM-DD') AS "enviadoDia", to_char(p.respuesta_at, 'YYYY-MM-DD') AS respuesta,
                EXISTS (SELECT 1 FROM pagos_registrados r WHERE r.empresa_id = k.empresa_id AND r.numero = k.numero) AS registrado,
                EXISTS (SELECT 1 FROM solicitudes_pago s WHERE s.empresa_id = k.empresa_id AND s.numero = k.numero AND s.estado = 'aprobada') AS aprobado
         FROM cartera k LEFT JOIN peticion_items i ON i.empresa_id = k.empresa_id AND i.numero = k.numero LEFT JOIN peticiones p ON p.id = i.peticion_id WHERE ${filter} ORDER BY k.fecha_comparendo DESC NULLS LAST, k.numero LIMIT ${PAGE} OFFSET $${params.length + 1}`,
        [...params, (input.pagina - 1) * PAGE],
      );
      return {
        total: num(total.rows[0].n), valor: num(total.rows[0].valor), porPagina: PAGE,
        filas: rows.map(row => ({
          id: Number(row.id), numero: row.numero, placa: row.placa, secretaria: row.secretaria, codigo: row.codigo, fecha: row.fecha, estado: row.estado, cartera: row.cartera, figura: row.figura, pago: row.pago, motivo: row.motivo, comparendoId: row.comparendoId,
          valor: row.valor === null ? null : Number(row.valor), abonado: row.abonado === null ? null : Number(row.abonado), desde: iso(row.desde)!, salio: iso(row.salio),
          recomendacion: recomendacionDe({
            figura: row.figura, codigo: row.codigo, coactivo: row.coactivo, cartera: row.cartera, pagoParcial: row.abonado !== null, peticionEstado: row.peticionEstado, enviadoDia: row.enviadoDia, respuesta: row.respuesta,
            registrado: row.registrado, aprobado: row.aprobado,
            argumentos: row.figura ? argumentosDe({ fecha: row.fecha, codigo: row.codigo, electronico: row.electronico, resolucion: row.resolucion, fechaResolucion: row.fresolucion, coactivo: row.coactivo, fechaCoactivo: row.fcoactivo, autorizacion: sinAutorizacion(reg, { autoridad: row.secretaria, fecha: row.fecha, codigo: row.codigo, electronico: row.electronico }) }) : [],
          }),
        })),
      };
    }),

  vehiculos: empresaProcedure.input(z.object({ q: z.string().trim().max(10).default(""), doc: z.enum(["vencidos", "por_vencer", "sin_dato", "otro_propietario"]).optional(), pagina: z.number().int().min(1).max(100_000).default(1) })).query(async ({ ctx, input }) => {
    const term = `%${input.q.replace(/[\\%_]/g, "\\$&").toUpperCase()}%`;
    const filtro = `v.empresa_id = $1 AND v.placa LIKE $2${input.doc ? ` AND ${DOCUMENTOS[input.doc]}` : ""}`;
    const total = await db().query<{ n: string }>(`SELECT count(*) AS n FROM vehiculos v WHERE ${filtro}`, [ctx.empresaId, term]);
    const { rows } = await db().query<{ id: number; placa: string; verificada: Date | null; pendientes: string; valor: string; soat: string | null; rtm: string | null; origen: string | null; docVerificado: Date | null; resultado: string | null }>(
      `SELECT v.id, v.placa, v.consultada_at AS verificada, to_char(v.soat_vence, 'YYYY-MM-DD') AS soat, to_char(v.rtm_vence, 'YYYY-MM-DD') AS rtm, v.documentos_origen AS origen, v.documentos_verificado_at AS "docVerificado", v.documentos_resultado AS resultado,
              (SELECT count(*) FROM cartera k WHERE k.empresa_id = v.empresa_id AND k.placa = v.placa AND k.figura) AS pendientes,
              (SELECT coalesce(sum(k.valor_pagar), 0) FROM cartera k WHERE k.empresa_id = v.empresa_id AND k.placa = v.placa AND k.figura) AS valor
       FROM vehiculos v WHERE ${filtro} ORDER BY ${input.doc === "vencidos" || input.doc === "por_vencer" ? "least(v.soat_vence, v.rtm_vence), v.placa" : "6 DESC, v.placa"} LIMIT ${PAGE} OFFSET $3`,
      [ctx.empresaId, term, (input.pagina - 1) * PAGE],
    );
    const hoy = new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());
    return { total: num(total.rows[0].n), porPagina: PAGE, hoy, filas: rows.map(row => ({ id: row.id, placa: row.placa, verificada: iso(row.verificada), pendientes: num(row.pendientes), valor: num(row.valor), soat: row.soat, rtm: row.rtm, origen: row.origen, docVerificado: iso(row.docVerificado), otroPropietario: row.resultado === "otro_propietario" })) };
  }),

  /** Agrega placas a la flota. Acepta una lista pegada, separada por espacios, comas o renglones. */
  agregar: gestionProcedure.input(z.object({ placas })).mutation(async ({ ctx, input }) => {
    if (input.placas.length === 0) throw new TRPCError({ code: "BAD_REQUEST", message: "No hay ninguna placa válida en la lista." });
    if (input.placas.length > 5000) throw new TRPCError({ code: "BAD_REQUEST", message: "Agrega como máximo 5.000 placas por vez." });
    const { rows } = await db().query<{ placa: string }>("INSERT INTO vehiculos (empresa_id, placa) SELECT $1, unnest($2::text[]) ON CONFLICT DO NOTHING RETURNING placa", [ctx.empresaId, input.placas]);
    // Las placas son de vehículos, no de personas: la auditoría dice cuáles entraron.
    await audit({ actorId: ctx.user.id, action: "flota.added", detail: { empresa: ctx.empresaId, nuevas: rows.length, placas: rows.map(row => row.placa) } });
    return { recibidas: input.placas.length, nuevas: rows.length };
  }),

  quitar: gestionProcedure.input(z.object({ id: z.number().int().positive().max(2_147_483_647) })).mutation(async ({ ctx, input }) => {
    const { rows } = await db().query<{ placa: string }>("DELETE FROM vehiculos WHERE id = $1 AND empresa_id = $2 RETURNING placa", [input.id, ctx.empresaId]);
    if (!rows[0]) throw new TRPCError({ code: "NOT_FOUND", message: "Ese vehículo ya no está en la flota." });
    await audit({ actorId: ctx.user.id, action: "flota.removed", detail: { empresa: ctx.empresaId, placa: rows[0].placa } });
    return { ok: true, placa: rows[0].placa };
  }),
});
