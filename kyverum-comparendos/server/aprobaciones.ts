/**
 * Aprobaciones: la empresa decide desde qué valor un derecho de petición necesita visto bueno antes de enviarse, y
 * los pagos de comparendos se piden y se aprueban aquí. Quien aprueba administra la empresa; nadie aprueba lo que
 * él mismo pidió, salvo el superusuario.
 */
import { TRPCError } from "@trpc/server";
import { z } from "zod";
import { canManageUsers } from "@shared/roles";
import { audit, db } from "./db";
import { empresaProcedure, router } from "./trpc";

const num = (value: string | number | null | undefined) => Number(value ?? 0);
const id = z.number().int().positive().max(2_147_483_647);
const texto = (max: number) => z.string().trim().max(max).refine(value => !value.includes("\u0000")).default("");

/** Solo quien administra la empresa; `mensaje` dice qué es lo que la cuenta de consulta no puede hacer. */
const gestor = (mensaje: string) => empresaProcedure.use(({ ctx, next }) => {
  if (!canManageUsers(ctx.user.role)) throw new TRPCError({ code: "FORBIDDEN", message: mensaje });
  return next();
});
const aprueba = gestor("Tu cuenta es de consulta: no puede aprobar.");

/** Condición de un documento que aún no puede enviarse porque le falta la aprobación. */
/** Un documento `p` de la empresa `e` necesita aprobación si nació exigiéndola o si la regla vigente lo cubre, y nadie lo ha aprobado. */
export const REQUIERE_APROBACION = "((p.exige_aprobacion OR (e.aprobacion_desde IS NOT NULL AND p.valor >= e.aprobacion_desde)) AND p.aprobado_at IS NULL)";

