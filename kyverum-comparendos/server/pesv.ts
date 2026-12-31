/**
 * Plan Estratégico de Seguridad Vial de la organización: su nivel, el avance de los 24 pasos por año, metas, plan
 * anual, hallazgos y los 13 indicadores mínimos. Los que dependen de datos que ya tiene la plataforma (siniestros,
 * kilometraje, metas, plan, auditoría) los calcula el sistema; los demás se registran a mano por periodo.
 */
import { TRPCError } from "@trpc/server";
import type { Express } from "express";
import { z } from "zod";
import {
  ESTADOS_PASO, INDICADORES, NIVEL_PESV_TEXTO, NIVELES_PERDIDA, ORIGENES_HALLAZGO, PASOS, TIPOS_ACTIVIDAD,
  nivelPesv, pasoAplica, porcentaje, tasaSiniestros, type Misionalidad, type NivelPesv,
} from "@shared/pesv";
import { esDiaReal } from "@shared/fechas";
import { oraciones } from "@shared/textos";
import { audit, db } from "./db";
import { contexto, seguro } from "./exportar";
import { cover, finish, heading, money, number, open, paragraph, table, tiles } from "./informes";
import { empresaProcedure, gestionProcedure, router } from "./trpc";

const hoyBogota = () => new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());
const anioActual = () => Number(hoyBogota().slice(0, 4));
const anio = z.number().int().min(2022).max(2100);
const id = z.number().int().positive().max(2_147_483_647);
const dia = z.string().refine(value => esDiaReal(value, "2022-01-01", "2100-12-31"), "La fecha no es válida.");
const texto = (max: number, campo: string) => z.string().optional().transform(value => value?.trim() ?? "").pipe(z.string().max(max, `${campo} puede tener máximo ${max} caracteres.`)).transform(value => value || null);
const obligatorio = (max: number, campo: string) => z.string().trim().min(3, `Escribe ${campo}.`).max(max, `${campo[0].toUpperCase()}${campo.slice(1)} puede tener máximo ${max} caracteres.`);
const n = (value: string | number | null | undefined) => Number(value ?? 0);

/** Configuración, tamaño y nivel del PESV de una empresa. */
export async function situacionPesv(empresaId: number) {
  const [{ rows: [cfg] }, { rows: [flota] }] = await Promise.all([
    db().query<{ misionalidad: number; conductores: number; colaboradores: number; contratistas: number; vehiculos: number | null; cargo: string | null }>(
      "SELECT misionalidad, conductores, colaboradores, contratistas, vehiculos, cargo_lider AS cargo FROM pesv_config WHERE empresa_id = $1", [empresaId]),
    db().query<{ n: string; codigos: string }>(
      "SELECT (SELECT count(*) FROM vehiculos WHERE empresa_id = $1 AND estado_activo IN ('activo', 'por_aclarar')) AS n, (SELECT count(*) FROM conductores WHERE empresa_id = $1) AS codigos", [empresaId]),
  ]);
  const misionalidad = (cfg?.misionalidad ?? 2) as Misionalidad;
  const vehiculos = cfg?.vehiculos ?? n(flota.n);
  const conductores = cfg?.conductores || n(flota.codigos);
  return {
    configurado: Boolean(cfg), misionalidad, vehiculos, vehiculosFlota: n(flota.n), vehiculosPropios: cfg?.vehiculos ?? null, conductores,
    colaboradores: cfg?.colaboradores ?? 0, contratistas: cfg?.contratistas ?? 0, cargoLider: cfg?.cargo ?? null,
    nivel: nivelPesv(misionalidad, vehiculos, conductores),
  };
}

