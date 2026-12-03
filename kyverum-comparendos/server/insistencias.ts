/** Registro de la insistencia de un derecho de petición vencido sin respuesta. */
import { TRPCError } from "@trpc/server";
import { z } from "zod";
import { esDiaReal } from "@shared/fechas";
import { CANALES } from "@shared/argumentos";
import { canManageUsers } from "@shared/roles";
import { audit, db } from "./db";
import { empresaProcedure, router } from "./trpc";

const hoyBogota = () => new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());

export const insistenciasRouter = router({
  /** Registra que se envió la insistencia: queda como un nuevo envío en la línea de tiempo de cada comparendo. */
  registrar: empresaProcedure
    .input(z.object({ id: z.number().int().positive().max(2_147_483_647), fecha: z.string().refine(value => esDiaReal(value), "Escribe una fecha válida para el envío."), canal: z.enum(CANALES), radicado: z.string().trim().max(60).default("") }))
    .mutation(async ({ ctx, input }) => {
      if (!canManageUsers(ctx.user.role)) throw new TRPCError({ code: "FORBIDDEN", message: "Tu cuenta no puede registrar envíos." });
      if (input.fecha > hoyBogota()) throw new TRPCError({ code: "BAD_REQUEST", message: "La fecha del envío no puede ser futura." });
      const client = await db().connect();
      try {
        await client.query("BEGIN");
        const found = await client.query<{ id: number }>(
          "SELECT id FROM peticiones WHERE id = $1 AND empresa_id = $2 AND estado = 'enviado' AND respuesta_at IS NULL AND $3::date > (enviado_at AT TIME ZONE 'America/Bogota')::date FOR UPDATE",
          [input.id, ctx.empresaId, input.fecha],
        );
        if (!found.rows[0]) throw new TRPCError({ code: "BAD_REQUEST", message: "Solo se insiste en una petición enviada y sin respuesta, con fecha posterior al envío." });
        const nueva = await client.query("INSERT INTO peticion_insistencias (peticion_id, fecha, canal, registrado_por, radicado) VALUES ($1, $2, $3, $4, NULLIF($5, '')) ON CONFLICT (peticion_id, fecha) DO NOTHING", [input.id, input.fecha, input.canal, ctx.user.id, input.radicado]);
        if (!nueva.rowCount) throw new TRPCError({ code: "CONFLICT", message: "Esa insistencia ya estaba registrada con esa fecha." });
        const envios = await client.query(
          `INSERT INTO envios (comparendo_id, fecha_envio)
           SELECT c.id, ($2::date + time '12:00') AT TIME ZONE 'America/Bogota' FROM comparendos c JOIN derechos_peticion d ON d.id = c.derecho_id WHERE d.peticion_id = $1
           ON CONFLICT (comparendo_id, fecha_envio) DO NOTHING`,
          [input.id, input.fecha],
        );
        // La auditoría va en la misma conexión: pedir otra mientras se retiene esta puede agotar el grupo.
        await audit({ actorId: ctx.user.id, action: "peticion.insisted", detail: { empresa: ctx.empresaId, peticion: input.id } }, client);
        await client.query("COMMIT");
        return { comparendos: envios.rowCount ?? 0 };
      } catch (error) {
        await client.query("ROLLBACK").catch(() => undefined);
        throw error;
      } finally {
        client.release();
      }
    }),
});
