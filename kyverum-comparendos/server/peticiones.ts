/**
 * Derechos de petición: qué comparendos pendientes no tienen uno, qué argumentos aplican a cada uno, la generación
 * del documento por secretaría de tránsito y el registro del envío, que pasa sus comparendos al seguimiento.
 */
import { TRPCError } from "@trpc/server";
import type pg from "pg";
import { z } from "zod";
import { esDiaReal } from "@shared/fechas";
import { ARGUMENTOS, CANALES, SENTIDOS, argumentosDe, type DatosComparendo, type Sentido } from "@shared/argumentos";
import { TERMINO_PETICION, correspondeInsistir, habilesEntre, sumarHabiles } from "@shared/habiles";
import { canManageUsers } from "@shared/roles";
import { REQUIERE_APROBACION } from "./aprobaciones";
import { registro, sinAutorizacion, type Registro } from "./camaras";
import { audit, db } from "./db";
import { congelarPapeleria } from "./papeleria";
import { empresaProcedure, router } from "./trpc";

const PAGE = 10;
/** Tope de comparendos por documento: uno más largo no se deja leer ni radicar. */
export const MAX_POR_DOCUMENTO = 250;
const num = (value: string | number | null) => Number(value ?? 0);
const iso = (value: Date | null) => (value ? value.toISOString() : null);
const sinNulo = (value: string) => !value.includes("\u0000");
const texto = (max: number) => z.string().trim().max(max).refine(sinNulo).default("");
const id = z.number().int().positive().max(2_147_483_647);
/** Varios documentos a la vez, sin repetir. */
const ids = z.array(id).min(1).max(200).transform(list => [...new Set(list)]);

/** Quien genera, envía o anula: superusuario o administrador, sobre la empresa que está viendo. */
const gestorProcedure = empresaProcedure.use(({ ctx, next }) => {
  if (!canManageUsers(ctx.user.role)) throw new TRPCError({ code: "FORBIDDEN", message: "Tu cuenta no puede generar derechos de petición." });
  return next();
});

/** A quién va el correo: el de peticiones si existe (o el primero de tránsito) y, en copia, los demás de tránsito. */
/** Orden de preferencia para el destinatario principal cuando la autoridad no tiene correo de peticiones. */
const PREFERENCIA = ["pqrs", "comparendos", "fotodeteccion", "general_transito", "cobro_coactivo", "notificaciones"];
export function destinos(principal: string | null, transito: { correo: string; uso?: string }[] | null): { correo: string; copias: string[] } {
  // Sin correo de peticiones, el principal es el de peticiones de tránsito o comparendos, no el primero de la lista.
  const ordenados = [...(transito ?? [])].sort((a, b) => (PREFERENCIA.indexOf(a.uso ?? "") + 1 || 99) - (PREFERENCIA.indexOf(b.uso ?? "") + 1 || 99));
  const propios = [...new Set(ordenados.map(item => item.correo.toLowerCase()).filter(Boolean))];
  const correo = (principal ?? "").toLowerCase() || propios[0] || "";
  return { correo, copias: propios.filter(item => item !== correo).slice(0, 6) };
}

export const peticionarioSchema = z.object({
  firmante: texto(120),
  calidad: texto(80),
  documento: texto(30),
  direccion: texto(160),
  ciudad: texto(60),
  correo: z.union([z.literal(""), z.string().trim().max(160).email("Escribe un correo válido.")]).default(""),
  telefono: texto(30),
});
export type Peticionario = z.infer<typeof peticionarioSchema>;
export const peticionarioDe = (value: unknown): Peticionario => peticionarioSchema.parse(value && typeof value === "object" ? value : {});

const hoyBogota = () => new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());
/** El día desde el cual un envío ya tiene vencido su término: `dias` hábiles hacia atrás. */
function retrocederHabiles(desde: string, dias: number): string {
  let dia = desde;
  // Se busca el envío más reciente cuyo término ya se cumplió antes de hoy.
  for (let guard = 0; guard < 60; guard += 1) {
    dia = new Date(new Date(`${dia}T00:00:00Z`).getTime() - 86_400_000).toISOString().slice(0, 10);
    if (sumarHabiles(dia, dias) < desde) return new Date(new Date(`${dia}T00:00:00Z`).getTime() + 86_400_000).toISOString().slice(0, 10);
  }
  return dia;
}
/** Vencimiento del término y cuántos días hábiles faltan o han pasado. */
function plazoDe(enviado: string | null, respuesta: string | null, hoy: string) {
  if (!enviado) return { vence: null, habiles: null, aTiempo: null };
  const vence = sumarHabiles(enviado, TERMINO_PETICION);
  return { vence, habiles: respuesta ? null : habilesEntre(hoy, vence), aTiempo: respuesta ? respuesta <= vence : null };
}