/** Los 13 indicadores de un año: por trimestre y en el año, calculados o tomados de lo registrado a mano. */
export async function indicadoresDe(empresaId: number, a: number, nivel: NivelPesv | null) {
  const hoy = hoyBogota();
  const desdeAnio = `${a}-01-01`, hastaAnio = `${a + 1}-01-01`;
  const [siniestros, km, metas, actividades, hallazgos, mediciones] = await Promise.all([
    db().query<{ t: number; tipo: string; n: string; costo: string }>(
      `SELECT extract(quarter FROM ocurrido)::int AS t, tipo, count(*) AS n, sum(coalesce(costo_directo, 0) + coalesce(costo_indirecto, 0)) AS costo
       FROM siniestros WHERE empresa_id = $1 AND ocurrido >= $2 AND ocurrido < $3 AND tipo <> 'hurto' GROUP BY 1, 2`, [empresaId, desdeAnio, hastaAnio]),
    // Kilómetros por trimestre: por vehículo, la última lectura del trimestre menos la última anterior a él (o la primera del trimestre).
    db().query<{ t: number; km: string }>(
      `SELECT t, sum(greatest(fin - inicio, 0)) AS km FROM (
         SELECT q.t, l.placa,
                max(l.kilometraje) FILTER (WHERE l.leido < q.hasta) AS fin,
                coalesce(max(l.kilometraje) FILTER (WHERE l.leido < q.desde), min(l.kilometraje) FILTER (WHERE l.leido >= q.desde AND l.leido < q.hasta)) AS inicio,
                bool_or(l.leido >= q.desde AND l.leido < q.hasta) AS dentro
         FROM (SELECT t, make_date($2, (t - 1) * 3 + 1, 1) AS desde, (make_date($2, (t - 1) * 3 + 1, 1) + interval '3 months')::date AS hasta FROM generate_series(1, 4) AS t) q
         JOIN lecturas_odometro l ON l.empresa_id = $1 AND l.leido < q.hasta
         GROUP BY q.t, l.placa) x WHERE dentro GROUP BY t`, [empresaId, a]),
    db().query<{ definidas: string; alcanzadas: string }>("SELECT count(*) AS definidas, count(*) FILTER (WHERE alcanzada) AS alcanzadas FROM pesv_metas WHERE empresa_id = $1 AND anio = $2", [empresaId, a]),
    db().query<{ tipo: string; t: number; programadas: string; ejecutadas: string }>(
      `SELECT tipo, extract(quarter FROM programada)::int AS t, count(*) FILTER (WHERE programada <= $3) AS programadas, count(*) FILTER (WHERE programada <= $3 AND ejecutada IS NOT NULL) AS ejecutadas
       FROM pesv_actividades WHERE empresa_id = $1 AND anio = $2 GROUP BY 1, 2`, [empresaId, a, hoy]),
    db().query<{ identificadas: string; cerradas: string }>("SELECT count(*) AS identificadas, count(*) FILTER (WHERE cerrado IS NOT NULL) AS cerradas FROM pesv_hallazgos WHERE empresa_id = $1 AND anio = $2 AND origen = 'auditoria'", [empresaId, a]),
    db().query<{ indicador: number; periodo: string; numerador: string; denominador: string | null; nota: string | null }>("SELECT indicador, periodo, numerador, denominador, nota FROM pesv_mediciones WHERE empresa_id = $1 AND anio = $2", [empresaId, a]),
  ]);
  const kmDe = (t?: number) => km.rows.filter(row => t === undefined || row.t === t).reduce((s, row) => s + n(row.km), 0);
  const sinDe = (t?: number, tipo?: string) => siniestros.rows.filter(row => (t === undefined || row.t === t) && (!tipo || row.tipo === tipo));
  const actDe = (tipos: readonly string[] | null, t?: number) => {
    const filas = actividades.rows.filter(row => (!tipos || tipos.includes(row.tipo)) && (t === undefined || row.t === t));
    return { ejecutadas: filas.reduce((s, row) => s + n(row.ejecutadas), 0), programadas: filas.reduce((s, row) => s + n(row.programadas), 0) };
  };
  type Valor = { periodo: string; valor: number | null; detalle: string };
  const calculado = (ind: number): Valor[] => {
    const periodos: (number | undefined)[] = [1, 2, 3, 4, undefined];
    const etiqueta = (t?: number) => (t ? `T${t}` : "A");
    if (ind === 1) return periodos.map(t => {
      const total = sinDe(t).reduce((s, row) => s + n(row.n), 0), k = kmDe(t);
      const porNivel = NIVELES_PERDIDA.map(item => `${item.texto.toLowerCase()} ${sinDe(t, item.clave).reduce((s, row) => s + n(row.n), 0)}`).join(", ");
      return { periodo: etiqueta(t), valor: tasaSiniestros(total, k), detalle: k > 0 ? `${total} siniestros en ${k.toLocaleString("es-CO")} km (${porNivel})` : `${total} siniestros; sin kilometraje registrado no se puede calcular la tasa` };
    });
    if (ind === 2) return periodos.map(t => {
      const filas = sinDe(t);
      return { periodo: etiqueta(t), valor: filas.reduce((s, row) => s + n(row.costo), 0), detalle: NIVELES_PERDIDA.map(item => `${item.texto.toLowerCase()} ${money(sinDe(t, item.clave).reduce((s, row) => s + n(row.costo), 0))}`).join(", ") };
    });
    if (ind === 4) { const m = metas.rows[0]; return [{ periodo: "A", valor: porcentaje(n(m.alcanzadas), n(m.definidas)), detalle: `${n(m.alcanzadas)} de ${n(m.definidas)} metas alcanzadas` }]; }
    const plan = (tipos: readonly string[] | null, que: string) => periodos.map(t => { const r = actDe(tipos, t); return { periodo: etiqueta(t), valor: porcentaje(r.ejecutadas, r.programadas), detalle: `${r.ejecutadas} de ${r.programadas} ${que} programadas a la fecha` }; });
    if (ind === 5) return plan(null, "actividades");
    if (ind === 10) return plan(["mantenimiento"], "actividades de mantenimiento preventivo");
    if (ind === 11) return plan(["formacion"], "capacitaciones");
    if (ind === 13) { const h = hallazgos.rows[0]; return [{ periodo: "A", valor: porcentaje(n(h.cerradas), n(h.identificadas)), detalle: `${n(h.cerradas)} de ${n(h.identificadas)} no conformidades de auditoría cerradas` }]; }
    return [];
  };
  return INDICADORES.map(ind => {
    const manuales = mediciones.rows.filter(row => row.indicador === ind.n).map(row => ({
      periodo: row.periodo, numerador: n(row.numerador), denominador: row.denominador === null ? null : n(row.denominador), nota: row.nota,
      valor: ind.unidad === "%" ? (row.denominador === null ? null : porcentaje(n(row.numerador), n(row.denominador))) : n(row.numerador),
    }));
    return { ...ind, aplica: nivel !== null && ind.niveles.includes(nivel), valores: ind.fuente === "sistema" ? calculado(ind.n) : [], manuales };
  });
}

