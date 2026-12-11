/**
 * Integraciones de una empresa: las claves con que su sistema consulta la plataforma y las direcciones a las que la
 * plataforma le avisa. Las administra quien administra la empresa. Una clave se muestra una sola vez, al crearla.
 */
import crypto from "node:crypto";
import { TRPCError } from "@trpc/server";
import { z } from "zod";
import { canManageUsers } from "@shared/roles";
import { destinoSeguro, entregar } from "./avisos";
import { audit, db } from "./db";
import { empresaProcedure, router } from "./trpc";

const id = z.number().int().positive().max(2_147_483_647);
const iso = (value: Date | null) => (value ? value.toISOString() : null);
export const huellaDe = (clave: string) => crypto.createHash("sha256").update(clave).digest("hex");
const MAX_CLAVES = 10, MAX_AVISOS = 5;

const gestor = empresaProcedure.use(({ ctx, next }) => {
  if (!canManageUsers(ctx.user.role)) throw new TRPCError({ code: "FORBIDDEN", message: "Tu cuenta no administra las integraciones." });
  return next();
});

export const integracionesRouter = router({
  estado: gestor.query(async ({ ctx }) => {
    const [claves, avisos] = await Promise.all([
      db().query<{ id: number; nombre: string; prefijo: string; escritura: boolean; creada: Date; uso: Date | null; revocada: Date | null; autor: string | null }>(
        `SELECT c.id, c.nombre, c.prefijo, c.escritura, c.created_at AS creada, c.ultimo_uso_at AS uso, c.revocada_at AS revocada, u.name AS autor
         FROM api_claves c LEFT JOIN users u ON u.id = c.creado_por WHERE c.empresa_id = $1 ORDER BY c.revocada_at IS NOT NULL, c.id DESC LIMIT 40`,
        [ctx.empresaId],
      ),
      db().query<{ id: number; url: string; activo: boolean; entregados: number; fallos: number; ok: Date | null; error: string | null; creado: Date }>(
        "SELECT id, url, activo, entregados, fallos, ultimo_ok_at AS ok, ultimo_error AS error, created_at AS creado FROM avisos WHERE empresa_id = $1 ORDER BY id",
        [ctx.empresaId],
      ),
    ]);
    return {
      claves: claves.rows.map(row => ({ ...row, creada: row.creada.toISOString(), uso: iso(row.uso), revocada: iso(row.revocada) })),
      avisos: avisos.rows.map(row => ({ ...row, ok: iso(row.ok), creado: row.creado.toISOString() })),
    };
  }),

  crearClave: gestor.input(z.object({ nombre: z.string().trim().min(3, "Escribe un nombre de al menos 3 letras.").max(60).refine(value => !value.includes("\u0000")), escritura: z.boolean().default(false) })).mutation(async ({ ctx, input }) => {
    const clave = `cmp_${crypto.randomBytes(30).toString("base64url")}`;
    const prefijo = clave.slice(0, 10);
    // Se cuenta y se crea en una sola orden, bajo un candado por empresa: diez clics a la vez no pasan el tope.
    const client = await db().connect();
    try {
      await client.query("BEGIN");
      await client.query("SELECT pg_advisory_xact_lock(7301020, $1)", [ctx.empresaId]);
      const vivas = await client.query<{ n: string }>("SELECT count(*) AS n FROM api_claves WHERE empresa_id = $1 AND revocada_at IS NULL", [ctx.empresaId]);
      if (Number(vivas.rows[0].n) >= MAX_CLAVES) throw new TRPCError({ code: "BAD_REQUEST", message: `La empresa ya tiene ${MAX_CLAVES} claves activas. Revoca una para crear otra.` });
      await client.query("INSERT INTO api_claves (empresa_id, nombre, prefijo, huella, escritura, creado_por) VALUES ($1, $2, $3, $4, $5, $6)", [ctx.empresaId, input.nombre, prefijo, huellaDe(clave), input.escritura, ctx.user.id]);
      await client.query("COMMIT");
    } catch (error) { await client.query("ROLLBACK").catch(() => undefined); throw error; } finally { client.release(); }
    await audit({ actorId: ctx.user.id, action: "api.key.created", detail: { empresa: ctx.empresaId, prefijo, escritura: input.escritura } });
    return { clave, prefijo };
  }),

  revocarClave: gestor.input(z.object({ id })).mutation(async ({ ctx, input }) => {
    const { rowCount } = await db().query("UPDATE api_claves SET revocada_at = now() WHERE id = $1 AND empresa_id = $2 AND revocada_at IS NULL", [input.id, ctx.empresaId]);
    if (!rowCount) throw new TRPCError({ code: "NOT_FOUND", message: "La clave no existe o ya estaba revocada." });
    await audit({ actorId: ctx.user.id, action: "api.key.revoked", detail: { empresa: ctx.empresaId, clave: input.id } });
    return { ok: true };
  }),

  /** Registra una dirección de avisos. El secreto para comprobar la firma se muestra una sola vez. */
  crearAviso: gestor.input(z.object({ url: z.string().trim().min(12).max(300).refine(value => !value.includes("\u0000")) })).mutation(async ({ ctx, input }) => {
    let destino: URL;
    try { destino = (await destinoSeguro(input.url)).url; } catch (error) { throw new TRPCError({ code: "BAD_REQUEST", message: (error as Error).message }); }
    const cuantos = await db().query<{ n: string }>("SELECT count(*) AS n FROM avisos WHERE empresa_id = $1", [ctx.empresaId]);
    if (Number(cuantos.rows[0].n) >= MAX_AVISOS) throw new TRPCError({ code: "BAD_REQUEST", message: `La empresa ya tiene ${MAX_AVISOS} direcciones de aviso.` });
    const secreto = crypto.randomBytes(32).toString("base64url");
    const created = await db().query("INSERT INTO avisos (empresa_id, url, secreto, creado_por) VALUES ($1, $2, $3, $4) ON CONFLICT DO NOTHING", [ctx.empresaId, destino.toString(), secreto, ctx.user.id]);
    if (!created.rowCount) throw new TRPCError({ code: "CONFLICT", message: "Esa dirección ya está registrada." });
    await audit({ actorId: ctx.user.id, action: "aviso.created", detail: { empresa: ctx.empresaId, host: destino.hostname } });
    return { secreto };
  }),

  /** Activa o pausa una dirección. Al reactivarla no se reenvía lo ocurrido mientras estuvo en pausa. */
  activarAviso: gestor.input(z.object({ id, activo: z.boolean() })).mutation(async ({ ctx, input }) => {
    const { rows } = await db().query<{ url: string }>("UPDATE avisos SET activo = $3, fallos = 0, desde = CASE WHEN $3 AND NOT activo THEN now() ELSE desde END WHERE id = $1 AND empresa_id = $2 RETURNING url", [input.id, ctx.empresaId, input.activo]);
    if (!rows[0]) throw new TRPCError({ code: "NOT_FOUND", message: "La dirección no existe." });
    // Pausar o reanudar cambia qué sale de la plataforma hacia otro sistema: queda en auditoría como crear o quitar.
    await audit({ actorId: ctx.user.id, action: input.activo ? "aviso.resumed" : "aviso.paused", detail: { empresa: ctx.empresaId, aviso: input.id, host: new URL(rows[0].url).hostname } });
    return { ok: true };
  }),

  quitarAviso: gestor.input(z.object({ id })).mutation(async ({ ctx, input }) => {
    const { rows } = await db().query<{ url: string }>("DELETE FROM avisos WHERE id = $1 AND empresa_id = $2 RETURNING url", [input.id, ctx.empresaId]);
    if (!rows[0]) throw new TRPCError({ code: "NOT_FOUND", message: "La dirección no existe." });
    await audit({ actorId: ctx.user.id, action: "aviso.deleted", detail: { empresa: ctx.empresaId, aviso: input.id, host: new URL(rows[0].url).hostname } });
    return { ok: true };
  }),

  /** Envía un aviso de prueba y dice si el otro sistema lo recibió. */
  probarAviso: gestor.input(z.object({ id })).mutation(async ({ ctx, input }) => {
    const { rows } = await db().query<{ url: string; secreto: string }>("SELECT url, secreto FROM avisos WHERE id = $1 AND empresa_id = $2", [input.id, ctx.empresaId]);
    if (!rows[0]) throw new TRPCError({ code: "NOT_FOUND", message: "La dirección no existe." });
    try {
      await entregar(rows[0].url, rows[0].secreto, JSON.stringify({ eventos: [{ tipo: "prueba", ocurrido: new Date().toISOString(), datos: { mensaje: "Aviso de prueba" } }] }));
      await db().query("UPDATE avisos SET ultimo_ok_at = now(), ultimo_error = NULL WHERE id = $1", [input.id]);
      return { ok: true, detalle: "" };
    } catch (error) {
      const detalle = String((error as Error).message).slice(0, 160);
      await db().query("UPDATE avisos SET ultimo_error = $2 WHERE id = $1", [input.id, detalle]);
      return { ok: false, detalle };
    }
  }),
});