type Fila = {
  numero: string; placa: string | null; secretaria: string; codigo: string | null; descripcion: string | null; fecha: string | null; notificacion: string | null;
  valor: string | null; electronico: boolean | null; resolucion: string | null; fresolucion: string | null; coactivo: string | null; fcoactivo: string | null;
};
const datos = (row: Fila, reg: Registro): DatosComparendo => ({
  fecha: row.fecha, codigo: row.codigo, electronico: row.electronico, resolucion: row.resolucion, fechaResolucion: row.fresolucion, coactivo: row.coactivo, fechaCoactivo: row.fcoactivo,
  autorizacion: sinAutorizacion(reg, { autoridad: row.secretaria, fecha: row.fecha, codigo: row.codigo, electronico: row.electronico }),
});

/** Pendientes de la empresa sin derecho de petición: ni en seguimiento ni en un documento ya generado. */
const PENDIENTES = `FROM cartera k
  WHERE k.empresa_id = $1 AND k.figura AND k.secretaria IS NOT NULL
    AND NOT EXISTS (SELECT 1 FROM comparendos c WHERE c.empresa_id = k.empresa_id AND c.numero = k.numero)
    AND NOT EXISTS (SELECT 1 FROM peticion_items i WHERE i.empresa_id = k.empresa_id AND i.numero = k.numero)`;
const COLUMNAS = `k.numero, k.placa, k.secretaria, k.codigo_infraccion AS codigo, k.descripcion_infraccion AS descripcion, to_char(k.fecha_comparendo, 'YYYY-MM-DD') AS fecha,
  to_char(k.fecha_notificacion, 'YYYY-MM-DD') AS notificacion, k.valor_pagar AS valor, k.electronico, k.numero_resolucion AS resolucion,
  to_char(k.fecha_resolucion, 'YYYY-MM-DD') AS fresolucion, k.nro_coactivo AS coactivo, to_char(k.fecha_coactivo, 'YYYY-MM-DD') AS fcoactivo`;

type Cliente = pg.PoolClient;

/** Genera los documentos de una secretaría (uno por cada tanda de comparendos) dentro de la transacción de quien llama. */
async function generarSecretaria(client: Cliente, empresaId: number, secretaria: string, peticionario: Peticionario, userId: number, reg: Registro): Promise<{ documentos: number; comparendos: number }> {
  const { rows } = await client.query<Fila>(`SELECT ${COLUMNAS} ${PENDIENTES} AND k.secretaria = $2 ORDER BY k.fecha_comparendo NULLS LAST, k.numero FOR UPDATE OF k`, [empresaId, secretaria]);
  const hoy = new Date();
  // Un comparendo sin ningún argumento aplicable no se incluye: no hay qué pedir sobre él.
  const items = rows.map(row => ({ row, causales: argumentosDe(datos(row, reg), hoy) })).filter(item => item.causales.length > 0);
  let documentos = 0;
  for (let start = 0; start < items.length; start += MAX_POR_DOCUMENTO) {
    const lote = items.slice(start, start + MAX_POR_DOCUMENTO);
    const valor = lote.reduce((sum, item) => sum + num(item.row.valor), 0);
    const created = await client.query<{ id: number }>(
      // Si la regla de aprobación cubre el documento al nacer, lo seguirá exigiendo aunque luego la regla cambie.
      `INSERT INTO peticiones (empresa_id, codigo, secretaria, comparendos, valor, peticionario, creado_por, exige_aprobacion)
       VALUES ($1, 'tmp-' || gen_random_uuid(), $2, $3, $4, $5, $6, coalesce((SELECT aprobacion_desde <= $4 FROM empresas WHERE id = $1), false)) RETURNING id`,
      [empresaId, secretaria, lote.length, valor, JSON.stringify(peticionario), userId],
    );
    const peticionId = created.rows[0].id;
    await client.query("UPDATE peticiones SET codigo = 'DP-' || to_char(now() AT TIME ZONE 'America/Bogota', 'YYMMDD') || '-' || lpad(id::text, 5, '0') WHERE id = $1", [peticionId]);
    await client.query(
      `INSERT INTO peticion_items (peticion_id, empresa_id, numero, placa, codigo_infraccion, descripcion_infraccion, fecha_comparendo, fecha_notificacion, valor, causales)
       SELECT $1, $2, x.numero, x.placa, x.codigo, x.descripcion, x.fecha::date, x.notificacion::date, x.valor, ARRAY(SELECT jsonb_array_elements_text(x.causales))
       FROM jsonb_to_recordset($3::jsonb) AS x(numero text, placa text, codigo text, descripcion text, fecha text, notificacion text, valor numeric, causales jsonb)`,
      [peticionId, empresaId, JSON.stringify(lote.map(item => ({ numero: item.row.numero, placa: item.row.placa, codigo: item.row.codigo, descripcion: item.row.descripcion, fecha: item.row.fecha, notificacion: item.row.notificacion, valor: item.row.valor, causales: item.causales })))],
    );
    documentos += 1;
  }
  return { documentos, comparendos: items.length };
}

async function enTransaccion<T>(work: (client: Cliente) => Promise<T>): Promise<T> {
  const client = await db().connect();
  try {
    await client.query("BEGIN");
    const result = await work(client);
    await client.query("COMMIT");
    return result;
  } catch (error) {
    await client.query("ROLLBACK").catch(() => undefined);
    throw error;
  } finally {
    client.release();
  }
}