/** Infracciones del año por código, de los vehículos de la organización (paso 20, literal k del reporte anual). */
export async function infraccionesDe(empresaId: number, a: number) {
  const { rows } = await db().query<{ codigo: string | null; descripcion: string | null; n: string; conductor: string; valor: string }>(
    `SELECT k.codigo_infraccion AS codigo, min(k.descripcion_infraccion) AS descripcion, count(*) AS n,
            count(*) FILTER (WHERE EXISTS (SELECT 1 FROM asignaciones s WHERE s.empresa_id = k.empresa_id AND s.placa = k.placa AND s.desde <= k.fecha_comparendo AND (s.hasta IS NULL OR k.fecha_comparendo <= s.hasta))) AS conductor,
            sum(coalesce(k.valor_infraccion, k.valor, 0)) AS valor
     FROM cartera k WHERE k.empresa_id = $1 AND k.fecha_comparendo >= make_date($2, 1, 1) AND k.fecha_comparendo < make_date($2 + 1, 1, 1)
     GROUP BY 1 ORDER BY count(*) DESC, 1`, [empresaId, a]);
  return rows.map(row => ({ codigo: row.codigo ?? "Sin código", descripcion: oraciones(row.descripcion), n: n(row.n), conConductor: n(row.conductor), valor: n(row.valor) }));
}

