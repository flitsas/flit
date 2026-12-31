/** Resumen diario por correo: quién lo recibe y el envío de una prueba a la propia cuenta. */
import { TRPCError } from "@trpc/server";
import { z } from "zod";
import { canManageRole, type Role } from "@shared/roles";
import { correoConfigurado, enviar, resumen } from "./correo";
import { audit, db } from "./db";
import { tareasDe } from "./tareas";
import { empresaProcedure, managerProcedure, router } from "./trpc";

export const alertasRouter = router({
  /**
   * Cuentas a la vista de quien administra, con su interruptor del resumen. Cada quien cambia el suyo; el de otra
   * cuenta lo cambia quien puede administrarla (la misma regla de Usuarios: el administrador, solo las de rol usuario).
   */
  estado: managerProcedure.query(async ({ ctx }) => {
    const { rows } = await db().query<{ id: number; name: string; email: string; alertas: boolean; empresa: string | null; role: Role }>(
      `SELECT u.id, u.name, u.email, u.alertas, u.role, e.nombre AS empresa FROM users u LEFT JOIN empresas e ON e.id = u.empresa_id
       WHERE u.active AND ($1::int IS NULL OR u.empresa_id = $1) ORDER BY u.alertas DESC, lower(u.name)`,
      [ctx.user.empresaId],
    );
    const ultimo = await db().query<{ dia: string | null }>("SELECT to_char(max(dia), 'YYYY-MM-DD') AS dia FROM resumenes_enviados");
    return { configurado: correoConfigurado(), ultimo: ultimo.rows[0].dia, cuentas: rows.map(({ role, ...row }) => ({ ...row, editable: row.id === ctx.user.id || canManageRole(ctx.user.role, role) })) };
  }),

  cambiar: managerProcedure.input(z.object({ id: z.number().int().positive().max(2_147_483_647), recibe: z.boolean() })).mutation(async ({ ctx, input }) => {
    const { rows: [cuenta] } = await db().query<{ role: Role }>("SELECT role FROM users WHERE id = $1 AND active AND ($2::int IS NULL OR empresa_id = $2)", [input.id, ctx.user.empresaId]);
    if (!cuenta) throw new TRPCError({ code: "NOT_FOUND", message: "La cuenta no existe." });
    if (input.id !== ctx.user.id && !canManageRole(ctx.user.role, cuenta.role)) throw new TRPCError({ code: "FORBIDDEN", message: "Solo un superusuario cambia el resumen de esa cuenta." });
    await db().query("UPDATE users SET alertas = $2 WHERE id = $1", [input.id, input.recibe]);
    await audit({ actorId: ctx.user.id, action: "alertas.changed", detail: { cuenta: input.id, recibe: input.recibe } });
    return { ok: true };
  }),

  /** Envía a la propia cuenta el resumen de la empresa que se está viendo, tal como saldría hoy. */
  probar: empresaProcedure.mutation(async ({ ctx }) => {
    if (!correoConfigurado()) throw new TRPCError({ code: "PRECONDITION_FAILED", message: "El envío de correos no está disponible en este momento." });
    const empresa = (await db().query<{ id: number; nombre: string }>("SELECT id, nombre FROM empresas WHERE id = $1", [ctx.empresaId])).rows[0];
    const tareas = await tareasDe(ctx.empresaId, true);
    if (tareas.length === 0) throw new TRPCError({ code: "PRECONDITION_FAILED", message: "Hoy no hay nada por atender en esta empresa, así que no habría resumen." });
    try {
      await enviar(ctx.user.email, resumen(empresa, tareas));
    } catch (error) {
      console.warn("[correo] no se envió la prueba:", (error as { code?: string }).code ?? (error as Error).name);
      throw new TRPCError({ code: "INTERNAL_SERVER_ERROR", message: "No fue posible enviar el correo." });
    }
    await audit({ actorId: ctx.user.id, action: "alertas.tested", detail: { empresa: ctx.empresaId } });
    return { enviado: ctx.user.email, tareas: tareas.length };
  }),
});