export const peticionesRouter = router({
  /** Cifras del módulo y, por secretaría, cuántos comparendos esperan su derecho de petición y con qué argumentos. */
  resumen: empresaProcedure.query(async ({ ctx }) => {
    const [pendientes, hechos, empresa, previos] = await Promise.all([
      db().query<Fila>(`SELECT ${COLUMNAS} ${PENDIENTES}`, [ctx.empresaId]),
      db().query<{ estado: string; n: string; comparendos: string; valor: string }>("SELECT estado, count(*) AS n, coalesce(sum(comparendos), 0) AS comparendos, coalesce(sum(valor), 0) AS valor FROM peticiones WHERE empresa_id = $1 GROUP BY 1", [ctx.empresaId]),
      db().query<{ peticionario: unknown; nombre: string; nit: string }>("SELECT peticionario, nombre, nit FROM empresas WHERE id = $1", [ctx.empresaId]),
      // Los envíos que la empresa ya había hecho por su cuenta entran al seguimiento desde su registro de envíos, sin documento de este módulo.
      db().query<{ n: string }>("SELECT count(*) AS n FROM comparendos c JOIN derechos_peticion d ON d.id = c.derecho_id WHERE c.empresa_id = $1 AND d.peticion_id IS NULL", [ctx.empresaId]),
    ]);
    const hoy = new Date();
    const reg = await registro();
    const porSecretaria = new Map<string, { secretaria: string; comparendos: number; valor: number; sinArgumento: number; argumentos: Record<string, number> }>();
    const argumentos: Record<string, number> = {};
    let total = 0, valor = 0, sinArgumento = 0;
    for (const row of pendientes.rows) {
      const entry = porSecretaria.get(row.secretaria) ?? { secretaria: row.secretaria, comparendos: 0, valor: 0, sinArgumento: 0, argumentos: {} };
      porSecretaria.set(row.secretaria, entry);
      const causales = argumentosDe(datos(row, reg), hoy);
      if (causales.length === 0) { entry.sinArgumento += 1; sinArgumento += 1; continue; }
      entry.comparendos += 1; entry.valor += num(row.valor); total += 1; valor += num(row.valor);
      for (const causal of causales) { entry.argumentos[causal] = (entry.argumentos[causal] ?? 0) + 1; argumentos[causal] = (argumentos[causal] ?? 0) + 1; }
    }
    const estado = (clave: string) => { const row = hechos.rows.find(item => item.estado === clave); return { documentos: num(row?.n ?? 0), comparendos: num(row?.comparendos ?? 0), valor: num(row?.valor ?? 0) }; };
    const peticionario = peticionarioDe(empresa.rows[0]?.peticionario);
    return {
      porGenerar: { comparendos: total, valor, secretarias: [...porSecretaria.values()].filter(item => item.comparendos > 0).length, sinArgumento },
      generados: estado("generado"),
      enviados: estado("enviado"),
      /** Comparendos con derecho de petición enviado antes de usar este módulo: están en el seguimiento, no en estos documentos. */
      enviadosAntes: num(previos.rows[0]?.n ?? 0),
      argumentos: ARGUMENTOS.map(item => ({ id: item.id, letra: item.letra, corto: item.corto, titulo: item.titulo, norma: item.norma, condicion: item.condicion, total: argumentos[item.id] ?? 0 })),
      secretarias: [...porSecretaria.values()].filter(item => item.comparendos > 0).sort((a, b) => b.comparendos - a.comparendos || a.secretaria.localeCompare(b.secretaria)),
      empresa: { nombre: empresa.rows[0]?.nombre ?? "", nit: empresa.rows[0]?.nit ?? "" },
      peticionario,
      peticionarioCompleto: Boolean(peticionario.firmante && peticionario.calidad && peticionario.direccion && peticionario.ciudad && peticionario.correo),
      puedeGestionar: canManageUsers(ctx.user.role),
      maximoPorDocumento: MAX_POR_DOCUMENTO,
    };
  }),

  /** Documentos generados o enviados, del más reciente al más antiguo. */
  lista: empresaProcedure.input(z.object({ estado: z.enum(["generado", "enviado"]), q: texto(60), causal: z.enum(ARGUMENTOS.map(item => item.id) as [string, ...string[]]).optional(), plazo: z.enum(["vencidas", "en_termino", "por_vencer", "respondidas"]).optional(), pagina: z.number().int().min(1).max(100_000).default(1) })).query(async ({ ctx, input }) => {
    const params: unknown[] = [ctx.empresaId, input.estado];
    let filter = "p.empresa_id = $1 AND p.estado = $2";
    if (input.q) { params.push(`%${input.q.replace(/[\\%_]/g, "\\$&").toUpperCase()}%`); filter += ` AND (upper(p.codigo) LIKE $3 OR upper(p.secretaria) LIKE $3 OR EXISTS (SELECT 1 FROM peticion_items i WHERE i.peticion_id = p.id AND (upper(i.numero) LIKE $3 OR i.placa LIKE $3)))`; }
    // Cuántos documentos usan cada argumento, antes de filtrar por uno: alimenta el glosario.
    const porArgumento = await db().query<{ causal: string; n: string; comparendos: string }>(
      `SELECT c AS causal, count(DISTINCT p.id) AS n, count(*) AS comparendos FROM peticiones p JOIN peticion_items i ON i.peticion_id = p.id, unnest(i.causales) AS c WHERE ${filter} GROUP BY 1`,
      params,
    );
    // El término se cuenta en días hábiles desde el envío o, si hubo insistencia, desde la última (la misma regla de
    // «Para hoy»): la fecha límite más antigua que aún está vigente es hoy.
    const DESDE = "greatest((p.enviado_at AT TIME ZONE 'America/Bogota')::date, (SELECT max(s.fecha) FROM peticion_insistencias s WHERE s.peticion_id = p.id))";
    const hoy = hoyBogota();
    const limite = retrocederHabiles(hoy, TERMINO_PETICION);
    // Vencen pronto: su término acaba entre hoy y el tercer día hábil siguiente, igual que la tarea de «Para hoy».
    const tercero = sumarHabiles(hoy, 3);
    const despues = retrocederHabiles(new Date(Date.parse(`${tercero}T00:00:00Z`) + 86_400_000).toISOString().slice(0, 10), TERMINO_PETICION);
    const plazos = await db().query<{ vencidas: string; en_termino: string; por_vencer: string; respondidas: string }>(
      `SELECT count(*) FILTER (WHERE p.respuesta_at IS NULL AND ${DESDE} < $${params.length + 1}::date) AS vencidas,
              count(*) FILTER (WHERE p.respuesta_at IS NULL AND ${DESDE} >= $${params.length + 1}::date) AS en_termino,
              count(*) FILTER (WHERE p.respuesta_at IS NULL AND ${DESDE} >= $${params.length + 1}::date AND ${DESDE} < $${params.length + 2}::date) AS por_vencer,
              count(*) FILTER (WHERE p.respuesta_at IS NOT NULL) AS respondidas FROM peticiones p WHERE ${filter}`,
      [...params, limite, despues],
    );
    if (input.plazo === "por_vencer" && input.estado === "enviado") {
      params.push(limite, despues);
      filter += ` AND p.respuesta_at IS NULL AND ${DESDE} >= $${params.length - 1}::date AND ${DESDE} < $${params.length}::date`;
    } else if (input.plazo && input.estado === "enviado") {
      params.push(limite);
      filter += input.plazo === "respondidas" ? ` AND p.respuesta_at IS NOT NULL AND $${params.length}::date IS NOT NULL`
        : ` AND p.respuesta_at IS NULL AND ${DESDE} ${input.plazo === "vencidas" ? "<" : ">="} $${params.length}::date`;
    }
    if (input.causal) { params.push(input.causal); filter += ` AND EXISTS (SELECT 1 FROM peticion_items i WHERE i.peticion_id = p.id AND $${params.length} = ANY(i.causales))`; }
    const total = await db().query<{ n: string; comparendos: string; valor: string }>(`SELECT count(*) AS n, coalesce(sum(p.comparendos), 0) AS comparendos, coalesce(sum(p.valor), 0) AS valor FROM peticiones p WHERE ${filter}`, params);
    const { rows } = await db().query<{ id: number; codigo: string; secretaria: string; comparendos: number; valor: string; creado: Date; enviado: Date | null; espera: boolean; aprobado: Date | null; canal: string | null; radicado: string | null; causales: string[] | null; correo: string | null; transito: { correo: string }[]; ventanilla: string | null; oficial: string | null; enviadoDia: string | null; respuesta: string | null; sentido: Sentido | null; nota: string; insistencia: string | null; insistencias: number }>(
      `SELECT p.id, p.codigo, p.secretaria, p.comparendos, p.valor, p.created_at AS creado, p.enviado_at AS enviado, p.canal, p.radicado, a.correo_peticiones AS correo, coalesce(a.correos_transito, '[]'::jsonb) AS transito, a.ventanilla_url AS ventanilla, a.nombre_oficial AS oficial, (p.estado = 'generado' AND ${REQUIERE_APROBACION}) AS espera, p.aprobado_at AS aprobado,
              to_char(p.enviado_at AT TIME ZONE 'America/Bogota', 'YYYY-MM-DD') AS "enviadoDia", to_char(p.respuesta_at, 'YYYY-MM-DD') AS respuesta, p.respuesta_sentido AS sentido, p.respuesta_nota AS nota,
              (SELECT to_char(max(s.fecha), 'YYYY-MM-DD') FROM peticion_insistencias s WHERE s.peticion_id = p.id) AS insistencia, (SELECT count(*)::int FROM peticion_insistencias s WHERE s.peticion_id = p.id) AS insistencias,
              (SELECT array_agg(DISTINCT c) FROM peticion_items i, unnest(i.causales) AS c WHERE i.peticion_id = p.id) AS causales
       FROM peticiones p JOIN empresas e ON e.id = p.empresa_id LEFT JOIN autoridades a ON a.clave = clave_autoridad(p.secretaria) WHERE ${filter} ORDER BY ${input.estado === "enviado" ? "p.enviado_at DESC," : "date_trunc('minute', p.created_at) DESC,"} p.comparendos DESC, p.secretaria, p.id LIMIT ${PAGE} OFFSET $${params.length + 1}`,
      [...params, (input.pagina - 1) * PAGE],
    );
    // Para seleccionar de una vez todo lo que coincide con el filtro, no solo la página.
    const todos = await db().query<{ id: number }>(`SELECT p.id FROM peticiones p WHERE ${filter} ORDER BY p.id LIMIT 200`, params);
    return {
      ids: todos.rows.map(row => row.id),
      plazos: { vencidas: num(plazos.rows[0].vencidas), enTermino: num(plazos.rows[0].en_termino), porVencer: num(plazos.rows[0].por_vencer), respondidas: num(plazos.rows[0].respondidas) },
      total: num(total.rows[0].n), comparendos: num(total.rows[0].comparendos), valor: num(total.rows[0].valor), porPagina: PAGE,
      porArgumento: Object.fromEntries(porArgumento.rows.map(row => [row.causal, { documentos: num(row.n), comparendos: num(row.comparendos) }])) as Record<string, { documentos: number; comparendos: number }>,
      filas: rows.map(row => ({ id: row.id, codigo: row.codigo, secretaria: row.secretaria, comparendos: row.comparendos, valor: num(row.valor), creado: iso(row.creado)!, enviado: iso(row.enviado), canal: row.canal, radicado: row.radicado, ...destinos(row.correo, row.transito), ventanilla: row.ventanilla ?? "", oficial: row.oficial ?? "", espera: row.espera, aprobado: iso(row.aprobado), reciente: Date.now() - row.creado.getTime() < 15 * 60_000, ...plazoDe(row.insistencia && row.enviadoDia && row.insistencia > row.enviadoDia ? row.insistencia : row.enviadoDia, row.respuesta, hoy), insistir: Boolean(row.enviadoDia && !row.respuesta && correspondeInsistir(row.enviadoDia, row.insistencia, hoy)), respuesta: row.respuesta, sentido: row.sentido, nota: row.nota, insistencia: row.insistencia, insistencias: row.insistencias, causales: ARGUMENTOS.filter(item => row.causales?.includes(item.id)).map(item => item.id) })),
    };
  }),

  /** Todo lo que necesita el documento: datos de la empresa, del peticionario y cada comparendo con sus argumentos. */
  detalle: empresaProcedure.input(z.object({ id })).query(async ({ ctx, input }) => {
    const found = await db().query<{ id: number; codigo: string; secretaria: string; estado: string; comparendos: number; valor: string; peticionario: unknown; papeleria: number | null; creado: Date; enviado: Date | null; canal: string | null; radicado: string | null; nombre: string; nit: string; oficial: string | null; correo: string | null; aDireccion: string | null; aCiudad: string | null }>(
      `SELECT p.id, p.codigo, p.secretaria, p.estado, p.comparendos, p.valor, p.peticionario, p.papeleria_id AS papeleria, p.created_at AS creado, p.enviado_at AS enviado, p.canal, p.radicado, e.nombre, e.nit,
              a.nombre_oficial AS oficial, a.correo_peticiones AS correo, a.direccion AS "aDireccion", a.ciudad AS "aCiudad"
       FROM peticiones p JOIN empresas e ON e.id = p.empresa_id LEFT JOIN autoridades a ON a.clave = clave_autoridad(p.secretaria) WHERE p.id = $1 AND p.empresa_id = $2`,
      [input.id, ctx.empresaId],
    );
    const row = found.rows[0];
    if (!row) throw new TRPCError({ code: "NOT_FOUND", message: "El derecho de petición no existe." });
    const items = await db().query<{ numero: string; placa: string | null; codigo: string | null; descripcion: string | null; fecha: string | null; valor: string | null; causales: string[] }>(
      "SELECT numero, placa, codigo_infraccion AS codigo, descripcion_infraccion AS descripcion, to_char(fecha_comparendo, 'YYYY-MM-DD') AS fecha, valor, causales FROM peticion_items WHERE peticion_id = $1 ORDER BY fecha_comparendo NULLS LAST, numero",
      [row.id],
    );
    return {
      id: row.id, codigo: row.codigo, secretaria: row.secretaria, estado: row.estado as "generado" | "enviado", comparendos: row.comparendos, valor: num(row.valor),
      creado: iso(row.creado)!, enviado: iso(row.enviado), canal: row.canal, radicado: row.radicado,
      empresa: { nombre: row.nombre, nit: row.nit },
      autoridad: { nombreOficial: row.oficial ?? "", correo: row.correo ?? "", direccion: row.aDireccion ?? "", ciudad: row.aCiudad ?? "" },
      peticionario: peticionarioDe(row.peticionario),
      papeleriaId: row.papeleria,
      items: items.rows.map(item => ({ ...item, valor: item.valor === null ? null : num(item.valor) })),
    };
  }),

  guardarPeticionario: gestorProcedure.input(peticionarioSchema.extend({
    // Sin nombre de quien firma, los documentos salen con el espacio en blanco: no se guarda vacío.
    firmante: z.string().trim().min(3, "Escribe el nombre completo de quien firma.").max(120),
    calidad: z.string().trim().min(3, "Escribe en calidad de qué firma.").max(80),
  })).mutation(async ({ ctx, input }) => {
    await db().query("UPDATE empresas SET peticionario = $2 WHERE id = $1", [ctx.empresaId, JSON.stringify(input)]);
    // Los documentos aún no enviados toman los datos nuevos; los enviados conservan los que tenían.
    // Cambiar quién firma cambia el documento: los que ya estaban aprobados vuelven a necesitar aprobación.
    await db().query("UPDATE peticiones SET peticionario = $2, aprobado_at = NULL, aprobado_por = NULL WHERE empresa_id = $1 AND estado = 'generado' AND peticionario IS DISTINCT FROM $2::jsonb", [ctx.empresaId, JSON.stringify(input)]);
    await audit({ actorId: ctx.user.id, action: "peticionario.updated", detail: { empresa: ctx.empresaId } });
    return { ok: true };
  }),

  /** Genera los documentos de una secretaría o, sin secretaría, los de todas. */
  generar: gestorProcedure.input(z.object({ secretaria: z.string().trim().min(1).max(80).refine(sinNulo).optional() })).mutation(async ({ ctx, input }) => {
    // El registro se lee antes de abrir la transacción: leerlo dentro pediría una segunda conexión.
    const reg = await registro();
    const result = await enTransaccion(async client => {
      // Una sola generación a la vez por empresa: dos clics no producen documentos repetidos.
      await client.query("SELECT pg_advisory_xact_lock(7301010, $1)", [ctx.empresaId]);
      const empresa = await client.query<{ peticionario: unknown }>("SELECT peticionario FROM empresas WHERE id = $1", [ctx.empresaId]);
      const peticionario = peticionarioDe(empresa.rows[0]?.peticionario);
      const secretarias = input.secretaria ? [input.secretaria] : (await client.query<{ secretaria: string }>(`SELECT DISTINCT k.secretaria ${PENDIENTES} ORDER BY 1`, [ctx.empresaId])).rows.map(row => row.secretaria);
      let documentos = 0, comparendos = 0;
      for (const secretaria of secretarias) {
        const made = await generarSecretaria(client, ctx.empresaId, secretaria, peticionario, ctx.user.id, reg);
        documentos += made.documentos; comparendos += made.comparendos;
      }
      return { documentos, comparendos };
    });
    if (result.documentos === 0) throw new TRPCError({ code: "PRECONDITION_FAILED", message: "No hay comparendos pendientes por incluir." });
    await audit({ actorId: ctx.user.id, action: "peticion.generated", detail: { empresa: ctx.empresaId, secretaria: input.secretaria ?? null, ...result } });
    return result;
  }),

  /** Un documento generado y aún no enviado se puede anular: sus comparendos vuelven a quedar por generar. */
  anular: gestorProcedure.input(z.object({ ids })).mutation(async ({ ctx, input }) => {
    // El código anulado queda en la auditoría: el consecutivo tiene un hueco que así se explica.
    const { rows: borrados, rowCount } = await db().query<{ codigo: string; secretaria: string }>("DELETE FROM peticiones WHERE id = ANY($1::int[]) AND empresa_id = $2 AND estado = 'generado' RETURNING codigo, secretaria", [input.ids, ctx.empresaId]);
    if (!rowCount) throw new TRPCError({ code: "NOT_FOUND", message: "El derecho de petición no existe o ya fue enviado." });
    await audit({ actorId: ctx.user.id, action: "peticion.deleted", detail: { empresa: ctx.empresaId, peticiones: input.ids, anulados: rowCount, codigos: borrados.map(row => `${row.codigo} (${row.secretaria})`) } });
    return { anulados: rowCount };
  }),

  /** Registra el envío: desde ese momento los comparendos del documento quedan en seguimiento, con su línea de tiempo. */
  marcarEnviado: gestorProcedure
    .input(z.object({
      ids,
      fecha: z.string().refine(value => esDiaReal(value, "2018-01-01"), "Escribe una fecha válida para el envío."),
      canal: z.enum(CANALES),
      radicado: texto(80),
    }))
    .mutation(async ({ ctx, input }) => {
      const sent = new Date(`${input.fecha}T12:00:00-05:00`);
      if (Number.isNaN(sent.getTime()) || input.fecha > hoyBogota()) throw new TRPCError({ code: "BAD_REQUEST", message: "La fecha del envío no puede ser futura." });
      // Todo o nada: si uno de los documentos ya no se puede enviar, no se registra ninguno.
      const result = await enTransaccion(async client => {
        let comparendos = 0;
        for (const peticionId of input.ids) comparendos += await enviarUno(client, peticionId, ctx.empresaId, sent, input.canal, input.radicado, ctx.user.id);
        return { documentos: input.ids.length, comparendos };
      });
      await audit({ actorId: ctx.user.id, action: "peticion.sent", detail: { empresa: ctx.empresaId, peticiones: input.ids, ...result } });
      return result;
    }),

  /** Lo que contestó la autoridad. Sin fecha se borra la respuesta registrada. */
  registrarRespuesta: gestorProcedure
    .input(z.object({ id, fecha: z.union([z.literal(""), z.string().refine(value => esDiaReal(value, "2018-01-01"), "Escribe una fecha válida para la respuesta.")]), sentido: z.enum(Object.keys(SENTIDOS) as [Sentido, ...Sentido[]]).optional(), nota: texto(400) }))
    .mutation(async ({ ctx, input }) => {
      if (input.fecha && !input.sentido) throw new TRPCError({ code: "BAD_REQUEST", message: "Elige el sentido de la respuesta." });
      if (input.fecha > hoyBogota()) throw new TRPCError({ code: "BAD_REQUEST", message: "La fecha de la respuesta no puede ser futura." });
      const { rowCount } = await db().query(
        `UPDATE peticiones SET respuesta_at = NULLIF($3, '')::date, respuesta_sentido = CASE WHEN $3 = '' THEN NULL ELSE $4 END, respuesta_nota = CASE WHEN $3 = '' THEN '' ELSE $5 END, respondido_por = $6, respuesta_registrada_at = CASE WHEN $3 = '' THEN NULL ELSE now() END
         WHERE id = $1 AND empresa_id = $2 AND estado = 'enviado' AND ($3 = '' OR $3::date >= (enviado_at AT TIME ZONE 'America/Bogota')::date)`,
        [input.id, ctx.empresaId, input.fecha, input.sentido ?? null, input.nota, ctx.user.id],
      );
      if (!rowCount) {
        const { rows: [doc] } = await db().query<{ estado: string; enviado: string | null }>("SELECT estado, to_char(enviado_at AT TIME ZONE 'America/Bogota', 'YYYY-MM-DD') AS enviado FROM peticiones WHERE id = $1 AND empresa_id = $2", [input.id, ctx.empresaId]);
        const [a, m, d] = (doc?.enviado ?? "").split("-");
        throw new TRPCError({ code: "BAD_REQUEST", message: !doc || doc.estado !== "enviado" ? "Ese documento todavía no se ha enviado: registra primero el envío." : `La respuesta no puede ser anterior al envío, que fue el ${d}/${m}/${a}.` });
      }
      await audit({ actorId: ctx.user.id, action: "peticion.answered", detail: { empresa: ctx.empresaId, peticion: input.id, sentido: input.fecha ? input.sentido : null } });
      return { ok: true };
    }),
});