async function pasosDe(empresaId: number, a: number, nivel: NivelPesv | null) {
  const { rows } = await db().query<{ paso: number; estado: string; evidencia: string | null; responsable: string | null; revisado: string | null }>(
    "SELECT paso, estado, evidencia, responsable, to_char(revisado, 'YYYY-MM-DD') AS revisado FROM pesv_pasos WHERE empresa_id = $1 AND anio = $2", [empresaId, a]);
  return PASOS.map(paso => {
    const fila = rows.find(row => row.paso === paso.n);
    const aplica = pasoAplica(paso.n, nivel);
    return { ...paso, aplica, estado: (fila?.estado ?? (aplica ? "pendiente" : "no_aplica")) as (typeof ESTADOS_PASO)[number], evidencia: fila?.evidencia ?? null, responsable: fila?.responsable ?? null, revisado: fila?.revisado ?? null };
  });
}

export const pesvRouter = router({
  /** Todo lo del PESV de un año: nivel, avance de los pasos, metas, plan, hallazgos y conteos. */
  tablero: empresaProcedure.input(z.object({ anio: anio.optional() })).query(async ({ ctx, input }) => {
    const a = input.anio ?? anioActual();
    const sit = await situacionPesv(ctx.empresaId);
    const [pasos, metas, actividades, hallazgos] = await Promise.all([
      pasosDe(ctx.empresaId, a, sit.nivel),
      db().query<{ id: number; descripcion: string; indicador: number | null; alcanzada: boolean | null }>("SELECT id, descripcion, indicador, alcanzada FROM pesv_metas WHERE empresa_id = $1 AND anio = $2 ORDER BY id", [ctx.empresaId, a]),
      db().query<{ id: number; paso: number | null; tipo: string; descripcion: string; responsable: string | null; programada: string; ejecutada: string | null }>(
        "SELECT id, paso, tipo, descripcion, responsable, to_char(programada, 'YYYY-MM-DD') AS programada, to_char(ejecutada, 'YYYY-MM-DD') AS ejecutada FROM pesv_actividades WHERE empresa_id = $1 AND anio = $2 ORDER BY programada, id", [ctx.empresaId, a]),
      db().query<{ id: number; origen: string; descripcion: string; accion: string | null; responsable: string | null; vence: string | null; cerrado: string | null }>(
        "SELECT id, origen, descripcion, accion, responsable, to_char(vence, 'YYYY-MM-DD') AS vence, to_char(cerrado, 'YYYY-MM-DD') AS cerrado FROM pesv_hallazgos WHERE empresa_id = $1 AND anio = $2 ORDER BY cerrado NULLS FIRST, vence NULLS LAST, id", [ctx.empresaId, a]),
    ]);
    const aplicables = pasos.filter(paso => paso.aplica && paso.estado !== "no_aplica");
    const hoy = hoyBogota();
    return {
      anio: a, hoy, ...sit, pasos,
      avance: { cumplidos: aplicables.filter(paso => paso.estado === "cumplido").length, enCurso: aplicables.filter(paso => paso.estado === "en_curso").length, aplicables: aplicables.length },
      metas: metas.rows, actividades: actividades.rows, hallazgos: hallazgos.rows,
      atrasadas: actividades.rows.filter(row => !row.ejecutada && row.programada < hoy).length,
      hallazgosAbiertos: hallazgos.rows.filter(row => !row.cerrado).length,
      hallazgosVencidos: hallazgos.rows.filter(row => !row.cerrado && row.vence !== null && row.vence < hoy).length,
    };
  }),

  indicadores: empresaProcedure.input(z.object({ anio: anio.optional() })).query(async ({ ctx, input }) => {
    const a = input.anio ?? anioActual();
    const sit = await situacionPesv(ctx.empresaId);
    return { anio: a, nivel: sit.nivel, indicadores: await indicadoresDe(ctx.empresaId, a, sit.nivel) };
  }),

  infracciones: empresaProcedure.input(z.object({ anio: anio.optional() })).query(async ({ ctx, input }) => infraccionesDe(ctx.empresaId, input.anio ?? anioActual())),

  guardarConfig: gestionProcedure.input(z.object({
    misionalidad: z.union([z.literal(1), z.literal(2)]),
    conductores: z.number().int().min(0).max(1_000_000), colaboradores: z.number().int().min(0).max(1_000_000), contratistas: z.number().int().min(0).max(1_000_000),
    vehiculos: z.number().int().min(0).max(1_000_000).nullable(), cargoLider: texto(120, "El cargo del líder"),
  })).mutation(async ({ ctx, input }) => {
    await db().query(
      `INSERT INTO pesv_config (empresa_id, misionalidad, conductores, colaboradores, contratistas, vehiculos, cargo_lider, updated_by) VALUES ($1, $2, $3, $4, $5, $6, $7, $8)
       ON CONFLICT (empresa_id) DO UPDATE SET misionalidad = excluded.misionalidad, conductores = excluded.conductores, colaboradores = excluded.colaboradores, contratistas = excluded.contratistas,
         vehiculos = excluded.vehiculos, cargo_lider = excluded.cargo_lider, updated_by = excluded.updated_by, updated_at = now()`,
      [ctx.empresaId, input.misionalidad, input.conductores, input.colaboradores, input.contratistas, input.vehiculos, input.cargoLider, ctx.user.id]);
    await audit({ actorId: ctx.user.id, action: "pesv.config", detail: { empresa: ctx.empresaId, misionalidad: input.misionalidad } });
    return { ok: true };
  }),

  guardarPaso: gestionProcedure.input(z.object({ anio, paso: z.number().int().min(1).max(24), estado: z.enum(ESTADOS_PASO), evidencia: texto(600, "La evidencia"), responsable: texto(120, "El responsable"), revisado: dia.nullable() }))
    .mutation(async ({ ctx, input }) => {
      await db().query(
        `INSERT INTO pesv_pasos (empresa_id, anio, paso, estado, evidencia, responsable, revisado, updated_by) VALUES ($1, $2, $3, $4, $5, $6, $7, $8)
         ON CONFLICT (empresa_id, anio, paso) DO UPDATE SET estado = excluded.estado, evidencia = excluded.evidencia, responsable = excluded.responsable, revisado = excluded.revisado, updated_by = excluded.updated_by, updated_at = now()`,
        [ctx.empresaId, input.anio, input.paso, input.estado, input.evidencia, input.responsable, input.revisado, ctx.user.id]);
      await audit({ actorId: ctx.user.id, action: "pesv.paso", detail: { empresa: ctx.empresaId, anio: input.anio, paso: input.paso, estado: input.estado } });
      return { ok: true };
    }),

  crearMeta: gestionProcedure.input(z.object({ anio, descripcion: obligatorio(300, "la meta"), indicador: z.number().int().min(1).max(13).nullable() })).mutation(async ({ ctx, input }) => {
    const { rows } = await db().query<{ id: number }>("INSERT INTO pesv_metas (empresa_id, anio, descripcion, indicador) VALUES ($1, $2, $3, $4) RETURNING id", [ctx.empresaId, input.anio, input.descripcion, input.indicador]);
    await audit({ actorId: ctx.user.id, action: "pesv.meta", detail: { empresa: ctx.empresaId, meta: rows[0].id } });
    return rows[0];
  }),
  marcarMeta: gestionProcedure.input(z.object({ id, alcanzada: z.boolean().nullable() })).mutation(async ({ ctx, input }) => {
    const { rowCount } = await db().query("UPDATE pesv_metas SET alcanzada = $3 WHERE empresa_id = $1 AND id = $2", [ctx.empresaId, input.id, input.alcanzada]);
    if (!rowCount) throw new TRPCError({ code: "NOT_FOUND", message: "Esa meta ya no existe." });
    return { ok: true };
  }),

  crearActividad: gestionProcedure.input(z.object({ anio, paso: z.number().int().min(1).max(24).nullable(), tipo: z.enum(TIPOS_ACTIVIDAD), descripcion: obligatorio(300, "la actividad"), responsable: texto(120, "El responsable"), programada: dia })
    .refine(item => item.programada.startsWith(String(item.anio)), { message: "La fecha programada debe ser del año del plan.", path: ["programada"] }))
    .mutation(async ({ ctx, input }) => {
      const { rows } = await db().query<{ id: number }>("INSERT INTO pesv_actividades (empresa_id, anio, paso, tipo, descripcion, responsable, programada) VALUES ($1, $2, $3, $4, $5, $6, $7) RETURNING id",
        [ctx.empresaId, input.anio, input.paso, input.tipo, input.descripcion, input.responsable, input.programada]);
      await audit({ actorId: ctx.user.id, action: "pesv.actividad", detail: { empresa: ctx.empresaId, actividad: rows[0].id } });
      return rows[0];
    }),
  ejecutarActividad: gestionProcedure.input(z.object({ id, ejecutada: dia.nullable() })).mutation(async ({ ctx, input }) => {
    if (input.ejecutada && input.ejecutada > hoyBogota()) throw new TRPCError({ code: "BAD_REQUEST", message: "La fecha de ejecución no puede ser futura." });
    const { rowCount } = await db().query("UPDATE pesv_actividades SET ejecutada = $3 WHERE empresa_id = $1 AND id = $2", [ctx.empresaId, input.id, input.ejecutada]);
    if (!rowCount) throw new TRPCError({ code: "NOT_FOUND", message: "Esa actividad ya no existe." });
    await audit({ actorId: ctx.user.id, action: "pesv.actividad_ejecutada", detail: { empresa: ctx.empresaId, actividad: input.id, ejecutada: input.ejecutada } });
    return { ok: true };
  }),

  guardarMedicion: gestionProcedure.input(z.object({ anio, indicador: z.number().int().min(1).max(13), periodo: z.string().regex(/^(A|T[1-4]|M(0[1-9]|1[0-2]))$/, "El periodo no es válido."), numerador: z.number().min(0).max(1e13), denominador: z.number().min(0).max(1e13).nullable(), nota: texto(300, "La nota") }))
    .mutation(async ({ ctx, input }) => {
      const ind = INDICADORES[input.indicador - 1];
      if (ind.fuente === "sistema") throw new TRPCError({ code: "BAD_REQUEST", message: "Este indicador lo calcula el sistema con los datos de la plataforma." });
      if (ind.unidad === "%" && (input.denominador === null || input.denominador === 0)) throw new TRPCError({ code: "BAD_REQUEST", message: "Indica el denominador: sin él no se puede calcular el porcentaje." });
      if (ind.unidad === "%" && input.numerador > input.denominador!) throw new TRPCError({ code: "BAD_REQUEST", message: "El numerador no puede ser mayor que el denominador." });
      await db().query(
        `INSERT INTO pesv_mediciones (empresa_id, anio, indicador, periodo, numerador, denominador, nota, updated_by) VALUES ($1, $2, $3, $4, $5, $6, $7, $8)
         ON CONFLICT (empresa_id, anio, indicador, periodo) DO UPDATE SET numerador = excluded.numerador, denominador = excluded.denominador, nota = excluded.nota, updated_by = excluded.updated_by, updated_at = now()`,
        [ctx.empresaId, input.anio, input.indicador, input.periodo, input.numerador, input.denominador, input.nota, ctx.user.id]);
      await audit({ actorId: ctx.user.id, action: "pesv.medicion", detail: { empresa: ctx.empresaId, anio: input.anio, indicador: input.indicador, periodo: input.periodo } });
      return { ok: true };
    }),

  crearHallazgo: gestionProcedure.input(z.object({ anio, origen: z.enum(ORIGENES_HALLAZGO), descripcion: obligatorio(400, "el hallazgo"), accion: texto(400, "La acción"), responsable: texto(120, "El responsable"), vence: dia.nullable() }))
    .mutation(async ({ ctx, input }) => {
      const { rows } = await db().query<{ id: number }>("INSERT INTO pesv_hallazgos (empresa_id, anio, origen, descripcion, accion, responsable, vence) VALUES ($1, $2, $3, $4, $5, $6, $7) RETURNING id",
        [ctx.empresaId, input.anio, input.origen, input.descripcion, input.accion, input.responsable, input.vence]);
      await audit({ actorId: ctx.user.id, action: "pesv.hallazgo", detail: { empresa: ctx.empresaId, hallazgo: rows[0].id, origen: input.origen } });
      return rows[0];
    }),
  cerrarHallazgo: gestionProcedure.input(z.object({ id, cerrado: dia.nullable() })).mutation(async ({ ctx, input }) => {
    if (input.cerrado && input.cerrado > hoyBogota()) throw new TRPCError({ code: "BAD_REQUEST", message: "La fecha de cierre no puede ser futura." });
    const { rowCount } = await db().query("UPDATE pesv_hallazgos SET cerrado = $3 WHERE empresa_id = $1 AND id = $2", [ctx.empresaId, input.id, input.cerrado]);
    if (!rowCount) throw new TRPCError({ code: "NOT_FOUND", message: "Ese hallazgo ya no existe." });
    await audit({ actorId: ctx.user.id, action: "pesv.hallazgo_cerrado", detail: { empresa: ctx.empresaId, hallazgo: input.id, cerrado: input.cerrado } });
    return { ok: true };
  }),

  /** Quita una meta, una actividad o un hallazgo registrado por error. */
  quitar: gestionProcedure.input(z.object({ que: z.enum(["meta", "actividad", "hallazgo"]), id })).mutation(async ({ ctx, input }) => {
    const tabla = { meta: "pesv_metas", actividad: "pesv_actividades", hallazgo: "pesv_hallazgos" }[input.que];
    const { rowCount } = await db().query(`DELETE FROM ${tabla} WHERE empresa_id = $1 AND id = $2`, [ctx.empresaId, input.id]);
    if (!rowCount) throw new TRPCError({ code: "NOT_FOUND", message: "Ya no existe." });
    await audit({ actorId: ctx.user.id, action: `pesv.${input.que}_quitada`, detail: { empresa: ctx.empresaId, id: input.id } });
    return { ok: true };
  }),
});