export const aprobacionesRouter = router({
  /** La regla de la empresa y todo lo que espera una decisión. */
  estado: empresaProcedure.query(async ({ ctx }) => {
    const [empresa, documentos, pagos, recientes] = await Promise.all([
      db().query<{ desde: string | null }>("SELECT aprobacion_desde AS desde FROM empresas WHERE id = $1", [ctx.empresaId]),
      db().query<{ id: number; codigo: string; secretaria: string; comparendos: number; valor: string; creado: Date; autor: string | null; propio: boolean }>(
        `SELECT p.id, p.codigo, p.secretaria, p.comparendos, p.valor, p.created_at AS creado, u.name AS autor, (p.creado_por = $2) AS propio
         FROM peticiones p JOIN empresas e ON e.id = p.empresa_id LEFT JOIN users u ON u.id = p.creado_por
         WHERE p.empresa_id = $1 AND p.estado = 'generado' AND ${REQUIERE_APROBACION} ORDER BY p.valor DESC, p.id`,
        [ctx.empresaId, ctx.user.id],
      ),
      db().query<{ id: number; numero: string; placa: string | null; secretaria: string | null; valor: string | null; motivo: string; creado: Date; autor: string | null; propio: boolean }>(
        `SELECT s.id, s.numero, k.placa, k.secretaria, s.valor, s.motivo, s.created_at AS creado, u.name AS autor, (s.solicitado_por = $2) AS propio
         FROM solicitudes_pago s LEFT JOIN cartera k ON k.empresa_id = s.empresa_id AND k.numero = s.numero LEFT JOIN users u ON u.id = s.solicitado_por
         WHERE s.empresa_id = $1 AND s.estado = 'pendiente' ORDER BY s.created_at`,
        [ctx.empresaId, ctx.user.id],
      ),
      db().query<{ id: number; numero: string; valor: string | null; estado: string; nota: string; decidido: Date | null; quien: string | null }>(
        `SELECT s.id, s.numero, s.valor, s.estado, s.nota, s.decidido_at AS decidido, u.name AS quien FROM solicitudes_pago s LEFT JOIN users u ON u.id = s.decidido_por
         WHERE s.empresa_id = $1 AND s.estado <> 'pendiente' ORDER BY s.decidido_at DESC LIMIT 10`,
        [ctx.empresaId],
      ),
    ]);
    const superusuario = ctx.user.role === "superadmin";
    return {
      desde: empresa.rows[0]?.desde === null || empresa.rows[0]?.desde === undefined ? null : num(empresa.rows[0].desde),
      puedeAprobar: canManageUsers(ctx.user.role),
      documentos: documentos.rows.map(row => ({ ...row, valor: num(row.valor), creado: row.creado.toISOString(), aprobable: superusuario || !row.propio })),
      pagos: pagos.rows.map(row => ({ ...row, valor: row.valor === null ? null : num(row.valor), creado: row.creado.toISOString(), aprobable: superusuario || !row.propio })),
      recientes: recientes.rows.map(row => ({ ...row, valor: row.valor === null ? null : num(row.valor), decidido: row.decidido ? row.decidido.toISOString() : null })),
    };
  }),

  /** Desde qué valor un derecho de petición necesita aprobación. Vacío: ninguno la necesita; cero: todos. */
  regla: gestor("Tu cuenta es de consulta: no puede cambiar la regla de aprobación.").input(z.object({ desde: z.number().int("Escribe un valor en pesos, sin decimales.").min(0).max(100_000_000_000, "El valor es demasiado alto.").nullable() })).mutation(async ({ ctx, input }) => {
    await db().query("UPDATE empresas SET aprobacion_desde = $2 WHERE id = $1", [ctx.empresaId, input.desde]);
    // Los documentos sin enviar que la regla cubre quedan marcados: aflojarla después no los libera.
    if (input.desde !== null) await db().query("UPDATE peticiones SET exige_aprobacion = true WHERE empresa_id = $1 AND estado = 'generado' AND valor >= $2 AND NOT exige_aprobacion", [ctx.empresaId, input.desde]);
    await audit({ actorId: ctx.user.id, action: "aprobacion.rule", detail: { empresa: ctx.empresaId, desde: input.desde } });
    return { ok: true };
  }),

  aprobarEnvios: aprueba.input(z.object({ ids: z.array(id).min(1).max(200) })).mutation(async ({ ctx, input }) => {
    const { rowCount } = await db().query(
      `UPDATE peticiones SET aprobado_at = now(), aprobado_por = $3
       WHERE id = ANY($1::int[]) AND empresa_id = $2 AND estado = 'generado' AND aprobado_at IS NULL AND ($4 OR creado_por IS DISTINCT FROM $3)`,
      [input.ids, ctx.empresaId, ctx.user.id, ctx.user.role === "superadmin"],
    );
    if (!rowCount) throw new TRPCError({ code: "FORBIDDEN", message: "No puedes aprobar documentos que tú mismo generaste, o ya estaban aprobados." });
    await audit({ actorId: ctx.user.id, action: "aprobacion.send", detail: { empresa: ctx.empresaId, peticiones: input.ids, aprobados: rowCount } });
    return { aprobados: rowCount };
  }),

  /** Cualquier cuenta de la empresa puede pedir que se pague un comparendo pendiente. */
  solicitarPago: empresaProcedure.input(z.object({ numero: z.string().trim().min(4).max(40).regex(/^[A-Za-z0-9-]+$/), motivo: texto(300) })).mutation(async ({ ctx, input }) => {
    const found = await db().query<{ valor: string | null }>("SELECT valor_pagar AS valor FROM cartera WHERE empresa_id = $1 AND numero = $2 AND figura", [ctx.empresaId, input.numero]);
    if (!found.rows[0]) throw new TRPCError({ code: "NOT_FOUND", message: "El comparendo no está pendiente." });
    const created = await db().query(
      `INSERT INTO solicitudes_pago (empresa_id, numero, valor, motivo, solicitado_por) SELECT $1, $2, $3, $4, $5
       WHERE NOT EXISTS (SELECT 1 FROM solicitudes_pago WHERE empresa_id = $1 AND numero = $2 AND estado IN ('pendiente', 'aprobada'))`,
      [ctx.empresaId, input.numero, found.rows[0].valor, input.motivo, ctx.user.id],
    );
    if (!created.rowCount) throw new TRPCError({ code: "CONFLICT", message: "Ese comparendo ya tiene una solicitud de pago." });
    await audit({ actorId: ctx.user.id, action: "pago.requested", detail: { empresa: ctx.empresaId, numero: input.numero } });
    return { ok: true };
  }),

  decidirPago: aprueba.input(z.object({ id, aprobar: z.boolean(), nota: texto(300) })).mutation(async ({ ctx, input }) => {
    const { rowCount } = await db().query(
      `UPDATE solicitudes_pago SET estado = $3, nota = $4, decidido_por = $5, decidido_at = now()
       WHERE id = $1 AND empresa_id = $2 AND estado = 'pendiente' AND ($6 OR solicitado_por IS DISTINCT FROM $5)`,
      [input.id, ctx.empresaId, input.aprobar ? "aprobada" : "rechazada", input.nota, ctx.user.id, ctx.user.role === "superadmin"],
    );
    if (!rowCount) throw new TRPCError({ code: "FORBIDDEN", message: "No puedes decidir una solicitud tuya, o ya fue decidida." });
    await audit({ actorId: ctx.user.id, action: "pago.decided", detail: { empresa: ctx.empresaId, solicitud: input.id, aprobada: input.aprobar } });
    return { ok: true };
  }),
});