/**
 * Vuelve a calcular los argumentos de los documentos generados y aún no enviados (de una empresa o de todas): así
 * recogen lo que haya cambiado desde que se generaron. Un documento que cambia pierde su aprobación.
 */
/**
 * Pone al día los documentos generados y aún no enviados con lo que hoy dice la cartera: argumentos, fecha, valor y
 * datos de cada comparendo. Los comparendos que ya no están pendientes, o que se quedaron sin argumento, salen del
 * documento; un documento que se queda vacío se anula. Todo documento que cambie pierde su aprobación.
 */
export async function actualizarArgumentos(empresaId: number | null = null): Promise<{ documentos: number; comparendos: number; retirados: number; anulados: number }> {
  const reg = await registro();
  const { rows } = await db().query<Fila & { peticion: number; causales: string[]; figura: boolean; iFecha: string | null; iNotificacion: string | null; iValor: string | null; iCodigo: string | null; iPlaca: string | null }>(
    `SELECT i.peticion_id AS peticion, i.causales, k.figura, to_char(i.fecha_comparendo, 'YYYY-MM-DD') AS "iFecha", to_char(i.fecha_notificacion, 'YYYY-MM-DD') AS "iNotificacion",
            i.valor AS "iValor", i.codigo_infraccion AS "iCodigo", i.placa AS "iPlaca", ${COLUMNAS}
     FROM peticion_items i JOIN peticiones p ON p.id = i.peticion_id JOIN cartera k ON k.empresa_id = i.empresa_id AND k.numero = i.numero
     WHERE p.estado = 'generado' AND ($1::int IS NULL OR p.empresa_id = $1)`,
    [empresaId],
  );
  const hoy = new Date(), cambiados = new Set<number>();
  let comparendos = 0, retirados = 0;
  for (const row of rows) {
    const causales = row.figura ? argumentosDe(datos(row, reg), hoy) : [];
    if (causales.length === 0) {
      await db().query("DELETE FROM peticion_items WHERE peticion_id = $1 AND numero = $2", [row.peticion, row.numero]);
      cambiados.add(row.peticion); retirados += 1;
      continue;
    }
    const mismos = causales.join() === ARGUMENTOS.filter(item => row.causales.includes(item.id)).map(item => item.id).join()
      && row.iFecha === row.fecha && row.iNotificacion === row.notificacion && Number(row.iValor ?? -1) === Number(row.valor ?? -1) && row.iCodigo === row.codigo && row.iPlaca === row.placa;
    if (mismos) continue;
    await db().query(
      `UPDATE peticion_items SET causales = $3, fecha_comparendo = $4::date, fecha_notificacion = $5::date, valor = $6, codigo_infraccion = $7, descripcion_infraccion = $8, placa = $9
       WHERE peticion_id = $1 AND numero = $2`,
      [row.peticion, row.numero, causales, row.fecha, row.notificacion, row.valor, row.codigo, row.descripcion, row.placa],
    );
    cambiados.add(row.peticion); comparendos += 1;
  }
  let anulados = 0;
  if (cambiados.size) {
    const ids = [...cambiados];
    await db().query(
      `UPDATE peticiones p SET aprobado_at = NULL, aprobado_por = NULL, comparendos = t.n, valor = t.valor
       FROM (SELECT p2.id, count(i.numero) AS n, coalesce(sum(i.valor), 0) AS valor FROM peticiones p2 LEFT JOIN peticion_items i ON i.peticion_id = p2.id WHERE p2.id = ANY($1::int[]) GROUP BY p2.id) t
       WHERE p.id = t.id`,
      [ids],
    );
    anulados = (await db().query("DELETE FROM peticiones WHERE id = ANY($1::int[]) AND estado = 'generado' AND comparendos = 0", [ids])).rowCount ?? 0;
  }
  return { documentos: cambiados.size, comparendos, retirados, anulados };
}