/** Borrador del reporte anual de autogestión (paso 20): lo que pide el formulario, listo para que una persona lo cargue. */
export function registerPesv(app: Express) {
  app.get("/api/pesv/reporte/:anio.pdf", seguro(async (req, res) => {
    const c = await contexto(req, res);
    if (!c) return;
    const a = Number(req.params.anio);
    if (!Number.isInteger(a) || a < 2022 || a > 2100) { res.status(404).type("text").send("El año no es válido."); return; }
    const sit = await situacionPesv(c.empresaId);
    const [pasos, indicadores, infracciones, metas] = await Promise.all([
      pasosDe(c.empresaId, a, sit.nivel), indicadoresDe(c.empresaId, a, sit.nivel), infraccionesDe(c.empresaId, a),
      db().query<{ descripcion: string; alcanzada: boolean | null }>("SELECT descripcion, alcanzada FROM pesv_metas WHERE empresa_id = $1 AND anio = $2 ORDER BY id", [c.empresaId, a]),
    ]);
    const aplicables = pasos.filter(paso => paso.aplica && paso.estado !== "no_aplica");
    const cumplidos = aplicables.filter(paso => paso.estado === "cumplido").length;
    const doc = open(`Reporte anual del PESV ${a} de ${c.empresa.nombre}`);
    cover(doc, `Plan Estratégico de Seguridad Vial ${a}`, c.empresa.nombre,
      `Borrador del reporte anual de autogestión (Resolución 40595 de 2022, paso 20). Nivel ${sit.nivel ? NIVEL_PESV_TEXTO[sit.nivel].toLowerCase() : "sin obligación por tamaño"}, misionalidad ${sit.misionalidad}. Lo carga una persona en el formulario de la entidad que corresponda.`,
      { text: `${cumplidos} de ${aplicables.length} pasos cumplidos`, ok: aplicables.length > 0 && cumplidos === aplicables.length });
    tiles(doc, [
      { label: "Vehículos", value: number(sit.vehiculos) },
      { label: "Conductores", value: number(sit.conductores) },
      { label: "Colaboradores", value: number(sit.colaboradores) },
      { label: "Contratistas", value: number(sit.contratistas) },
    ]);
    if (sit.cargoLider) paragraph(doc, `Líder del PESV: ${sit.cargoLider}.`);
    heading(doc, "Avance", "Los 24 pasos");
    table(doc, [{ title: "Paso", width: 0.07 }, { title: "Nombre", width: 0.55 }, { title: "Estado", width: 0.16, tono: valor => (valor === "Cumplido" ? "ok" : valor === "No aplica" ? "neutro" : "aviso") }, { title: "Responsable", width: 0.22 }],
      pasos.map(paso => [String(paso.n), paso.nombre, paso.aplica ? { pendiente: "Pendiente", en_curso: "En curso", cumplido: "Cumplido", no_aplica: "No aplica" }[paso.estado] : "No aplica", paso.responsable ?? ""]));
    if (metas.rows.length) {
      heading(doc, "Objetivos", "Metas del año");
      table(doc, [{ title: "Meta", width: 0.8 }, { title: "Resultado", width: 0.2, tono: valor => (valor === "Alcanzada" ? "ok" : valor === "No alcanzada" ? "peligro" : "neutro") }],
        metas.rows.map(meta => [meta.descripcion, meta.alcanzada === null ? "Sin evaluar" : meta.alcanzada ? "Alcanzada" : "No alcanzada"]));
    }
    heading(doc, "Indicadores", "Indicadores mínimos del año");
    table(doc, [{ title: "N.º", width: 0.06 }, { title: "Indicador", width: 0.44 }, { title: "Resultado del año", width: 0.2, right: true }, { title: "Detalle", width: 0.3 }],
      indicadores.filter(ind => ind.aplica).map(ind => {
        const anual = ind.valores.find(v => v.periodo === "A") ?? null;
        const manual = ind.manuales.find(v => v.periodo === "A") ?? null;
        const valor = anual?.valor ?? manual?.valor ?? null;
        const formato = valor === null ? "Sin dato" : ind.unidad === "%" ? `${valor.toLocaleString("es-CO")} %` : ind.unidad === "$" ? money(valor) : valor.toLocaleString("es-CO");
        return [String(ind.n), ind.nombre, formato, anual?.detalle ?? manual?.nota ?? (ind.fuente === "manual" ? "Registro manual del año" : "")];
      }));
    heading(doc, "Literal k", "Infracciones por código de la flota");
    if (infracciones.length) table(doc, [{ title: "Código", width: 0.1 }, { title: "Infracción", width: 0.5 }, { title: "Cantidad", width: 0.12, right: true }, { title: "Con conductor", width: 0.12, right: true }, { title: "Valor", width: 0.16, right: true }],
      infracciones.map(row => [row.codigo, row.descripcion ?? "", number(row.n), number(row.conConductor), money(row.valor)]));
    else paragraph(doc, "Sin comparendos registrados en el año para los vehículos de la organización.");
    paragraph(doc, "Borrador generado con los datos registrados en la plataforma. Antes de cargarlo, la organización debe revisar cada cifra y adjuntar la copia del último informe de auditoría.");
    finish(doc, res, `pesv-${a}.pdf`, `Reporte anual del PESV ${a}`, c.empresa);
  }));
}
