/**
 * Vencimientos del seguro obligatorio y de la revisión técnico-mecánica de la flota: la empresa los carga desde un
 * archivo o los corrige vehículo por vehículo, y la plataforma avisa de lo vencido y de lo que vence pronto.
 */
import { TRPCError } from "@trpc/server";
import { z } from "zod";
import { esDiaReal } from "@shared/fechas";
import { AVISO_DIAS } from "@shared/vencimientos";
import { audit, db } from "./db";
import { empresaProcedure, gestionProcedure, router } from "./trpc";

const dia = z.string().refine(value => esDiaReal(value, "2000-01-01", "2100-12-31"), "La fecha no es válida.").nullable();
export const HOY = "(now() AT TIME ZONE 'America/Bogota')::date";
/** Condiciones sobre un vehículo `v`: algún documento vencido, alguno por vencer (y ninguno vencido), o sin ningún dato. */
export const DOCUMENTOS = {
  vencidos: `(v.soat_vence < ${HOY} OR v.rtm_vence < ${HOY})`,
  por_vencer: `(NOT (coalesce(v.soat_vence < ${HOY}, false) OR coalesce(v.rtm_vence < ${HOY}, false)) AND (v.soat_vence <= ${HOY} + ${AVISO_DIAS} OR v.rtm_vence <= ${HOY} + ${AVISO_DIAS}))`,
  sin_dato: "(v.soat_vence IS NULL AND v.rtm_vence IS NULL)",
  otro_propietario: "(v.documentos_resultado = 'otro_propietario')",
} as const;

export const vencimientosRouter = router({
  /** Cuántos vehículos hay en cada situación; alimenta los filtros de la flota. */
  resumen: empresaProcedure.query(async ({ ctx }) => {
    const { rows } = await db().query<Record<string, string | Date | null>>(
      `SELECT count(*) FILTER (WHERE ${DOCUMENTOS.vencidos}) AS vencidos, count(*) FILTER (WHERE ${DOCUMENTOS.por_vencer}) AS "porVencer", count(*) FILTER (WHERE ${DOCUMENTOS.sin_dato}) AS "sinDato",
              count(*) FILTER (WHERE v.soat_vence IS NOT NULL) AS "conSoat", count(*) FILTER (WHERE v.rtm_vence IS NOT NULL) AS "conRtm", count(*) AS total, max(v.documentos_at) AS cargado, count(*) FILTER (WHERE v.documentos_verificado_at IS NOT NULL) AS verificados, count(*) FILTER (WHERE v.documentos_resultado = 'otro_propietario') AS "otroPropietario"
       FROM vehiculos v WHERE v.empresa_id = $1`,
      [ctx.empresaId],
    );
    const r = rows[0];
    return { vencidos: Number(r.vencidos), porVencer: Number(r.porVencer), sinDato: Number(r.sinDato), conSoat: Number(r.conSoat), conRtm: Number(r.conRtm), total: Number(r.total), verificados: Number(r.verificados), otroPropietario: Number(r.otroPropietario), cargado: r.cargado ? (r.cargado as Date).toISOString() : null, avisoDias: AVISO_DIAS };
  }),

  /** Carga por tandas desde un archivo. Una fecha vacía no borra la que ya estaba. */
  cargar: gestionProcedure
    .input(z.object({ filas: z.array(z.object({ placa: z.string().regex(/^[A-Z0-9]{5,7}$/), soat: dia, rtm: dia })).min(1).max(2000), agregar: z.boolean().default(false) }))
    .mutation(async ({ ctx, input }) => {
      const datos = JSON.stringify(input.filas);
      const tabla = "jsonb_to_recordset($2::jsonb) AS x(placa text, soat text, rtm text)";
      let agregados = 0;
      if (input.agregar) {
        const added = await db().query(`INSERT INTO vehiculos (empresa_id, placa) SELECT DISTINCT $1::int, x.placa FROM ${tabla} ON CONFLICT DO NOTHING`, [ctx.empresaId, datos]);
        agregados = added.rowCount ?? 0;
      }
      const updated = await db().query(
        `UPDATE vehiculos v SET soat_vence = coalesce(x.soat::date, v.soat_vence), rtm_vence = coalesce(x.rtm::date, v.rtm_vence), documentos_at = now(), documentos_origen = 'empresa'
         FROM (SELECT DISTINCT ON (placa) placa, soat, rtm FROM ${tabla}) x WHERE v.empresa_id = $1 AND v.placa = x.placa`,
        [ctx.empresaId, datos],
      );
      const actualizados = updated.rowCount ?? 0;
      await audit({ actorId: ctx.user.id, action: "flota.vencimientos.cargados", detail: { empresa: ctx.empresaId, recibidas: input.filas.length, actualizados, agregados } });
      return { recibidas: input.filas.length, actualizados, agregados, fuera: new Set(input.filas.map(item => item.placa)).size - actualizados };
    }),

  /** Corrige las fechas de un vehículo. Aquí una fecha vacía sí la borra. */
  editar: gestionProcedure.input(z.object({ id: z.number().int().positive().max(2_147_483_647), soat: dia, rtm: dia })).mutation(async ({ ctx, input }) => {
    const { rowCount } = await db().query("UPDATE vehiculos SET soat_vence = $3::date, rtm_vence = $4::date, documentos_at = now(), documentos_origen = 'empresa' WHERE id = $1 AND empresa_id = $2", [input.id, ctx.empresaId, input.soat, input.rtm]);
    if (!rowCount) throw new TRPCError({ code: "NOT_FOUND", message: "El vehículo no existe." });
    await audit({ actorId: ctx.user.id, action: "flota.vencimientos.editados", detail: { empresa: ctx.empresaId, vehiculo: input.id } });
    return { ok: true };
  }),
});