/** Pasa un documento a enviado y sus comparendos al seguimiento. Devuelve cuántos comparendos entraron. */
async function enviarUno(client: Cliente, peticionId: number, empresaId: number, sent: Date, canal: string, radicado: string, userId: number): Promise<number> {
  // El documento enviado conserva la papelería de este momento, como ya conserva a su firmante.
  const papeleria = await congelarPapeleria(client, empresaId);
  const updated = await client.query<{ codigo: string; secretaria: string; nombre: string }>(
    `UPDATE peticiones p SET estado = 'enviado', enviado_at = $3, canal = $4, radicado = NULLIF($5, ''), enviado_por = $6, envio_registrado_at = now(), papeleria_id = $7
     FROM empresas e WHERE p.id = $1 AND p.empresa_id = $2 AND p.estado = 'generado' AND e.id = p.empresa_id AND NOT ${REQUIERE_APROBACION}
       AND ($3::timestamptz AT TIME ZONE 'America/Bogota')::date >= (p.created_at AT TIME ZONE 'America/Bogota')::date RETURNING p.codigo, p.secretaria, e.nombre`,
    [peticionId, empresaId, sent, canal, radicado, userId, papeleria],
  );
  const peticion = updated.rows[0];
  if (!peticion) {
    const falta = await client.query<{ codigo: string }>(`SELECT p.codigo FROM peticiones p JOIN empresas e ON e.id = p.empresa_id WHERE p.id = $1 AND p.empresa_id = $2 AND p.estado = 'generado' AND ${REQUIERE_APROBACION}`, [peticionId, empresaId]);
    if (falta.rows[0]) throw new TRPCError({ code: "FORBIDDEN", message: `El documento ${falta.rows[0].codigo} necesita aprobación antes de enviarse.` });
    const antes = await client.query("SELECT 1 FROM peticiones WHERE id = $1 AND empresa_id = $2 AND estado = 'generado'", [peticionId, empresaId]);
    if (antes.rowCount) throw new TRPCError({ code: "BAD_REQUEST", message: "La fecha del envío no puede ser anterior a la fecha en que se generó el documento." });
    throw new TRPCError({ code: "NOT_FOUND", message: "El derecho de petición no existe o ya fue enviado." });
  }
  const derecho = await client.query<{ id: number }>("INSERT INTO derechos_peticion (codigo, fecha_envio_inicial, peticion_id) VALUES ($1, $2, $3) RETURNING id", [peticion.codigo, sent, peticionId]);
  const comparendos = await client.query<{ id: number }>(
    `INSERT INTO comparendos (empresa_id, numero, placa, secretaria, codigo_infraccion, descripcion_infraccion, fecha_infraccion, fecha_notificacion, infractor, derecho_id,
       estado, estado_desde, valor, consultado_at, valor_infraccion)
     SELECT i.empresa_id, i.numero, coalesce(i.placa, 'SINPLACA'), $2, coalesce(i.codigo_infraccion, 'Sin código'), coalesce(i.descripcion_infraccion, 'Infracción ' || coalesce(i.codigo_infraccion, 'sin código')),
            coalesce(i.fecha_comparendo, k.primera_vez::date)::timestamp AT TIME ZONE 'America/Bogota', i.fecha_notificacion, $3, $4,
            CASE WHEN k.figura THEN CASE WHEN k.nro_coactivo IS NOT NULL THEN 'en_cobro' ELSE 'vigente' END ELSE 'sin_consultar' END,
            CASE WHEN k.figura THEN now() END, i.valor, CASE WHEN k.figura THEN k.ultima_vez END, k.valor_infraccion
     FROM peticion_items i JOIN cartera k ON k.empresa_id = i.empresa_id AND k.numero = i.numero
     WHERE i.peticion_id = $1
     ON CONFLICT (empresa_id, numero) DO NOTHING RETURNING id`,
    [peticionId, peticion.secretaria, peticion.nombre, derecho.rows[0].id],
  );
  await client.query("INSERT INTO envios (comparendo_id, fecha_envio) SELECT unnest($1::int[]), $2", [comparendos.rows.map(row => row.id), sent]);
  return comparendos.rowCount ?? 0;
}
